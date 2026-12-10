using PatientFlow.Core;

namespace PatientFlow.Service.Services;

public sealed record DisplayStateDto(
    string DisplayId,
    Call? Current,
    IReadOnlyList<Call> Info,
    int Queued,
    IReadOnlyDictionary<string, string> Placeholders,
    int CallDisplayS,
    bool Gong);

/// <summary>
/// Každých 500 ms prepočíta stav každej obrazovky (vyvolanie, informačné okienko, fronta)
/// a pri zmene ho pošle prehrávaču. Tak sa správne striedajú volania, ktoré prišli naraz, a mažú sa staré riadky.
/// </summary>
public sealed class DisplayTicker(AppState state, EventHub hub) : BackgroundService
{
    private readonly Dictionary<string, string> _last = new();

    public static DisplayStateDto Snapshot(AppState state, string displayId)
    {
        var s = state.Settings;
        var now = state.Time.GetUtcNow();
        var st = state.Board.GetState(displayId, now);
        var display = s.Displays.FirstOrDefault(d => d.Id == displayId);
        return new DisplayStateDto(displayId, st.Current, st.Info, st.Queued,
            Placeholders.Build(st.Current, st.Info, now, s.InfoRows), s.CallDisplayS, display?.Gong ?? true);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500), state.Time);
        while (await timer.WaitForNextTickAsync(ct))
        {
            foreach (var d in state.Settings.Displays)
            {
                var snap = Snapshot(state, d.Id);
                var key = $"{snap.Current?.Id}:{snap.Current?.ShowAt:O}|{string.Join(",", snap.Info.Select(i => $"{i.Id}:{i.ShowAt:O}"))}|{snap.Queued}";
                if (_last.TryGetValue(d.Id, out var prev) && prev == key) continue;
                _last[d.Id] = key;
                hub.Publish("state", snap, d.Id);
            }
        }
    }
}
