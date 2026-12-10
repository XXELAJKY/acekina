using System.Net.Http.Json;
using System.Text.Json;
using PatientFlow.Core;

namespace PatientFlow.Player;

public sealed record PlaylistInfo(string DisplayId, string Name, string Mode, bool Gong, MediaRef? Loop, MediaRef? CallTemplate);
public sealed record MediaRef(string Id, string Name, string File, string Url, string Ext);
public sealed record CallDto(long Id, string PatientNo, string DoorLabel, DateTimeOffset ShowAt);
public sealed record StateDto(string DisplayId, CallDto? Current, List<CallDto> Info, Dictionary<string, string> Placeholders, int CallDisplayS, bool Gong);

/// <summary>Komunikácia so službou: konfigurácia, živé udalosti (SSE), heartbeat.</summary>
public sealed class ServiceClient(Uri baseUri)
{
    private readonly HttpClient _http = new() { BaseAddress = baseUri, Timeout = Timeout.InfiniteTimeSpan };

    public Uri BaseUri => baseUri;

    public async Task<List<DisplayConfig>> GetDisplaysAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        return await _http.GetFromJsonAsync<List<DisplayConfig>>("/api/v1/displays", Store.Json, cts.Token) ?? [];
    }

    public async Task<PlaylistInfo?> GetPlaylistAsync(string displayId, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        return await _http.GetFromJsonAsync<PlaylistInfo>($"/api/v1/playlists/{Uri.EscapeDataString(displayId)}", Store.Json, cts.Token);
    }

    public async Task HeartbeatAsync(string displayId, string mode, string? item, string? error)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _http.PostAsJsonAsync("/api/v1/player/heartbeat", new
            {
                displayId, mode, currentItem = item, error,
                version = typeof(ServiceClient).Assembly.GetName().Version?.ToString(3),
                processId = Environment.ProcessId,
            }, cts.Token);
        }
        catch { /* služba nebeží, skúsime nabudúce */ }
    }

    /// <summary>Číta Server-Sent Events pre obrazovku; po výpadku sa znovu pripojí.</summary>
    public async Task ListenAsync(string displayId, Action<string, JsonElement> onEvent, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/events?display={Uri.EscapeDataString(displayId)}");
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
                string? type = null;
                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line is null) break;
                    if (line.StartsWith("event: ", StringComparison.Ordinal)) type = line[7..];
                    else if (line.StartsWith("data: ", StringComparison.Ordinal) && type is not null)
                    {
                        using var doc = JsonDocument.Parse(line[6..]);
                        onEvent(type, doc.RootElement.GetProperty("data").Clone());
                        type = null;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch { /* služba sa reštartuje */ }
            await Task.Delay(TimeSpan.FromSeconds(3), ct).ContinueWith(_ => { });
        }
    }

    public static StateDto? ParseState(JsonElement e) => e.Deserialize<StateDto>(Store.Json);
}
