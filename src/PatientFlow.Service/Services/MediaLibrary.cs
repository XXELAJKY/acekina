using System.Threading.Channels;
using PatientFlow.Core;

namespace PatientFlow.Service.Services;

/// <summary>
/// Knižnica médií: nahratie (konzola, API, priečinok import), kontrola, uloženie, prevod prezentácií na obrázky na pozadí.
/// </summary>
public sealed class MediaLibrary(AppState state, EventHub hub, SlideConverter converter, ILogger<MediaLibrary> log) : BackgroundService
{
    private readonly Channel<string> _convertQueue = Channel.CreateUnbounded<string>();

    public string FilePath(MediaItem m) => Path.Combine(state.Paths.Media, m.FileName);
    public string PreviewDir(string id) => Path.Combine(state.Paths.Previews, id);

    public async Task<MediaItem> AddAsync(Stream content, string fileName, string? name, DateOnly? validFrom, DateOnly? validTo, string? replaceId, CancellationToken ct)
    {
        fileName = Path.GetFileName(fileName);
        var size = content.CanSeek ? content.Length : -1;
        // do dočasného súboru, aby sme poznali veľkosť a mohli skontrolovať hlavičku
        var tmp = Path.Combine(state.Paths.Media, $".upload-{Guid.NewGuid():N}");
        try
        {
            await using (var fs = File.Create(tmp))
                await content.CopyToAsync(fs, ct);
            size = new FileInfo(tmp).Length;
            string? error;
            await using (var check = File.OpenRead(tmp))
                error = MediaValidator.Validate(fileName, size, check);
            if (error is not null) throw new MediaRejectedException(error);

            var existing = replaceId is null ? null : state.Store.GetMedia(replaceId);
            var id = existing?.Id ?? NewId();
            var version = (existing?.Version ?? 0) + 1;
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            var stored = $"{id}-v{version}{ext}";
            File.Move(tmp, Path.Combine(state.Paths.Media, stored));

            var kind = MediaKinds.KindOf(fileName)!;
            string? placeholders = null;
            if (kind == MediaKinds.Presentation && OfficeTemplateFiller.IsSupported(fileName))
            {
                try { placeholders = string.Join(" ", OfficeTemplateFiller.FindPlaceholders(Path.Combine(state.Paths.Media, stored))); }
                catch (Exception ex) { throw new MediaRejectedException($"Prezentácia sa nedá otvoriť: {ex.Message}"); }
            }

            var item = new MediaItem
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(name) ? (existing?.Name ?? Path.GetFileNameWithoutExtension(fileName)) : name.Trim(),
                Kind = kind,
                FileName = stored,
                SizeBytes = size,
                Version = version,
                CreatedAt = state.Time.GetUtcNow(),
                ValidFrom = validFrom ?? existing?.ValidFrom,
                ValidTo = validTo ?? existing?.ValidTo,
                Placeholders = placeholders,
                Status = kind == MediaKinds.Presentation ? "converting" : "ok",
                SlideCount = kind == MediaKinds.Presentation ? 0 : 1,
            };
            state.Store.UpsertMedia(item);
            // staré verzie ostávajú na disku (návrat jedným klikom = nahrať starú verziu znova)
            state.LogEvent("media", "info", $"Nahraté médium {item.Name} ({fileName}), verzia {version}.");
            if (kind == MediaKinds.Presentation) _convertQueue.Writer.TryWrite(id);
            hub.Publish("media", item);
            hub.Publish("playlist", new { mediaId = id });
            return item;
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public bool Delete(string id)
    {
        var m = state.Store.GetMedia(id);
        if (m is null) return false;
        state.Store.DeleteMedia(id);
        // odstrániť z nastavení obrazoviek
        var s = state.Settings;
        foreach (var d in s.Displays)
        {
            d.Playlist.RemoveAll(p => p.MediaId == id);
            if (d.LoopMediaId == id) d.LoopMediaId = null;
            if (d.CallTemplateMediaId == id) d.CallTemplateMediaId = null;
        }
        state.Store.SaveSettings(s);
        try { File.Delete(FilePath(m)); } catch { }
        try { if (Directory.Exists(PreviewDir(id))) Directory.Delete(PreviewDir(id), true); } catch { }
        hub.Publish("playlist", new { mediaId = id });
        return true;
    }

    public IReadOnlyList<string> Slides(string id)
    {
        var dir = PreviewDir(id);
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "slide-*.png").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToList() : [];
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // po reštarte dokončiť nedokončené prevody
        foreach (var m in state.Store.GetMedia().Where(m => m.Status == "converting"))
            _convertQueue.Writer.TryWrite(m.Id);

        await foreach (var id in _convertQueue.Reader.ReadAllAsync(ct))
        {
            var m = state.Store.GetMedia(id);
            if (m is null) continue;
            try
            {
                var count = await converter.ConvertAsync(FilePath(m), PreviewDir(id), ct);
                state.Store.UpsertMedia(m with { Status = "ok", SlideCount = count, Error = null });
                state.LogEvent("media", "info", $"{m.Name}: vytvorených {count} náhľadov slajdov.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // prezentácia je stále použiteľná v režime PowerPoint/LibreOffice
                state.Store.UpsertMedia(m with { Status = "ok", Error = ex.Message });
                state.LogEvent("media", "warning", $"{m.Name}: náhľady sa nevytvorili: {ex.Message}");
                log.LogWarning("Prevod {Name} zlyhal: {Msg}", m.Name, ex.Message);
            }
            hub.Publish("playlist", new { mediaId = id });
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

public sealed class MediaRejectedException(string message) : Exception(message);

/// <summary>Priečinok import (aj zdieľaný v sieti): súbor, ktorý sa tam objaví, služba prevezme do knižnice.</summary>
public sealed class ImportWatcher(AppState state, MediaLibrary library, ILogger<ImportWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await ScanOnceAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning("Import zlyhal: {Msg}", ex.Message); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task<int> ScanOnceAsync(CancellationToken ct)
    {
        var n = 0;
        foreach (var f in Directory.GetFiles(state.Paths.Import))
        {
            var name = Path.GetFileName(f);
            if (name.StartsWith('.') || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                await using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
                    await library.AddAsync(fs, name, null, null, null, null, ct);
                File.Delete(f);
                n++;
            }
            catch (IOException) { /* ešte sa kopíruje */ }
            catch (MediaRejectedException ex)
            {
                var target = Path.Combine(state.Paths.ImportErrors, name);
                File.Move(f, target, true);
                await File.WriteAllTextAsync(target + ".chyba.txt", ex.Message, ct);
                state.LogEvent("media", "warning", $"Import {name} odmietnutý: {ex.Message}");
            }
        }
        return n;
    }
}
