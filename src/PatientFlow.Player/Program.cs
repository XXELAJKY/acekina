using PatientFlow.Core;

namespace PatientFlow.Player;

/// <summary>
/// Prehrávač PatientFlow Čakáreň. Beží v relácii prihláseného používateľa (autoštart), lebo Windows služba
/// nemôže kresliť na obrazovku. Pre každú obrazovku otvorí okno na celý monitor v režime podľa nastavení.
///
/// Parametre:
///   --service http://localhost:8080   adresa služby
///   --render-pdf in.pdf outDir        prevod PDF na PNG (volá služba pri náhľadoch)
///   --from-service                    spustené strážcom služby
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--render-pdf")
            return PdfRenderer.Render(args[1], args[2]).GetAwaiter().GetResult();

        // pri reštarte počkáme, kým skončí predchádzajúca inštancia
        if (Arg(args, "--wait-parent") is { } parent && int.TryParse(parent, out var pid))
        {
            try { System.Diagnostics.Process.GetProcessById(pid).WaitForExit(15000); } catch (ArgumentException) { }
        }

        using var mutex = new Mutex(true, @"Local\PatientFlowPlayer", out var first);
        if (!first) return 0; // už beží (autoštart + strážca)

        var serviceUrl = Arg(args, "--service") ?? Environment.GetEnvironmentVariable("PATIENTFLOW_URL") ?? EndpointFromService() ?? "http://localhost:8080";
        ApplicationConfiguration.Initialize();
        var client = new ServiceClient(new Uri(serviceUrl));
        var host = new PlayerHost(client);
        Application.Run(host);
        if (host.RestartRequested)
        {
            mutex.ReleaseMutex();
            var self = Environment.ProcessPath!;
            System.Diagnostics.Process.Start(self, ["--service", serviceUrl, "--wait-parent", Environment.ProcessId.ToString()]);
        }
        return 0;
    }

    /// <summary>Adresa, ktorú služba zapísala pri štarte do C:\ProgramData\PatientFlow\endpoint.json.</summary>
    private static string? EndpointFromService()
    {
        try
        {
            var file = Path.Combine(DataPaths.Default().Root, "endpoint.json");
            if (!File.Exists(file)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.GetProperty("url").GetString();
        }
        catch { return null; }
    }

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
