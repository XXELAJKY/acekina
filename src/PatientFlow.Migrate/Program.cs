using System.Text.Json;
using PatientFlow.Core;

// PatientFlow.Migrate – prevod starej ACekarny. Volá ho inštalátor (Inno Setup), dá sa spustiť aj ručne.
//
//   PatientFlow.Migrate detect  [--source C:\acekarna] [--json]
//   PatientFlow.Migrate run     [--source C:\acekarna] [--data C:\ProgramData\PatientFlow]
//                               [--cutover parallel|replace|none] [--mode playlist|powerpoint|libreoffice]
//                               [--no-settings] [--no-presentations] [--no-archive] [--no-backup]
//                               [--port 8080] [--api-key KEY] [--central URL] [--site NAZOV] [--dry-run] [--json]
//   PatientFlow.Migrate rollback [--source C:\acekarna] [--data ...]
//
// Návratové kódy: 0 = OK, 1 = chyba, 2 = stará ACekarna sa nenašla.

Console.OutputEncoding = System.Text.Encoding.UTF8;
var cmd = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "detect";
string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
bool Flag(string name) => args.Contains(name);
var json = Flag("--json");
var source = Opt("--source") ?? Path.GetDirectoryName(Migrator.FindLegacyIni()) ?? @"C:\acekarna";
var paths = Opt("--data") is { } d ? new DataPaths(d) : DataPaths.Default();

try
{
    switch (cmd)
    {
        case "detect":
        {
            var r = Migrator.Detect(source);
            Print(r);
            return r.Found ? 0 : 2;
        }
        case "run":
        {
            paths.EnsureCreated();
            var store = new Store(paths.Database);
            var mode = Opt("--mode")?.ToLowerInvariant() switch
            {
                "powerpoint" => DisplayMode.PowerPoint,
                "libreoffice" => DisplayMode.LibreOffice,
                "playlist" => DisplayMode.Playlist,
                null => (DisplayMode?)null,
                var m => throw new ArgumentException($"Neznámy režim {m}."),
            };
            var cutover = Opt("--cutover")?.ToLowerInvariant() switch
            {
                "replace" => CutoverMode.Replace,
                "none" => CutoverMode.None,
                _ => CutoverMode.Parallel,
            };
            var opts = new MigrationOptions
            {
                SourceDir = source,
                ImportSettings = !Flag("--no-settings"),
                ImportPresentations = !Flag("--no-presentations"),
                ArchiveAllPresentations = !Flag("--no-archive"),
                Backup = !Flag("--no-backup"),
                Cutover = cutover,
                Mode = mode,
                DryRun = Flag("--dry-run"),
            };

            MigrationReport report;
            var detected = Migrator.Detect(source);
            if (detected.Found)
            {
                report = new Migrator(paths, store).Run(opts);
            }
            else
            {
                report = detected;
                report.Warnings.Add("Stará ACekarna sa nenašla, nastavujem čistú inštaláciu.");
            }

            // nastavenia zo stránky sprievodcu Konzola a API
            if (!opts.DryRun)
            {
                var s = store.GetSettings();
                if (int.TryParse(Opt("--port"), out var port)) s.ConsolePort = port;
                if (Opt("--api-key") is { Length: > 0 } key) s.ApiKey = key;
                if (string.IsNullOrEmpty(s.ApiKey)) s.ApiKey = AppSettings.NewApiKey();
                if (Opt("--central") is { Length: > 0 } central) s.CentralUrl = central;
                if (Opt("--site") is { Length: > 0 } site) s.SiteName = site;
                if (!detected.Found && mode is { } m) foreach (var disp in s.Displays) disp.Mode = m;
                store.SaveSettings(s);
            }
            Print(report);
            return 0;
        }
        case "rollback":
        {
            var done = Migrator.Rollback(source, paths.Backup);
            if (json) Console.WriteLine(JsonSerializer.Serialize(done, Store.Json));
            else done.ForEach(Console.WriteLine);
            return 0;
        }
        default:
            Console.Error.WriteLine($"Neznámy príkaz {cmd}. Použite detect, run alebo rollback.");
            return 1;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine("Chyba: " + ex.Message);
    return 1;
}

void Print(MigrationReport r)
{
    if (json)
    {
        Console.WriteLine(JsonSerializer.Serialize(r, Store.Json));
        return;
    }
    Console.WriteLine(r.Found ? $"Stará ACekarna: {r.IniPath}" : $"V {r.SourceDir} sa ACekarna nenašla.");
    if (r.LegacyRunning) Console.WriteLine("ACekarna.exe práve beží.");
    if (r.StartupShortcut is not null) Console.WriteLine($"Autoštart: {r.StartupShortcut}");
    foreach (var i in r.Items)
        Console.WriteLine($"  [{(i.Exists ? "x" : " ")}] {i.Label}: {i.Value ?? i.Path}");
    foreach (var a in r.Actions) Console.WriteLine("  -> " + a);
    foreach (var w in r.Warnings) Console.WriteLine("  ! " + w);
    if (r.BackupFile is not null) Console.WriteLine($"Záloha: {r.BackupFile}");
}
