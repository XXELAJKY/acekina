using System.Runtime.InteropServices;
using PatientFlow.Core;

namespace PatientFlow.Player.Engines;

/// <summary>
/// Režim PowerPoint: ovládanie MS PowerPointu cez COM ako stará ACekarna (ppt, pptx, odp od PowerPointu 2013).
/// Slučka oznamov (Presentace1) beží ako kiosk prezentácia, zástupné texty %STAPRO% / %INFO% sa priebežne prepisujú.
/// Pri vyvolaní sa otvorí kópia šablóny (Presentace2) s dosadeným %CISPAC%, %DATUM%, %CAS% ... a po Doba sekundách sa zavrie.
/// Late binding (dynamic) – funguje s ľubovoľnou verziou Office bez interop knižníc.
/// </summary>
public sealed class PowerPointEngine : IDisplayEngine
{
    private const int MsoTrue = -1, MsoFalse = 0, PpShowTypeKiosk = 3;

    private dynamic? _app;
    private dynamic? _loop;
    private dynamic? _call;
    private string? _callCopy;
    private string? _templatePath;
    private List<(dynamic Shape, string Original)> _loopShapes = [];
    private List<(dynamic Shape, string Original)> _callShapes = [];
    private DisplayForm? _form;
    private long _shownCallId = -1;
    private DateTimeOffset _shownAt;

    public string? CurrentItem { get; private set; }
    public string? Error { get; private set; }

    public Task StartAsync(DisplayForm form, ServiceClient client, PlaylistInfo info)
    {
        _form = form;
        if (info.Loop is null) throw new InvalidOperationException("Režim PowerPoint: nie je nastavená slučka oznamov (Presentace1).");
        var type = Type.GetTypeFromProgID("PowerPoint.Application")
                   ?? throw new InvalidOperationException("MS PowerPoint nie je nainštalovaný. Zvoľte režim playlist alebo LibreOffice.");
        _app = Activator.CreateInstance(type)!;
        _templatePath = info.CallTemplate?.File;

        _loop = Open(info.Loop.File);
        _loopShapes = CollectShapes(_loop);
        RunShow(_loop);
        CurrentItem = info.Loop.Name;
        return Task.CompletedTask;
    }

    public void OnState(StateDto st)
    {
        var values = st.Placeholders;
        foreach (var (shape, original) in _loopShapes) SetText(shape, original, values);

        if (st.Current is { } c)
        {
            if (c.Id == _shownCallId && c.ShowAt == _shownAt) return;
            _shownCallId = c.Id;
            _shownAt = c.ShowAt;
            ShowCall(values);
            if (st.Gong) Gong.Play();
        }
        else if (_call is not null)
        {
            CloseCall();
        }
    }

    private void ShowCall(IReadOnlyDictionary<string, string> values)
    {
        if (_templatePath is null || !File.Exists(_templatePath))
        {
            Error = "Šablóna vyvolania (Presentace2) nie je nastavená.";
            return;
        }
        if (_call is null)
        {
            // pracujeme s kópiou, originál ostane nedotknutý
            _callCopy = Path.Combine(Path.GetTempPath(), $"pf-call-{Guid.NewGuid():N}{Path.GetExtension(_templatePath)}");
            File.Copy(_templatePath, _callCopy, true);
            _call = Open(_callCopy);
            _callShapes = CollectShapes(_call);
            foreach (var (shape, original) in _callShapes) SetText(shape, original, values);
            RunShow(_call);
        }
        else
        {
            foreach (var (shape, original) in _callShapes) SetText(shape, original, values);
        }
        CurrentItem = "vyvolanie " + values.GetValueOrDefault("%CISPAC%");
    }

    private void CloseCall()
    {
        try { _call?.Close(); } catch { }
        Release(_call);
        _call = null;
        _callShapes = [];
        if (_callCopy is not null) { try { File.Delete(_callCopy); } catch { } }
        _callCopy = null;
        _shownCallId = -1;
        CurrentItem = "slučka";
    }

    private dynamic Open(string path) =>
        _app!.Presentations.Open(path, MsoTrue /*ReadOnly*/, MsoFalse /*Untitled*/, MsoFalse /*WithWindow*/);

    private void RunShow(dynamic pres)
    {
        var settings = pres.SlideShowSettings;
        settings.ShowType = PpShowTypeKiosk;
        settings.LoopUntilStopped = MsoTrue;
        var win = settings.Run();
        // PowerPoint počíta v bodoch (1 bod = 4/3 px pri 96 DPI)
        var b = _form!.MonitorBounds;
        var k = 72.0 / _form.DeviceDpi;
        win.Left = b.Left * k;
        win.Top = b.Top * k;
        win.Width = b.Width * k;
        win.Height = b.Height * k;
    }

    private static List<(dynamic, string)> CollectShapes(dynamic pres)
    {
        var list = new List<(dynamic, string)>();
        foreach (var slide in pres.Slides)
        {
            foreach (var shape in slide.Shapes)
            {
                try
                {
                    if ((int)shape.HasTextFrame != MsoTrue || (int)shape.TextFrame.HasText != MsoTrue) continue;
                    string text = shape.TextFrame.TextRange.Text;
                    if (text.Contains('%')) list.Add((shape, text));
                }
                catch (COMException) { /* tvar bez textu */ }
            }
        }
        return list;
    }

    private static void SetText(dynamic shape, string original, IReadOnlyDictionary<string, string> values)
    {
        try
        {
            var text = Placeholders.Apply(original, values);
            if ((string)shape.TextFrame.TextRange.Text != text) shape.TextFrame.TextRange.Text = text;
        }
        catch (COMException) { }
    }

    private static void Release(object? o)
    {
        if (o is not null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
    }

    public void Dispose()
    {
        CloseCall();
        try { _loop?.Close(); } catch { }
        Release(_loop);
        try { _app?.Quit(); } catch { }
        Release(_app);
        _app = null;
    }
}
