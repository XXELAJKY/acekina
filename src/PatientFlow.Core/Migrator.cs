using System.Diagnostics;
using System.IO.Compression;

namespace PatientFlow.Core;

public enum CutoverMode
{
    /// <summary>Len prevziať nastavenia a prezentácie, starú ACekarnu nechať tak.</summary>
    None,
    /// <summary>Súbežný test: nová služba číta adresár NIS ako prvá a kópie odkladá pre starú ACekarnu.</summary>
    Parallel,
    /// <summary>Úplné nahradenie: stará ACekarna sa zastaví a odstráni z autoštartu, súbory ostanú ako záloha.</summary>
    Replace,
}

public sealed class MigrationOptions
{
    public required string SourceDir { get; init; }
    public bool ImportSettings { get; init; } = true;
    public bool ImportPresentations { get; init; } = true;
    /// <summary>Celý priečinok prezentace pribaliť do zálohy (staré verzie).</summary>
    public bool ArchiveAllPresentations { get; init; } = true;
    public bool Backup { get; init; } = true;
    public CutoverMode Cutover { get; init; } = CutoverMode.Parallel;
    public DisplayMode? Mode { get; init; }
    public bool DryRun { get; init; }
}

public sealed class DetectedItem
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string? Path { get; init; }
    public bool Exists { get; init; }
    public string? Value { get; init; }
}

public sealed class MigrationReport
{
    public string SourceDir { get; set; } = "";
    public bool Found { get; set; }
    public string? IniPath { get; set; }
    public bool LegacyRunning { get; set; }
    public string? StartupShortcut { get; set; }
    public List<DetectedItem> Items { get; } = [];
    public List<string> Actions { get; } = [];
    public List<string> Warnings { get; } = [];
    public string? BackupFile { get; set; }
}

/// <summary>
/// Prevod starej ACekarny na PatientFlow Čakáreň. Používa ho PatientFlow.Migrate.exe (volá ho inštalátor)
/// aj služba, ak starú inštaláciu nájde až neskôr. Nikdy nemaže pôvodné súbory.
/// </summary>
public sealed class Migrator(DataPaths paths, Store store)
{
    public const string LegacyExe = "ACekarna";
    public static readonly string[] DefaultLegacyDirs = [@"C:\acekarna", @"C:\ACEKARNA", @"C:\Program Files (x86)\acekarna"];

    public static string? FindLegacyIni(string? preferredDir = null)
    {
        var dirs = preferredDir is null ? DefaultLegacyDirs : [preferredDir, .. DefaultLegacyDirs];
        foreach (var d in dirs.Where(Directory.Exists))
        {
            var ini = Directory.GetFiles(d).FirstOrDefault(f => Path.GetFileName(f).Equals("CEKARNA.INI", StringComparison.OrdinalIgnoreCase));
            if (ini is not null) return ini;
        }
        return null;
    }

    public static MigrationReport Detect(string sourceDir)
    {
        var r = new MigrationReport { SourceDir = sourceDir };
        var ini = FindLegacyIni(sourceDir);
        if (ini is null || !Path.GetDirectoryName(ini)!.Equals(Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            ini = Directory.Exists(sourceDir)
                ? Directory.GetFiles(sourceDir).FirstOrDefault(f => Path.GetFileName(f).Equals("CEKARNA.INI", StringComparison.OrdinalIgnoreCase))
                : null;
        }
        r.Found = ini is not null;
        r.IniPath = ini;
        r.LegacyRunning = Process.GetProcessesByName(LegacyExe).Length > 0;
        r.StartupShortcut = FindStartupShortcut();
        if (ini is null) return r;

        var cfg = CekarnaIni.Load(ini);
        var dir = Path.GetDirectoryName(ini)!;
        void Setting(string key, string label, object? v) =>
            r.Items.Add(new DetectedItem { Key = "ini." + key, Label = label, Exists = v is not null, Value = v?.ToString() });
        Setting("Adresar", "Adresár NIS", cfg.Adresar);
        Setting("Pripona", "Prípona", cfg.Pripona);
        Setting("Interval", "Interval kontroly (s)", cfg.Interval);
        Setting("Doba", "Doba vyvolania (s)", cfg.Doba);
        Setting("Radky", "Riadky v okienku", cfg.Radky);
        Setting("Expirace", "Expirácia (s)", cfg.Expirace);

        var p1 = CekarnaIni.ResolvePath(dir, cfg.Presentace1);
        var p2 = CekarnaIni.ResolvePath(dir, cfg.Presentace2);
        r.Items.Add(new DetectedItem { Key = "presentace1", Label = "Slučka oznamov (Presentace1)", Path = p1, Exists = p1 is not null && File.Exists(p1) });
        r.Items.Add(new DetectedItem { Key = "presentace2", Label = "Šablóna vyvolania (Presentace2)", Path = p2, Exists = p2 is not null && File.Exists(p2) });
        var presDir = Path.Combine(dir, "prezentace");
        r.Items.Add(new DetectedItem
        {
            Key = "archive", Label = "Priečinok prezentace (archív)", Path = presDir, Exists = Directory.Exists(presDir),
            Value = Directory.Exists(presDir) ? $"{Directory.GetFiles(presDir, "*", SearchOption.AllDirectories).Length} súborov" : null,
        });
        foreach (var i in r.Items.Where(i => i.Key.StartsWith("presentace") && !i.Exists))
            r.Warnings.Add($"{i.Label}: súbor {i.Path} chýba.");
        return r;
    }

    public MigrationReport Run(MigrationOptions o)
    {
        var r = Detect(o.SourceDir);
        if (!r.Found)
        {
            r.Warnings.Add($"V {o.SourceDir} sa nenašiel CEKARNA.INI, nie je čo migrovať.");
            return r;
        }
        var iniDir = Path.GetDirectoryName(r.IniPath)!;
        var cfg = CekarnaIni.Load(r.IniPath!);

        // 1. záloha
        if (o.Backup)
        {
            var zip = Path.Combine(paths.Backup, $"acekarna-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            if (File.Exists(zip)) zip = Path.Combine(paths.Backup, $"acekarna-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.zip");
            r.Actions.Add($"Záloha {iniDir} do {zip}" + (o.ArchiveAllPresentations ? "" : " (bez priečinka prezentace)"));
            if (!o.DryRun)
            {
                Directory.CreateDirectory(paths.Backup);
                BackupDir(iniDir, zip, o.ArchiveAllPresentations, cfg.Adresar);
                r.BackupFile = zip;
            }
        }

        var s = store.GetSettings();
        if (string.IsNullOrEmpty(s.ApiKey)) s.ApiKey = AppSettings.NewApiKey();

        // 2. nastavenia
        if (o.ImportSettings)
        {
            cfg.ApplyTo(s);
            r.Actions.Add($"Nastavenia z INI: adresár {s.WatchDir}, *.{s.Extension}, interval {s.PollIntervalS} s, doba {s.CallDisplayS} s, riadky {s.InfoRows}, expirácia {s.ExpiryS} s.");
        }
        if (o.Mode is { } mode)
        {
            foreach (var d in s.Displays) d.Mode = mode;
            r.Actions.Add($"Režim zobrazenia: {mode}.");
        }

        // 3. prezentácie
        if (o.ImportPresentations)
        {
            var display = s.Displays.First();
            var loop = ImportPresentation(CekarnaIni.ResolvePath(iniDir, cfg.Presentace1), "Oznamy (z ACekarny)", o.DryRun, r);
            var tpl = ImportPresentation(CekarnaIni.ResolvePath(iniDir, cfg.Presentace2), "Vyvolanie (z ACekarny)", o.DryRun, r);
            if (loop is not null)
            {
                display.LoopMediaId = loop;
                if (display.Playlist.All(p => p.MediaId != loop)) display.Playlist.Add(new PlaylistEntry { MediaId = loop, DurationS = 10 });
            }
            if (tpl is not null) display.CallTemplateMediaId = tpl;
        }

        // 4. prechod
        switch (o.Cutover)
        {
            case CutoverMode.Parallel:
                var original = cfg.Adresar ?? s.WatchDir;
                var copyDir = original.TrimEnd('\\', '/') + "_kopia";
                s.WatchDir = original;
                s.ForwardDir = copyDir;
                r.Actions.Add($"Súbežný test: PatientFlow číta {original}, kópie ukladá do {copyDir}; CEKARNA.INI sa presmeruje na {copyDir}.");
                if (!o.DryRun)
                {
                    Directory.CreateDirectory(copyDir);
                    var text = File.ReadAllText(r.IniPath!, Encodings.Windows1250);
                    File.Copy(r.IniPath!, r.IniPath + ".pred-patientflow", overwrite: true);
                    File.WriteAllText(r.IniPath!, CekarnaIni.SetValue(text, "Adresar", copyDir), Encodings.Windows1250);
                }
                break;
            case CutoverMode.Replace:
                s.ForwardDir = null;
                r.Actions.Add("Úplné nahradenie: stará ACekarna sa zastaví a jej zástupca sa presunie z Po spustení do zálohy.");
                if (!o.DryRun)
                {
                    foreach (var p in Process.GetProcessesByName(LegacyExe))
                    {
                        try { p.CloseMainWindow(); if (!p.WaitForExit(5000)) p.Kill(); }
                        catch (Exception ex) { r.Warnings.Add($"ACekarnu sa nepodarilo zastaviť: {ex.Message}"); }
                    }
                    if (r.StartupShortcut is not null)
                    {
                        var target = Path.Combine(paths.Backup, Path.GetFileName(r.StartupShortcut));
                        File.Move(r.StartupShortcut, target, overwrite: true);
                        r.Actions.Add($"Zástupca presunutý do {target}.");
                    }
                }
                break;
        }

        var errors = s.Validate();
        if (errors.Count > 0) r.Warnings.AddRange(errors);
        if (!o.DryRun)
        {
            store.SaveSettings(s);
            store.SetValue("migration", System.Text.Json.JsonSerializer.Serialize(new { at = DateTimeOffset.Now, source = iniDir, cutover = o.Cutover.ToString(), backup = r.BackupFile }));
            store.AddEvent(new HealthEvent(DateTimeOffset.UtcNow, "migration", "info", $"Migrácia z {iniDir} ({o.Cutover})."));
        }
        return r;
    }

    /// <summary>Návrat späť (odinštalácia): obnoví CEKARNA.INI a zástupcu v Po spustení zo zálohy.</summary>
    public static List<string> Rollback(string sourceDir, string backupDir)
    {
        var done = new List<string>();
        var ini = Path.Combine(sourceDir, "CEKARNA.INI");
        if (File.Exists(ini + ".pred-patientflow"))
        {
            File.Copy(ini + ".pred-patientflow", ini, overwrite: true);
            done.Add($"Obnovený {ini}.");
        }
        var startup = StartupFolder();
        if (startup is not null && Directory.Exists(backupDir))
        {
            foreach (var lnk in Directory.GetFiles(backupDir, "*.lnk"))
            {
                File.Copy(lnk, Path.Combine(startup, Path.GetFileName(lnk)), overwrite: true);
                done.Add($"Obnovený zástupca {Path.GetFileName(lnk)} v Po spustení.");
            }
        }
        return done;
    }

    private string? ImportPresentation(string? path, string name, bool dryRun, MigrationReport r)
    {
        if (path is null || !File.Exists(path)) return null;
        var existing = store.GetMedia().FirstOrDefault(m => m.Name == name);
        var id = existing?.Id ?? Guid.NewGuid().ToString("N")[..12];
        var version = (existing?.Version ?? 0) + 1;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var stored = $"{id}-v{version}{ext}";
        r.Actions.Add($"Prezentácia {Path.GetFileName(path)} -> knižnica médií ako „{name}“.");
        if (dryRun) return id;
        Directory.CreateDirectory(paths.Media);
        File.Copy(path, Path.Combine(paths.Media, stored), overwrite: true);
        store.UpsertMedia(new MediaItem
        {
            Id = id,
            Name = name,
            Kind = MediaKinds.Presentation,
            FileName = stored,
            SizeBytes = new FileInfo(path).Length,
            Version = version,
            CreatedAt = DateTimeOffset.UtcNow,
            Status = "converting", // služba vytvorí náhľady pri štarte
            Placeholders = OfficeTemplateFiller.IsSupported(path) ? string.Join(" ", OfficeTemplateFiller.FindPlaceholders(path)) : null,
        });
        return id;
    }

    private static void BackupDir(string dir, string zipPath, bool includePresentations, string? nisDir)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var nisFull = nisDir is null ? null : Path.GetFullPath(nisDir).TrimEnd(Path.DirectorySeparatorChar);
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(dir, f);
            if (!includePresentations && rel.StartsWith("prezentace", StringComparison.OrdinalIgnoreCase)) continue;
            // XML s volaniami pacientov nezálohujeme (osobné údaje, nepotrebné)
            if (nisFull is not null && Path.GetDirectoryName(Path.GetFullPath(f))!.StartsWith(nisFull, StringComparison.OrdinalIgnoreCase)) continue;
            try { zip.CreateEntryFromFile(f, rel.Replace('\\', '/'), CompressionLevel.Optimal); }
            catch (IOException) { /* zamknutý súbor */ }
        }
    }

    private static string? StartupFolder()
    {
        if (!OperatingSystem.IsWindows()) return null;
        return Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
    }

    private static string? FindStartupShortcut()
    {
        var folders = new[] { StartupFolder(), OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.Startup) : null };
        foreach (var f in folders.Where(f => f is not null && Directory.Exists(f)))
        {
            var lnk = Directory.GetFiles(f!, "*.lnk").FirstOrDefault(l => Path.GetFileName(l).Contains("cekarna", StringComparison.OrdinalIgnoreCase));
            if (lnk is not null) return lnk;
        }
        return null;
    }
}
