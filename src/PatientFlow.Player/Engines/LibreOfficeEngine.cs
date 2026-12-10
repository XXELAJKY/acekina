using System.Diagnostics;
using PatientFlow.Core;

namespace PatientFlow.Player.Engines;

/// <summary>
/// Režim LibreOffice Impress (bez licencie MS Office). Slučka oznamov beží ako prezentácia v samostatnom procese,
/// vyvolanie sa zobrazí ako vyplnená kópia šablóny v druhom procese (s vlastným profilom) a po Doba sekundách sa zavrie.
/// Šablóna .ppt sa pri štarte raz prevedie na .odp, aby sa dali dosadiť zástupné texty.
/// Obmedzenie prototypu: informačné okienko v slučke (%INFO%, %STAPRO%) sa neprepisuje priebežne (vyžaduje UNO API).
/// </summary>
public sealed class LibreOfficeEngine : IDisplayEngine
{
    private string _soffice = "";
    private string _work = "";
    private Process? _loopProc;
    private Process? _callProc;
    private string? _template;
    private int _monitor;
    private long _shownCallId = -1;
    private DateTimeOffset _shownAt;

    public string? CurrentItem { get; private set; }
    public string? Error { get; private set; }

    public async Task StartAsync(DisplayForm form, ServiceClient client, PlaylistInfo info)
    {
        _soffice = LibreOfficeLocator.Find() ?? throw new InvalidOperationException("LibreOffice nie je nainštalovaný. Zvoľte režim playlist.");
        if (info.Loop is null) throw new InvalidOperationException("Režim LibreOffice: nie je nastavená slučka oznamov.");
        _monitor = form.Display.MonitorIndex;
        _work = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatientFlow", "lo", form.Display.Id);
        Directory.CreateDirectory(_work);

        if (info.CallTemplate is not null)
            _template = await EnsureFillableAsync(info.CallTemplate.File);

        // slučka: ak sa dá, vyplniť zástupné texty prázdnymi hodnotami, aby na TV nesvietilo %STAPRO%
        var loop = info.Loop.File;
        if (OfficeTemplateFiller.IsSupported(loop))
        {
            var filled = Path.Combine(_work, "loop" + Path.GetExtension(loop));
            OfficeTemplateFiller.Fill(loop, filled, Placeholders.Build(null, [], DateTimeOffset.Now));
            loop = filled;
        }
        _loopProc = Show(loop, "profile-loop");
        CurrentItem = info.Loop.Name;
    }

    public void OnState(StateDto st)
    {
        if (st.Current is { } c)
        {
            if (c.Id == _shownCallId && c.ShowAt == _shownAt) return;
            _shownCallId = c.Id;
            _shownAt = c.ShowAt;
            if (_template is null) { Error = "Šablóna vyvolania nie je nastavená."; return; }
            var file = Path.Combine(_work, $"call-{c.Id}{Path.GetExtension(_template)}");
            OfficeTemplateFiller.Fill(_template, file, st.Placeholders);
            var previous = _callProc;
            _callProc = Show(file, "profile-call");
            Kill(previous);
            if (st.Gong) Gong.Play();
            CurrentItem = "vyvolanie " + c.PatientNo;
        }
        else if (_callProc is not null)
        {
            Kill(_callProc);
            _callProc = null;
            _shownCallId = -1;
            CurrentItem = "slučka";
            foreach (var f in Directory.GetFiles(_work, "call-*")) { try { File.Delete(f); } catch { } }
        }
    }

    private Process Show(string file, string profile)
    {
        var profileUrl = LibreOfficeLocator.PrepareProfile(Path.Combine(_work, profile), _monitor);
        var psi = new ProcessStartInfo(_soffice) { UseShellExecute = false };
        foreach (var a in new[] { "--nologo", "--norestore", "--nodefault", "--nolockcheck", $"-env:UserInstallation={profileUrl}", "--show", file })
            psi.ArgumentList.Add(a);
        return Process.Start(psi) ?? throw new InvalidOperationException("LibreOffice sa nedá spustiť.");
    }

    private async Task<string> EnsureFillableAsync(string template)
    {
        if (OfficeTemplateFiller.IsSupported(template)) return template;
        var target = Path.Combine(_work, Path.GetFileNameWithoutExtension(template) + ".odp");
        if (File.Exists(target) && File.GetLastWriteTimeUtc(target) >= File.GetLastWriteTimeUtc(template)) return target;
        var profileUrl = LibreOfficeLocator.PrepareProfile(Path.Combine(_work, "profile-convert"), 0);
        var psi = new ProcessStartInfo(_soffice) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "--headless", "--norestore", $"-env:UserInstallation={profileUrl}", "--convert-to", "odp", "--outdir", _work, template })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        if (!File.Exists(target)) throw new InvalidOperationException("Šablónu vyvolania sa nepodarilo previesť na .odp.");
        return target;
    }

    private static void Kill(Process? p)
    {
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
        p.Dispose();
    }

    public void Dispose()
    {
        Kill(_callProc);
        Kill(_loopProc);
        _callProc = _loopProc = null;
    }
}
