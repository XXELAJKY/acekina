using System.Text.Json;
using PatientFlow.Core;
using PatientFlow.Player.Engines;

namespace PatientFlow.Player;

/// <summary>Okno na celý monitor pre jednu obrazovku. Obsah kreslí zvolený engine (playlist, PowerPoint, LibreOffice).</summary>
public sealed class DisplayForm : Form
{
    private readonly ServiceClient _client;
    private readonly PlayerHost _host;
    private readonly CancellationTokenSource _cts = new();
    private readonly System.Windows.Forms.Timer _heartbeat = new() { Interval = 15000 };
    private DisplayConfig _display;
    private IDisplayEngine? _engine;
    private string? _engineKey;

    public DisplayForm(DisplayConfig display, ServiceClient client, PlayerHost host)
    {
        _display = display;
        _client = client;
        _host = host;
        Text = $"PatientFlow – {display.Name}";
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Color.Black;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Cursor.Hide();
        PlaceOnMonitor();
        _heartbeat.Tick += async (_, _) => await _client.HeartbeatAsync(_display.Id, _display.Mode.ToString(), _engine?.CurrentItem, _engine?.Error);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => BeginInvoke(PlaceOnMonitor);
    }

    public DisplayConfig Display => _display;
    public Rectangle MonitorBounds { get; private set; }

    private void PlaceOnMonitor()
    {
        var screens = Screen.AllScreens;
        var screen = _display.MonitorIndex >= 0 && _display.MonitorIndex < screens.Length ? screens[_display.MonitorIndex] : Screen.PrimaryScreen!;
        MonitorBounds = screen.Bounds;
        Bounds = screen.Bounds;
        TopMost = true;
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await ReloadAsync();
        _heartbeat.Start();
        _ = _client.ListenAsync(_display.Id, (type, data) => BeginInvoke(() => OnServerEvent(type, data)), _cts.Token);
        await _client.HeartbeatAsync(_display.Id, _display.Mode.ToString(), null, null);
    }

    private async void OnServerEvent(string type, JsonElement data)
    {
        switch (type)
        {
            case "state":
                if (ServiceClient.ParseState(data) is { } st)
                {
                    try { _engine?.OnState(st); }
                    catch (Exception ex) { ReportError(ex); }
                }
                break;
            case "settings":
            case "playlist":
                await ReloadAsync();
                break;
            case "restart":
                _host.Restart();
                break;
        }
    }

    /// <summary>Načíta nastavenia obrazovky; ak sa zmenil režim alebo prezentácie, vymení engine.</summary>
    private async Task ReloadAsync()
    {
        try
        {
            var displays = await _client.GetDisplaysAsync(_cts.Token);
            var d = displays.FirstOrDefault(x => x.Id == _display.Id);
            if (d is null) { Close(); return; }
            _display = d;
            PlaceOnMonitor();
            var info = await _client.GetPlaylistAsync(d.Id, _cts.Token);
            if (info is null) return;
            var key = $"{d.Mode}|{info.Loop?.File}|{info.CallTemplate?.File}|{d.MonitorIndex}";
            if (key == _engineKey && _engine is not null) { _engine.OnPlaylistChanged(); return; }

            _engine?.Dispose();
            Controls.Clear();
            _engine = d.Mode switch
            {
                DisplayMode.PowerPoint => new PowerPointEngine(),
                DisplayMode.LibreOffice => new LibreOfficeEngine(),
                _ => new WebEngine(),
            };
            _engineKey = key;
            await _engine.StartAsync(this, _client, info);
        }
        catch (Exception ex)
        {
            ReportError(ex);
            // pri chybe PowerPointu/LibreOffice prejdeme na playlist, aby TV nebola čierna
            if (_engine is not WebEngine)
            {
                _engine?.Dispose();
                Controls.Clear();
                _engine = new WebEngine();
                _engineKey = "fallback";
                try { await _engine.StartAsync(this, _client, (await _client.GetPlaylistAsync(_display.Id, _cts.Token))!); }
                catch (Exception ex2) { ReportError(ex2); }
            }
        }
    }

    private void ReportError(Exception ex)
    {
        _ = _client.HeartbeatAsync(_display.Id, _display.Mode.ToString(), _engine?.CurrentItem, ex.Message);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cts.Cancel();
        _heartbeat.Stop();
        _engine?.Dispose();
        base.OnFormClosed(e);
    }
}
