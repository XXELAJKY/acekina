namespace PatientFlow.Service.Services;

/// <summary>Zostaví stav pre /api/v1/status, heartbeat a konzolu.</summary>
public sealed class StatusBuilder(AppState state, EventHub hub)
{
    public object Build()
    {
        var s = state.Settings;
        var now = state.Time.GetUtcNow();
        var displays = s.Displays.Select(d =>
        {
            state.Players.TryGetValue(d.Id, out var p);
            var online = p is not null && now - p.LastSeen < TimeSpan.FromSeconds(60);
            var snap = DisplayTicker.Snapshot(state, d.Id);
            return new
            {
                d.Id,
                d.Name,
                mode = d.Mode.ToString(),
                playerOnline = online,
                playerLastSeen = p?.LastSeen,
                currentItem = p?.CurrentItem,
                playerError = p?.Error,
                current = snap.Current?.PatientNo,
                queued = snap.Queued,
            };
        }).ToList();

        var errors = new List<string>();
        if (!state.WatchDirOk && state.WatchDirError is not null) errors.Add(state.WatchDirError);
        errors.AddRange(displays.Where(d => !d.playerOnline).Select(d => $"Prehrávač obrazovky {d.Name} neodpovedá."));
        if (state.LastHeartbeatError is not null) errors.Add($"Centrála: {state.LastHeartbeatError}");

        var last = state.Board.Recent(1).FirstOrDefault();
        return new
        {
            app = "PatientFlow Čakáreň",
            version = AppState.Version,
            site = s.SiteName,
            machine = Environment.MachineName,
            os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            time = now,
            startedAt = state.StartedAt,
            uptimeS = (long)(now - state.StartedAt).TotalSeconds,
            healthy = errors.Count == 0,
            errors,
            nis = new
            {
                dir = s.WatchDir,
                ok = state.WatchDirOk,
                error = state.WatchDirError,
                lastPoll = state.LastPoll,
                filesProcessed = Interlocked.Read(ref state.FilesProcessed),
                filesFailed = Interlocked.Read(ref state.FilesFailed),
                forwardDir = s.ForwardDir,
            },
            lastCall = last is null ? null : new { last.PatientNo, last.DoorLabel, last.ReceivedAt },
            callsToday = state.Store.CountCalls(new DateTimeOffset(now.LocalDateTime.Date, now.ToLocalTime().Offset)),
            displays,
            eventSubscribers = hub.Subscribers,
            memoryMb = Environment.WorkingSet / 1024 / 1024,
            heartbeat = new { url = s.CentralUrl, lastOk = state.LastHeartbeatOk, error = state.LastHeartbeatError },
        };
    }
}
