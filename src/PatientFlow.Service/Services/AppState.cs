using System.Collections.Concurrent;
using PatientFlow.Core;

namespace PatientFlow.Service.Services;

/// <summary>Stav prehrávača jednej obrazovky, ako ho hlási heartbeat prehrávača.</summary>
public sealed record PlayerStatus(string DisplayId, string Mode, string? CurrentItem, string? Version, string? Error, DateTimeOffset LastSeen, int? ProcessId);

/// <summary>Spoločný stav služby.</summary>
public sealed class AppState
{
    public AppState(DataPaths paths, Store store, TimeProvider time)
    {
        Paths = paths;
        Store = store;
        Time = time;
        Board = new CallBoard(store.GetSettings);
        StartedAt = time.GetUtcNow();
    }

    public DataPaths Paths { get; }
    public Store Store { get; }
    public TimeProvider Time { get; }
    public CallBoard Board { get; }
    public DateTimeOffset StartedAt { get; }
    public AppSettings Settings => Store.GetSettings();

    public ConcurrentDictionary<string, PlayerStatus> Players { get; } = new();

    // stav sledovania adresára NIS
    public volatile bool WatchDirOk;
    public string? WatchDirError;
    public DateTimeOffset? LastPoll;
    public DateTimeOffset? LastCallAt;
    public long FilesProcessed;
    public long FilesFailed;
    public DateTimeOffset? LastHeartbeatOk;
    public string? LastHeartbeatError;

    public static string Version => typeof(AppState).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public void LogEvent(string component, string level, string message)
    {
        try { Store.AddEvent(new HealthEvent(Time.GetUtcNow(), component, level, message)); }
        catch { /* udalosti nesmú zhodiť službu */ }
    }
}
