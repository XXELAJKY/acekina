namespace PatientFlow.Core;

public enum CallStatus { Queued, Showing, Shown, Expired }

/// <summary>Jedno vyvolanie. Ukladá sa len poradové číslo, nikdy meno ani rodné číslo.</summary>
public sealed record Call
{
    public long Id { get; init; }
    public required string PatientNo { get; init; }
    public required string DoorId { get; init; }
    public required string DoorLabel { get; init; }
    public required string DisplayId { get; init; }
    public DateTimeOffset ReceivedAt { get; init; }
    /// <summary>Kedy sa vyvolanie začne ukazovať (ak prišlo viac naraz, idú za sebou).</summary>
    public DateTimeOffset ShowAt { get; init; }
    public DateTimeOffset ShowUntil { get; init; }
    /// <summary>Kedy riadok zmizne z informačného okienka; null = nemazať (Expirace=0).</summary>
    public DateTimeOffset? ExpiresAt { get; init; }
    public string? SourceFile { get; init; }
    public string Source { get; init; } = "nis";

    public CallStatus StatusAt(DateTimeOffset t) =>
        t < ShowAt ? CallStatus.Queued
        : t < ShowUntil ? CallStatus.Showing
        : ExpiresAt is { } e && t >= e ? CallStatus.Expired
        : CallStatus.Shown;
}

/// <summary>Stav jednej obrazovky v danom okamihu.</summary>
public sealed record DisplayState(string DisplayId, Call? Current, IReadOnlyList<Call> Info, int Queued);

/// <summary>
/// Logika vyvolávania ako v ACekarne: vyvolanie svieti Doba sekúnd, viac volaní na jednu obrazovku ide za sebou,
/// informačné okienko drží posledných Radky volaní a maže ich po Expirace sekundách.
/// Trieda je bezpečná pre viac vlákien a nezávislá od času (čas sa podáva zvonka), takže sa dá testovať.
/// </summary>
public sealed class CallBoard
{
    private readonly object _lock = new();
    private readonly List<Call> _calls = [];
    private readonly Func<AppSettings> _settings;

    public CallBoard(Func<AppSettings> settings) => _settings = settings;

    public Call Add(NisMessage msg, DateTimeOffset now, string source = "nis", string? sourceFile = null, long id = 0)
    {
        var s = _settings();
        var displayId = s.DisplayIdForDoor(msg.DoorId);
        lock (_lock)
        {
            var lastEnd = _calls.Where(c => c.DisplayId == displayId).Select(c => c.ShowUntil).DefaultIfEmpty(now).Max();
            var showAt = lastEnd > now ? lastEnd : now;
            var call = new Call
            {
                Id = id,
                PatientNo = msg.PatientNo,
                DoorId = msg.DoorId,
                DoorLabel = s.DoorLabel(msg.DoorId, msg.DoorLabel),
                DisplayId = displayId,
                ReceivedAt = now,
                ShowAt = showAt,
                ShowUntil = showAt.AddSeconds(s.CallDisplayS),
                ExpiresAt = s.ExpiryS > 0 ? showAt.AddSeconds(s.ExpiryS) : null,
                SourceFile = sourceFile,
                Source = source,
            };
            _calls.Add(call);
            Prune(now, s);
            return call;
        }
    }

    /// <summary>Doplní id po uložení do databázy.</summary>
    public void SetId(Call call, long id)
    {
        lock (_lock)
        {
            var i = _calls.IndexOf(call);
            if (i >= 0) _calls[i] = call with { Id = id };
        }
    }

    public DisplayState GetState(string displayId, DateTimeOffset now)
    {
        var s = _settings();
        lock (_lock)
        {
            var mine = _calls.Where(c => c.DisplayId == displayId).ToList();
            var current = mine.FirstOrDefault(c => c.StatusAt(now) == CallStatus.Showing);
            var info = mine
                .Where(c => c.StatusAt(now) is CallStatus.Showing or CallStatus.Shown)
                .OrderByDescending(c => c.ShowAt)
                .Take(s.InfoRows)
                .ToList();
            var queued = mine.Count(c => c.StatusAt(now) == CallStatus.Queued);
            return new DisplayState(displayId, current, info, queued);
        }
    }

    public IReadOnlyList<Call> Recent(int max = 50)
    {
        lock (_lock) return _calls.OrderByDescending(c => c.ReceivedAt).Take(max).ToList();
    }

    public void Clear()
    {
        lock (_lock) _calls.Clear();
    }

    private void Prune(DateTimeOffset now, AppSettings s)
    {
        // v pamäti stačí to, čo ešte môže byť na obrazovke
        _calls.RemoveAll(c => c.ExpiresAt is { } e && e < now && c.ShowUntil < now);
        if (_calls.Count > 500)
            _calls.RemoveRange(0, _calls.Count - 500);
    }
}
