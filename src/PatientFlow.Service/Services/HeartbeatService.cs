using System.Net.Http.Json;

namespace PatientFlow.Service.Services;

/// <summary>
/// Voliteľný heartbeat do centrálnej aplikácie: služba každú minútu pošle svoj stav na CentralUrl.
/// Centrála tak vidí výpadok, aj keď sa nevie pripojiť dovnútra siete pracoviska.
/// </summary>
public sealed class HeartbeatService(AppState state, StatusBuilder status, IHttpClientFactory http, ILogger<HeartbeatService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
        while (!ct.IsCancellationRequested)
        {
            var s = state.Settings;
            if (!string.IsNullOrWhiteSpace(s.CentralUrl))
            {
                try
                {
                    var client = http.CreateClient("central");
                    using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(s.CentralUrl.TrimEnd('/') + "/"), "api/v1/heartbeat"))
                    {
                        Content = JsonContent.Create(status.Build(), options: PatientFlow.Core.Store.Json),
                    };
                    if (!string.IsNullOrEmpty(s.ApiKey)) req.Headers.Add("X-Api-Key", s.ApiKey);
                    using var resp = await client.SendAsync(req, ct);
                    resp.EnsureSuccessStatusCode();
                    state.LastHeartbeatOk = state.Time.GetUtcNow();
                    state.LastHeartbeatError = null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    if (state.LastHeartbeatError is null)
                        log.LogWarning("Heartbeat do centrály zlyhal: {Msg}", ex.Message);
                    state.LastHeartbeatError = ex.Message;
                }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(10, s.HeartbeatIntervalS)), ct); }
            catch (OperationCanceledException) { break; }
        }
    }
}
