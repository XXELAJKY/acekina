using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using PatientFlow.Core;
using PatientFlow.Service.Services;

namespace PatientFlow.Service.Api;

public sealed record ManualCallRequest(string PatientNo, string? DoorId);
public sealed record PlayerHeartbeat(string DisplayId, string? Mode, string? CurrentItem, string? Version, string? Error, int? ProcessId);

public static class Endpoints
{
    public static void MapPatientFlowApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/v1");

        api.MapGet("/health", (AppState state) =>
        {
            var now = state.Time.GetUtcNow();
            var players = state.Settings.Displays.Select(d => new
            {
                displayId = d.Id,
                online = state.Players.TryGetValue(d.Id, out var p) && now - p.LastSeen < TimeSpan.FromSeconds(60),
            }).ToList();
            return Results.Ok(new { status = "ok", service = true, nisDirOk = state.WatchDirOk, players, time = now });
        });

        api.MapGet("/status", (StatusBuilder status) => Results.Ok(status.Build()));

        // ---- volania ----
        api.MapGet("/calls", (AppState state, DateTimeOffset? since, int? limit) =>
            Results.Ok(state.Store.GetCalls(since, Math.Clamp(limit ?? 100, 1, 1000))));

        api.MapPost("/calls", (ManualCallRequest req, CallService calls, AppState state) =>
        {
            if (string.IsNullOrWhiteSpace(req.PatientNo) || req.PatientNo.Length > 20)
                return Results.BadRequest(new { error = "Zadajte poradové číslo (max. 20 znakov)." });
            var door = string.IsNullOrWhiteSpace(req.DoorId) ? state.Settings.Doors.FirstOrDefault()?.Id ?? "1" : req.DoorId.Trim();
            var call = calls.Register(new NisMessage(req.PatientNo.Trim(), door, null), "api");
            return Results.Created($"/api/v1/calls/{call.Id}", call);
        });

        // ---- nastavenia ----
        api.MapGet("/settings", (AppState state, HttpContext ctx) =>
        {
            var s = state.Settings;
            // API kľúč ukážeme len lokálne
            if (!ApiKeyMiddleware.IsLocal(ctx))
                s = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, Store.Json), Store.Json)!.WithMaskedKey();
            return Results.Ok(s);
        });

        api.MapPut("/settings", (AppSettings incoming, AppState state, EventHub hub) =>
        {
            if (incoming.ApiKey == AppSettingsExtensions.Mask) incoming.ApiKey = state.Settings.ApiKey;
            var errors = incoming.Validate();
            if (errors.Count > 0) return Results.BadRequest(new { errors });
            var portChanged = incoming.ConsolePort != state.Settings.ConsolePort || incoming.AllowRemote != state.Settings.AllowRemote;
            state.Store.SaveSettings(incoming);
            state.LogEvent("settings", "info", "Nastavenia zmenené.");
            hub.Publish("settings", new { changed = true });
            hub.Publish("playlist", new { });
            return Results.Ok(new { saved = true, restartRequired = portChanged });
        });

        // ---- médiá ----
        api.MapGet("/media", (AppState state, MediaLibrary lib) =>
            Results.Ok(state.Store.GetMedia().Select(m => new { media = m, slides = lib.Slides(m.Id).Count })));

        api.MapPost("/media", async (HttpRequest req, MediaLibrary lib, CancellationToken ct) =>
        {
            if (!req.HasFormContentType) return Results.BadRequest(new { error = "Očakáva sa multipart/form-data so súborom file." });
            var form = await req.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null) return Results.BadRequest(new { error = "Chýba súbor (pole file)." });
            DateOnly? Date(string k) => DateOnly.TryParse(form[k].FirstOrDefault(), out var d) ? d : null;
            try
            {
                await using var s = file.OpenReadStream();
                var item = await lib.AddAsync(s, file.FileName, form["name"].FirstOrDefault(), Date("validFrom"), Date("validTo"),
                    form["replaceId"].FirstOrDefault(), ct);
                return Results.Created($"/api/v1/media/{item.Id}", item);
            }
            catch (MediaRejectedException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).DisableAntiforgery();

        api.MapDelete("/media/{id}", (string id, MediaLibrary lib) => lib.Delete(id) ? Results.NoContent() : Results.NotFound());

        api.MapGet("/media/{id}/file", (string id, AppState state, MediaLibrary lib) =>
        {
            var m = state.Store.GetMedia(id);
            if (m is null) return Results.NotFound();
            return Results.File(lib.FilePath(m), MediaKinds.ContentType(m.FileName), enableRangeProcessing: true,
                fileDownloadName: m.Kind == MediaKinds.Presentation ? m.Name + Path.GetExtension(m.FileName) : null);
        });

        api.MapGet("/media/{id}/slides/{file}", (string id, string file, MediaLibrary lib) =>
        {
            if (file.Contains("..") || file.Contains('/') || file.Contains('\\')) return Results.BadRequest();
            var path = Path.Combine(lib.PreviewDir(id), file);
            return File.Exists(path) ? Results.File(path, "image/png") : Results.NotFound();
        });

        // ---- obrazovky a playlisty ----
        api.MapGet("/displays", (StatusBuilder status, AppState state) => Results.Ok(state.Settings.Displays));

        api.MapGet("/displays/{id}/state", (string id, AppState state) =>
            state.Settings.Displays.Any(d => d.Id == id) ? Results.Ok(DisplayTicker.Snapshot(state, id)) : Results.NotFound());

        api.MapGet("/playlists/{displayId}", (string displayId, AppState state, MediaLibrary lib) =>
        {
            var d = state.Settings.Displays.FirstOrDefault(x => x.Id == displayId);
            return d is null ? Results.NotFound() : Results.Ok(ResolvePlaylist(d, state, lib));
        });

        api.MapPut("/playlists/{displayId}", (string displayId, List<PlaylistEntry> entries, AppState state, EventHub hub) =>
        {
            var s = state.Settings;
            var d = s.Displays.FirstOrDefault(x => x.Id == displayId);
            if (d is null) return Results.NotFound();
            var known = state.Store.GetMedia().Select(m => m.Id).ToHashSet();
            var unknown = entries.Where(e => !known.Contains(e.MediaId)).Select(e => e.MediaId).ToList();
            if (unknown.Count > 0) return Results.BadRequest(new { error = "Neznáme médiá: " + string.Join(", ", unknown) });
            d.Playlist = entries.Select(e => new PlaylistEntry { MediaId = e.MediaId, DurationS = Math.Clamp(e.DurationS, 0, 3600) }).ToList();
            state.Store.SaveSettings(s);
            hub.Publish("playlist", new { displayId }, displayId);
            return Results.Ok(d.Playlist);
        });

        // ---- prehrávač ----
        api.MapPost("/player/heartbeat", (PlayerHeartbeat hb, AppState state) =>
        {
            var prev = state.Players.TryGetValue(hb.DisplayId, out var p) ? p : null;
            state.Players[hb.DisplayId] = new PlayerStatus(hb.DisplayId, hb.Mode ?? "?", hb.CurrentItem, hb.Version, hb.Error, state.Time.GetUtcNow(), hb.ProcessId);
            if (prev?.Error != hb.Error && hb.Error is not null) state.LogEvent("player", "error", $"{hb.DisplayId}: {hb.Error}");
            return Results.Ok(new { ok = true });
        });

        api.MapPost("/player/restart", (string? display, EventHub hub, AppState state) =>
        {
            hub.Publish("restart", new { reason = "api" }, display);
            state.LogEvent("player", "info", $"Vyžiadaný reštart prehrávača {display ?? "(všetky)"}.");
            return Results.Accepted();
        });

        // ---- udalosti a log ----
        api.MapGet("/events", async (HttpContext ctx, EventHub hub, AppState state, string? display) =>
        {
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            var (id, reader) = hub.Subscribe(display);
            try
            {
                // hneď pošleme aktuálny stav, aby prehrávač nečakal
                if (display is not null && state.Settings.Displays.Any(d => d.Id == display))
                {
                    var json = JsonSerializer.Serialize(new { type = "state", displayId = display, data = DisplayTicker.Snapshot(state, display) }, Store.Json);
                    await ctx.Response.WriteAsync($"event: state\ndata: {json}\n\n", ctx.RequestAborted);
                }
                await ctx.Response.WriteAsync(": ok\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                while (!ctx.RequestAborted.IsCancellationRequested)
                {
                    var waitTask = reader.WaitToReadAsync(ctx.RequestAborted).AsTask();
                    var done = await Task.WhenAny(waitTask, Task.Delay(TimeSpan.FromSeconds(20), ctx.RequestAborted));
                    if (done != waitTask)
                    {
                        await ctx.Response.WriteAsync(": ping\n\n", ctx.RequestAborted); // udržiava spojenie
                    }
                    else
                    {
                        if (!await waitTask) break;
                        while (reader.TryRead(out var msg))
                            await ctx.Response.WriteAsync(msg, ctx.RequestAborted);
                    }
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                hub.Unsubscribe(id);
            }
        });

        api.MapGet("/log", (AppState state, int? limit, string? level) =>
            Results.Ok(state.Store.GetEvents(Math.Clamp(limit ?? 100, 1, 1000), level)));

        // ---- Prometheus ----
        app.MapGet("/metrics", (AppState state) =>
        {
            var now = state.Time.GetUtcNow();
            var sb = new StringBuilder();
            void M(string name, string help, double value, string labels = "")
            {
                sb.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
                sb.Append("# TYPE ").Append(name).Append(" gauge\n");
                sb.Append(name).Append(labels).Append(' ').Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            }
            M("patientflow_up", "Služba beží", 1);
            M("patientflow_uptime_seconds", "Čas behu služby", (now - state.StartedAt).TotalSeconds);
            M("patientflow_nis_dir_ok", "Adresár NIS je dostupný", state.WatchDirOk ? 1 : 0);
            M("patientflow_files_processed_total", "Spracované XML z NIS", Interlocked.Read(ref state.FilesProcessed));
            M("patientflow_files_failed_total", "Chybné XML z NIS", Interlocked.Read(ref state.FilesFailed));
            M("patientflow_memory_bytes", "Pamäť procesu", Environment.WorkingSet);
            foreach (var d in state.Settings.Displays)
            {
                var online = state.Players.TryGetValue(d.Id, out var p) && now - p.LastSeen < TimeSpan.FromSeconds(60);
                sb.Append($"patientflow_player_online{{display=\"{d.Id}\"}} {(online ? 1 : 0)}\n");
            }
            return Results.Text(sb.ToString(), "text/plain; version=0.0.4");
        });
    }

    public static object ResolvePlaylist(DisplayConfig d, AppState state, MediaLibrary lib)
    {
        var media = state.Store.GetMedia().ToDictionary(m => m.Id);
        var today = DateOnly.FromDateTime(state.Time.GetLocalNow().DateTime);
        var items = new List<object>();
        foreach (var e in d.Playlist)
        {
            if (!media.TryGetValue(e.MediaId, out var m) || !m.IsValidOn(today)) continue;
            if (m.Kind == MediaKinds.Presentation)
            {
                // prezentácia = jej slajdy ako obrázky
                foreach (var slide in lib.Slides(m.Id))
                    items.Add(new { type = "image", url = $"/api/v1/media/{m.Id}/slides/{slide}", durationS = e.DurationS, mediaId = m.Id, name = $"{m.Name} ({slide})" });
            }
            else
            {
                items.Add(new { type = m.Kind, url = $"/api/v1/media/{m.Id}/file", durationS = e.DurationS, mediaId = m.Id, name = m.Name });
            }
        }
        var loop = d.LoopMediaId is not null && media.TryGetValue(d.LoopMediaId, out var lm) ? lm : null;
        var tpl = d.CallTemplateMediaId is not null && media.TryGetValue(d.CallTemplateMediaId, out var tm) ? tm : null;
        return new
        {
            displayId = d.Id,
            name = d.Name,
            siteName = state.Settings.SiteName,
            mode = d.Mode.ToString(),
            gong = d.Gong,
            items,
            loop = loop is null ? null : new { loop.Id, loop.Name, file = lib.FilePath(loop), url = $"/api/v1/media/{loop.Id}/file", ext = Path.GetExtension(loop.FileName) },
            callTemplate = tpl is null ? null : new { tpl.Id, tpl.Name, file = lib.FilePath(tpl), url = $"/api/v1/media/{tpl.Id}/file", ext = Path.GetExtension(tpl.FileName) },
        };
    }
}

public static class AppSettingsExtensions
{
    public const string Mask = "********";

    public static AppSettings WithMaskedKey(this AppSettings s)
    {
        if (!string.IsNullOrEmpty(s.ApiKey)) s.ApiKey = Mask;
        return s;
    }
}
