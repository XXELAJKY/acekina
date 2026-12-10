using PatientFlow.Core;

namespace PatientFlow.Service.Services;

/// <summary>
/// Sleduje adresár, kam NIS zapisuje XML (ako ACekarna). FileSystemWatcher reaguje hneď,
/// pravidelná kontrola každých Interval sekúnd je poistka (sieťové disky, stratené udalosti).
/// Spracovaný súbor sa presunie do archívu, chybný do adresára chyby. Pri súbežnom teste
/// sa kópia odloží do ForwardDir, odkiaľ číta stará ACekarna.
/// </summary>
public sealed class NisWatcher(AppState state, CallService calls, ILogger<NisWatcher> log) : BackgroundService
{
    private readonly SemaphoreSlim _signal = new(0);
    private FileSystemWatcher? _fsw;
    private string? _watchedDir;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var s = state.Settings;
            try
            {
                EnsureWatcher(s);
                ScanOnce();
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Chyba pri kontrole adresára NIS");
            }

            try
            {
                await _signal.WaitAsync(TimeSpan.FromSeconds(Math.Max(1, s.PollIntervalS)), ct);
                await Task.Delay(150, ct); // NIS ešte môže zapisovať
            }
            catch (OperationCanceledException) { break; }
        }
        _fsw?.Dispose();
    }

    /// <summary>Jedno prejdenie adresára. Vráti počet spracovaných súborov.</summary>
    public int ScanOnce()
    {
        var s = state.Settings;
        state.LastPoll = state.Time.GetUtcNow();
        var dir = s.WatchDir;
        if (!Directory.Exists(dir))
        {
            SetDirError($"Adresár {dir} neexistuje alebo nie je dostupný.");
            return 0;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(dir, "*." + s.Extension.TrimStart('.'));
        }
        catch (Exception ex)
        {
            SetDirError($"Adresár {dir} sa nedá čítať: {ex.Message}");
            return 0;
        }

        if (!state.WatchDirOk)
        {
            state.WatchDirOk = true;
            state.WatchDirError = null;
            state.LogEvent("nis", "info", $"Adresár {dir} je dostupný.");
        }

        var processed = 0;
        foreach (var f in files.Select(f => new FileInfo(f)).OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal))
        {
            if (ProcessFile(f, s)) processed++;
        }
        return processed;
    }

    private bool ProcessFile(FileInfo file, AppSettings s)
    {
        byte[] data;
        try
        {
            // exkluzívne otvorenie = NIS už dopísal
            using var fs = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
            data = new byte[fs.Length];
            fs.ReadExactly(data);
        }
        catch (IOException)
        {
            return false; // ešte sa zapisuje, skúsime nabudúce
        }
        catch (UnauthorizedAccessException ex)
        {
            log.LogWarning("Súbor {File} sa nedá čítať: {Msg}", file.Name, ex.Message);
            return false;
        }

        NisMessage msg;
        try
        {
            msg = NisXmlParser.Parse(data);
        }
        catch (FormatException ex)
        {
            Interlocked.Increment(ref state.FilesFailed);
            state.LogEvent("nis", "error", $"Súbor {file.Name}: {ex.Message}");
            log.LogWarning("Chybný súbor z NIS {File}: {Msg}", file.Name, ex.Message);
            MoveTo(file, Path.Combine(state.Paths.Errors, DateTime.Now.ToString("yyyy-MM-dd")));
            return false;
        }

        Forward(file.Name, data, s);
        if (s.ArchiveProcessed)
            MoveTo(file, Path.Combine(state.Paths.Archive, DateTime.Now.ToString("yyyy-MM-dd")));
        else
            TryDelete(file);

        Interlocked.Increment(ref state.FilesProcessed);
        calls.Register(msg, "nis", file.Name);
        return true;
    }

    private void Forward(string name, byte[] data, AppSettings s)
    {
        if (string.IsNullOrWhiteSpace(s.ForwardDir)) return;
        try
        {
            Directory.CreateDirectory(s.ForwardDir);
            // najprv dočasný súbor, potom premenovanie, aby stará ACekarna nečítala rozpísaný súbor
            var tmp = Path.Combine(s.ForwardDir, name + ".tmp");
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, Path.Combine(s.ForwardDir, name), overwrite: true);
        }
        catch (Exception ex)
        {
            state.LogEvent("nis", "warning", $"Kópiu pre starú ACekarnu sa nepodarilo uložiť: {ex.Message}");
        }
    }

    private void MoveTo(FileInfo file, string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, file.Name);
            if (File.Exists(target))
                target = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(file.Name)}_{Guid.NewGuid():N}{file.Extension}");
            file.MoveTo(target);
        }
        catch (Exception ex)
        {
            log.LogWarning("Súbor {File} sa nedá presunúť ({Msg}), mažem ho, aby sa nespracoval znova", file.Name, ex.Message);
            TryDelete(file);
        }
    }

    private void TryDelete(FileInfo f)
    {
        try { f.Delete(); }
        catch (Exception ex) { log.LogError("Súbor {File} sa nedá zmazať: {Msg}", f.Name, ex.Message); }
    }

    private void SetDirError(string message)
    {
        if (state.WatchDirOk || state.WatchDirError != message)
        {
            state.LogEvent("nis", "error", message);
            log.LogWarning("{Message}", message);
        }
        state.WatchDirOk = false;
        state.WatchDirError = message;
    }

    private void EnsureWatcher(AppSettings s)
    {
        if (_watchedDir == s.WatchDir && _fsw is not null) return;
        _fsw?.Dispose();
        _fsw = null;
        _watchedDir = s.WatchDir;
        if (!Directory.Exists(s.WatchDir)) { _watchedDir = null; return; }
        try
        {
            _fsw = new FileSystemWatcher(s.WatchDir, "*." + s.Extension.TrimStart('.'))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true,
            };
            _fsw.Created += (_, _) => Wake();
            _fsw.Changed += (_, _) => Wake();
            _fsw.Renamed += (_, _) => Wake();
            _fsw.Error += (_, e) =>
            {
                log.LogWarning("FileSystemWatcher chyba: {Msg}", e.GetException().Message);
                _watchedDir = null; // nabudúce vytvoriť znova
            };
        }
        catch (Exception ex)
        {
            log.LogWarning("FileSystemWatcher sa nedá spustiť ({Msg}), ostáva pravidelná kontrola", ex.Message);
        }
    }

    private void Wake()
    {
        if (_signal.CurrentCount == 0) _signal.Release();
    }
}
