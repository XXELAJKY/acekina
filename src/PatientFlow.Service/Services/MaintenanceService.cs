namespace PatientFlow.Service.Services;

/// <summary>Raz za hodinu zmaže staré volania, udalosti a archív XML podľa RetentionDays.</summary>
public sealed class MaintenanceService(AppState state, ILogger<MaintenanceService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { Run(); }
            catch (Exception ex) { log.LogWarning("Údržba zlyhala: {Msg}", ex.Message); }
            try { await Task.Delay(TimeSpan.FromHours(1), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    public void Run()
    {
        var days = state.Settings.RetentionDays;
        if (days <= 0) return;
        var cutoff = state.Time.GetUtcNow().AddDays(-days);
        state.Store.DeleteOlderThan(cutoff);
        foreach (var root in new[] { state.Paths.Archive, state.Paths.Errors })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (DateTime.TryParseExact(Path.GetFileName(dir), "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var d)
                    && d < cutoff.LocalDateTime.Date)
                {
                    try { Directory.Delete(dir, recursive: true); } catch { /* nabudúce */ }
                }
            }
        }
    }
}
