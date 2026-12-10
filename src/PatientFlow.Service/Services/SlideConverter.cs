using System.Diagnostics;
using PatientFlow.Core;

namespace PatientFlow.Service.Services;

/// <summary>
/// Prevedie prezentáciu na PNG obrázky slajdov (náhľady a režim playlist).
/// Krok 1: LibreOffice headless -> PDF. Krok 2: PDF -> PNG
/// (Windows: PatientFlow.Player.exe --render-pdf cez Windows.Data.Pdf, inde pdftoppm).
/// Robí sa iba raz, pri nahratí, nie počas prehrávania.
/// </summary>
public sealed class SlideConverter(ILogger<SlideConverter> log)
{
    public static string? FindSoffice() => LibreOfficeLocator.Find();

    public bool Available => FindSoffice() is not null;

    /// <summary>Vráti počet slajdov alebo vyhodí výnimku so zrozumiteľnou chybou.</summary>
    public async Task<int> ConvertAsync(string presentation, string outDir, CancellationToken ct)
    {
        var soffice = FindSoffice() ?? throw new InvalidOperationException("LibreOffice nie je nainštalovaný, náhľady sa nevytvoria. Prezentácia sa dá použiť v režime PowerPoint alebo LibreOffice.");
        var tmp = Path.Combine(Path.GetTempPath(), "pf-conv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // vlastný profil, aby headless LibreOffice nekolidoval s bežiacim Impressom
            var profile = new Uri(Path.Combine(tmp, "profile")).AbsoluteUri;
            string[] Convert(string format, string file, string dir) =>
                ["--headless", "--norestore", "--nolockcheck", $"-env:UserInstallation={profile}", "--convert-to", format, "--outdir", dir, file];

            // zástupné texty (%STAPRO%, %INFO% ...) na obrázkoch nemajú čo robiť: vyplníme ich prázdnymi hodnotami
            var source = presentation;
            if (!OfficeTemplateFiller.IsSupported(source))
            {
                var odpDir = Path.Combine(tmp, "odp");
                await Run(soffice, Convert("odp", source, odpDir), TimeSpan.FromMinutes(3), ct);
                source = Directory.GetFiles(odpDir, "*.odp").FirstOrDefault() ?? presentation;
            }
            if (OfficeTemplateFiller.IsSupported(source))
            {
                var clean = Path.Combine(tmp, "clean" + Path.GetExtension(source));
                OfficeTemplateFiller.Fill(source, clean, Placeholders.Build(null, [], DateTimeOffset.Now)
                    .ToDictionary(k => k.Key, _ => ""));
                source = clean;
            }
            await Run(soffice, Convert("pdf", source, tmp), TimeSpan.FromMinutes(3), ct);
            var pdf = Directory.GetFiles(tmp, "*.pdf").FirstOrDefault()
                      ?? throw new InvalidOperationException("LibreOffice nevytvoril PDF.");

            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);

            if (OperatingSystem.IsWindows())
            {
                await Run(PlayerSupervisor.PlayerPath, ["--render-pdf", pdf, outDir], TimeSpan.FromMinutes(3), ct);
            }
            else
            {
                await Run("pdftoppm", ["-png", "-scale-to", "1920", pdf, Path.Combine(outDir, "slide")], TimeSpan.FromMinutes(3), ct);
            }

            // zjednotiť názvy na slide-001.png ...
            var files = Directory.GetFiles(outDir, "*.png").Order(StringComparer.Ordinal).ToList();
            for (var i = 0; i < files.Count; i++)
            {
                var target = Path.Combine(outDir, $"slide-{i + 1:000}.png");
                if (files[i] != target) File.Move(files[i], target, true);
            }
            return files.Count;
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { /* dočasné */ }
        }
    }

    private async Task Run(string exe, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{exe} sa nedá spustiť.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var stderr = p.StandardError.ReadToEndAsync(cts.Token);
        _ = p.StandardOutput.ReadToEndAsync(cts.Token);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException($"{Path.GetFileName(exe)} neskončil včas.");
        }
        if (p.ExitCode != 0)
        {
            var err = await stderr;
            log.LogWarning("{Exe} skončil s kódom {Code}: {Err}", exe, p.ExitCode, err);
            throw new InvalidOperationException($"{Path.GetFileName(exe)} skončil s chybou {p.ExitCode}.");
        }
    }
}
