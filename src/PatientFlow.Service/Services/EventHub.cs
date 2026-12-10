using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using PatientFlow.Core;

namespace PatientFlow.Service.Services;

/// <summary>Živé udalosti pre prehrávače a konzolu (Server-Sent Events).</summary>
public sealed class EventHub
{
    private readonly ConcurrentDictionary<Guid, (string? Display, Channel<string> Channel)> _subs = new();

    public int Subscribers => _subs.Count;

    public (Guid Id, ChannelReader<string> Reader) Subscribe(string? displayId)
    {
        var ch = Channel.CreateBounded<string>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });
        var id = Guid.NewGuid();
        _subs[id] = (displayId, ch);
        return (id, ch.Reader);
    }

    public void Unsubscribe(Guid id)
    {
        if (_subs.TryRemove(id, out var s)) s.Channel.Writer.TryComplete();
    }

    /// <summary>Pošle udalosť; ak je zadaná obrazovka, dostanú ju len jej odberatelia a konzoly (bez filtra).</summary>
    public void Publish(string type, object data, string? displayId = null)
    {
        var json = JsonSerializer.Serialize(new { type, displayId, data }, Store.Json);
        var line = $"event: {type}\ndata: {json.Replace("\n", "").Replace("\r", "")}\n\n";
        foreach (var (_, s) in _subs)
        {
            if (displayId is null || s.Display is null || s.Display == displayId)
                s.Channel.Writer.TryWrite(line);
        }
    }
}
