using Microsoft.Web.WebView2.WinForms;

namespace PatientFlow.Player.Engines;

/// <summary>
/// Režim playlist (predvolený): WebView2 zobrazí stránku player.html zo služby. Obrázky, videá (HW dekódovanie),
/// vyvolanie ako vrstva s gongom. Najľahší režim pre slabé mini-PC, nezávisí od Office.
/// </summary>
public sealed class WebEngine : IDisplayEngine
{
    private WebView2? _view;

    public string? CurrentItem => "playlist";
    public string? Error { get; private set; }

    public async Task StartAsync(DisplayForm form, ServiceClient client, PlaylistInfo info)
    {
        _view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
        form.Controls.Add(_view);
        var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatientFlow", "WebView2");
        var env = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(null, dataDir,
            new Microsoft.Web.WebView2.Core.CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
        await _view.EnsureCoreWebView2Async(env);
        var s = _view.CoreWebView2.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDevToolsEnabled = false;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        _view.CoreWebView2.ProcessFailed += (_, e) =>
        {
            Error = $"WebView2: {e.ProcessFailedKind}";
            _view.Reload();
        };
        // heartbeat posiela samotná stránka (player.html)
        _view.Source = new Uri(client.BaseUri, $"/player.html?display={Uri.EscapeDataString(form.Display.Id)}");
    }

    public void OnState(StateDto state) { /* stránka má vlastné spojenie so službou */ }

    public void Dispose()
    {
        _view?.Dispose();
        _view = null;
    }
}
