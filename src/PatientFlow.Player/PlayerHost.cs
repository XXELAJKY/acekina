using PatientFlow.Core;

namespace PatientFlow.Player;

/// <summary>Spustí okno pre každú obrazovku; čaká na službu, ak ešte nebeží.</summary>
public sealed class PlayerHost : ApplicationContext
{
    private readonly ServiceClient _client;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<DisplayForm> _forms = [];
    private readonly NotifyIcon _tray;

    public bool RestartRequested { get; private set; }

    public PlayerHost(ServiceClient client)
    {
        _client = client;
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PatientFlow Čakáreň – prehrávač",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip(),
        };
        _tray.ContextMenuStrip.Items.Add("Otvoriť konzolu", null, (_, _) => OpenConsole());
        _tray.ContextMenuStrip.Items.Add("Reštartovať prehrávač", null, (_, _) => Restart());
        _tray.ContextMenuStrip.Items.Add("Ukončiť", null, (_, _) => ExitThread());
        // TV pripojená cez HDMI nesmie zhasnúť: zakázať uspanie displeja a šetrič, kým prehrávač beží
        SetThreadExecutionState(EsContinuous | EsDisplayRequired | EsSystemRequired);
        _ = StartAsync();
    }

    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001, EsDisplayRequired = 0x00000002;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private async Task StartAsync()
    {
        List<DisplayConfig> displays = [];
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                displays = await _client.GetDisplaysAsync(_cts.Token);
                break;
            }
            catch (Exception) when (!_cts.IsCancellationRequested)
            {
                _tray.Text = "PatientFlow – čakám na službu…";
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
        _tray.Text = "PatientFlow Čakáreň – prehrávač";
        foreach (var d in displays)
        {
            var form = new DisplayForm(d, _client, this);
            _forms.Add(form);
            form.Show();
        }
    }

    public void Restart()
    {
        RestartRequested = true;
        ExitThread();
    }

    private void OpenConsole()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_client.BaseUri.ToString()) { UseShellExecute = true }); }
        catch { /* bez prehliadača */ }
    }

    protected override void ExitThreadCore()
    {
        _cts.Cancel();
        foreach (var f in _forms.ToList()) f.Close();
        _tray.Visible = false;
        _tray.Dispose();
        SetThreadExecutionState(EsContinuous);
        base.ExitThreadCore();
    }
}
