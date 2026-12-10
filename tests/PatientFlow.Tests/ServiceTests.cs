using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PatientFlow.Core;
using PatientFlow.Service.Api;
using PatientFlow.Service.Services;

namespace PatientFlow.Tests;

public sealed class ServiceFixture : WebApplicationFactory<Program>
{
    public TempDir Temp { get; } = new();
    public string NisDir => Temp.Sub("nis");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("PatientFlow:DataDir", Temp.Sub("data"));
        builder.UseSetting("PatientFlow:LegacyDir", Temp.Sub("no-legacy"));
        builder.UseEnvironment("Development");
    }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Temp.Dispose();
    }
}

public class ServiceTests : IClassFixture<ServiceFixture>
{
    private readonly ServiceFixture _f;
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions Json = Store.Json;

    public ServiceTests(ServiceFixture f)
    {
        _f = f;
        _http = f.CreateClient();
    }

    private void Configure(Action<AppSettings> change)
    {
        var store = _f.Get<Store>();
        var s = store.GetSettings();
        change(s);
        store.SaveSettings(s);
    }

    [Fact]
    public async Task Health_and_status_respond()
    {
        var h = await _http.GetFromJsonAsync<JsonElement>("/api/v1/health");
        Assert.Equal("ok", h.GetProperty("status").GetString());
        var s = await _http.GetFromJsonAsync<JsonElement>("/api/v1/status");
        Assert.Equal("PatientFlow Čakáreň", s.GetProperty("app").GetString());
        Assert.True(s.GetProperty("displays").GetArrayLength() >= 1);
    }

    [Fact]
    public async Task Console_and_player_pages_are_served()
    {
        Assert.Contains("PatientFlow Čakáreň", await _http.GetStringAsync("/"));
        Assert.Contains("EventSource", await _http.GetStringAsync("/player.html"));
    }

    [Fact]
    public async Task Manual_call_shows_on_display()
    {
        _f.Get<AppState>().Board.Clear();
        var resp = await _http.PostAsJsonAsync("/api/v1/calls", new { patientNo = "777", doorId = "1" });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var state = await _http.GetFromJsonAsync<JsonElement>("/api/v1/displays/tv1/state");
        Assert.Equal("777", state.GetProperty("placeholders").GetProperty("%CISPAC%").GetString());
        var calls = await _http.GetFromJsonAsync<JsonElement>("/api/v1/calls?limit=5");
        Assert.Contains(calls.EnumerateArray(), c => c.GetProperty("patientNo").GetString() == "777" && c.GetProperty("source").GetString() == "api");
    }

    [Fact]
    public async Task Manual_call_is_validated()
    {
        var resp = await _http.PostAsJsonAsync("/api/v1/calls", new { patientNo = "" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Invalid_settings_are_rejected()
    {
        var s = await _http.GetFromJsonAsync<AppSettings>("/api/v1/settings", Json);
        s!.PollIntervalS = 0;
        s.Doors.Add(new DoorConfig { Id = "5", DisplayId = "neexistuje" });
        var resp = await _http.PutAsJsonAsync("/api/v1/settings", s, Json);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").GetArrayLength() >= 2);
    }

    [Fact]
    public async Task Watcher_processes_nis_files_archives_and_forwards()
    {
        var nis = _f.NisDir;
        var fwd = Path.Combine(_f.Temp.Path, "kopia");
        Configure(s => { s.WatchDir = nis; s.ForwardDir = fwd; });
        File.WriteAllBytes(Path.Combine(nis, "20260101_080000_1_501.xml"), Samples.Xml("501", "1", "Ambulancia č. 1"));
        File.WriteAllBytes(Path.Combine(nis, "zly.xml"), "<nie je xml"u8.ToArray());
        File.WriteAllText(Path.Combine(nis, "ine.txt"), "ignorovať");

        var n = _f.Get<NisWatcher>().ScanOnce();

        Assert.Equal(1, n);
        Assert.False(File.Exists(Path.Combine(nis, "20260101_080000_1_501.xml")));
        Assert.False(File.Exists(Path.Combine(nis, "zly.xml")));
        Assert.True(File.Exists(Path.Combine(nis, "ine.txt")));
        Assert.True(File.Exists(Path.Combine(fwd, "20260101_080000_1_501.xml")));
        var paths = _f.Get<DataPaths>();
        Assert.Single(Directory.GetFiles(paths.Archive, "*_501.xml", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(paths.Errors, "zly.xml", SearchOption.AllDirectories));
        var call = _f.Get<Store>().GetCalls(null, 50).First(c => c.PatientNo == "501");
        Assert.Equal(("Ambulancia č. 1", "nis"), (call.DoorLabel, call.Source));
        Configure(s => s.ForwardDir = null);
    }

    [Fact]
    public async Task Missing_watch_dir_is_reported_in_status()
    {
        Configure(s => s.WatchDir = Path.Combine(_f.Temp.Path, "neexistuje"));
        _f.Get<NisWatcher>().ScanOnce();
        var s = await _http.GetFromJsonAsync<JsonElement>("/api/v1/status");
        Assert.False(s.GetProperty("nis").GetProperty("ok").GetBoolean());
        Assert.Contains(s.GetProperty("errors").EnumerateArray(), e => e.GetString()!.Contains("neexistuje"));
        Configure(s2 => s2.WatchDir = _f.NisDir);
    }

    [Fact]
    public async Task Media_upload_playlist_and_delete()
    {
        // 1x1 PNG
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        using var form = new MultipartFormDataContent { { new ByteArrayContent(png), "file", "oznam.png" }, { new StringContent("Oznam test"), "name" } };
        var resp = await _http.PostAsync("/api/v1/media", form);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var item = await resp.Content.ReadFromJsonAsync<MediaItem>(Json);
        Assert.Equal(("Oznam test", "image"), (item!.Name, item.Kind));

        var put = await _http.PutAsJsonAsync("/api/v1/playlists/tv1", new[] { new PlaylistEntry { MediaId = item.Id, DurationS = 7 } }, Json);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var pl = await _http.GetFromJsonAsync<JsonElement>("/api/v1/playlists/tv1");
        var first = pl.GetProperty("items")[0];
        Assert.Equal(7, first.GetProperty("durationS").GetInt32());
        var file = await _http.GetByteArrayAsync(first.GetProperty("url").GetString());
        Assert.Equal(png, file);

        Assert.Equal(HttpStatusCode.NoContent, (await _http.DeleteAsync($"/api/v1/media/{item.Id}")).StatusCode);
        pl = await _http.GetFromJsonAsync<JsonElement>("/api/v1/playlists/tv1");
        Assert.Equal(0, pl.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Fake_or_unsupported_media_is_rejected()
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent("nie je pptx"u8.ToArray()), "file", "oznam.pptx" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsync("/api/v1/media", form)).StatusCode);
        using var form2 = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3, 4, 5]), "file", "virus.exe" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsync("/api/v1/media", form2)).StatusCode);
    }

    [Fact]
    public async Task Player_heartbeat_marks_display_online()
    {
        await _http.PostAsJsonAsync("/api/v1/player/heartbeat", new { displayId = "tv1", mode = "Playlist", currentItem = "test" });
        var h = await _http.GetFromJsonAsync<JsonElement>("/api/v1/health");
        Assert.True(h.GetProperty("players")[0].GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task Metrics_are_exposed()
    {
        var m = await _http.GetStringAsync("/metrics");
        Assert.Contains("patientflow_up 1", m);
        Assert.Contains("patientflow_player_online{display=\"tv1\"}", m);
    }

    [Fact]
    public async Task Remote_requests_need_api_key()
    {
        var state = _f.Get<AppState>();
        var mw = new ApiKeyMiddleware(_ => Task.CompletedTask, state);

        HttpContext Ctx(string path, string? key)
        {
            var c = new DefaultHttpContext();
            c.Request.Path = path;
            c.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
            if (key is not null) c.Request.Headers["X-Api-Key"] = key;
            c.Response.Body = new MemoryStream();
            return c;
        }

        var noKey = Ctx("/api/v1/status", null);
        await mw.InvokeAsync(noKey);
        Assert.Equal(401, noKey.Response.StatusCode);

        var good = Ctx("/api/v1/status", state.Settings.ApiKey);
        await mw.InvokeAsync(good);
        Assert.Equal(200, good.Response.StatusCode);

        var page = Ctx("/index.html", null);
        await mw.InvokeAsync(page);
        Assert.Equal(200, page.Response.StatusCode);
    }

    [Fact]
    public async Task Sse_stream_sends_initial_state()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var resp = await _http.GetAsync("/api/v1/events?display=tv1", HttpCompletionOption.ResponseHeadersRead, cts.Token);
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(cts.Token));
        Assert.Equal("event: state", await reader.ReadLineAsync(cts.Token));
        Assert.StartsWith("data: {", await reader.ReadLineAsync(cts.Token));
    }
}
