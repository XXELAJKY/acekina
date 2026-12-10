using System.IO.Compression;
using PatientFlow.Core;

namespace PatientFlow.Tests;

public class MigratorTests
{
    [Fact]
    public void Detect_finds_legacy_install()
    {
        using var t = new TempDir();
        var src = Samples.CopyLegacy(t);
        var r = Migrator.Detect(src);
        Assert.True(r.Found);
        Assert.All(r.Items.Where(i => i.Key.StartsWith("presentace")), i => Assert.True(i.Exists, i.Label));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Detect_reports_missing_install()
    {
        using var t = new TempDir();
        Assert.False(Migrator.Detect(t.Path).Found);
    }

    [Fact]
    public void Parallel_migration_imports_everything_and_redirects_old_app()
    {
        using var t = new TempDir();
        var src = Samples.CopyLegacy(t);
        var paths = new DataPaths(t.Sub("data"));
        paths.EnsureCreated();
        var store = new Store(paths.Database);

        var r = new Migrator(paths, store).Run(new MigrationOptions { SourceDir = src, Cutover = CutoverMode.Parallel, Mode = DisplayMode.Playlist });

        var s = store.GetSettings();
        var nisDir = Path.Combine(src, "pacienti");
        Assert.Equal(nisDir, s.WatchDir);
        Assert.Equal(nisDir + "_kopia", s.ForwardDir);
        Assert.Equal((3, 5, 3, 60), (s.PollIntervalS, s.CallDisplayS, s.InfoRows, s.ExpiryS));
        Assert.False(string.IsNullOrEmpty(s.ApiKey));

        var media = store.GetMedia();
        Assert.Equal(2, media.Count);
        var d = s.Displays[0];
        Assert.Equal("Oznamy (z ACekarny)", media.Single(m => m.Id == d.LoopMediaId).Name);
        Assert.Contains("%CISPAC%", media.Single(m => m.Id == d.CallTemplateMediaId).Placeholders);
        Assert.Contains(d.Playlist, p => p.MediaId == d.LoopMediaId);
        Assert.All(media, m => Assert.True(File.Exists(Path.Combine(paths.Media, m.FileName))));

        // stará ACekarna číta kópie
        var ini = CekarnaIni.Load(Path.Combine(src, "CEKARNA.INI"));
        Assert.Equal(nisDir + "_kopia", ini.Adresar);
        Assert.True(File.Exists(Path.Combine(src, "CEKARNA.INI.pred-patientflow")));

        // záloha bez XML s volaniami
        Assert.NotNull(r.BackupFile);
        using var zip = ZipFile.OpenRead(r.BackupFile!);
        Assert.Contains(zip.Entries, e => e.FullName == "CEKARNA.INI");
        Assert.Contains(zip.Entries, e => e.FullName == "prezentace/oznamy.pptx");
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith(".xml"));

        // návrat späť obnoví INI
        Migrator.Rollback(src, paths.Backup);
        Assert.Equal(nisDir, CekarnaIni.Load(Path.Combine(src, "CEKARNA.INI")).Adresar);
    }

    [Fact]
    public void Dry_run_changes_nothing()
    {
        using var t = new TempDir();
        var src = Samples.CopyLegacy(t);
        var paths = new DataPaths(t.Sub("data"));
        paths.EnsureCreated();
        var store = new Store(paths.Database);
        var iniBefore = File.ReadAllBytes(Path.Combine(src, "CEKARNA.INI"));

        var r = new Migrator(paths, store).Run(new MigrationOptions { SourceDir = src, DryRun = true });

        Assert.NotEmpty(r.Actions);
        Assert.False(store.HasSettings());
        Assert.Empty(store.GetMedia());
        Assert.Empty(Directory.GetFiles(paths.Backup));
        Assert.Equal(iniBefore, File.ReadAllBytes(Path.Combine(src, "CEKARNA.INI")));
    }

    [Fact]
    public void Repeated_migration_creates_new_media_version()
    {
        using var t = new TempDir();
        var src = Samples.CopyLegacy(t);
        var paths = new DataPaths(t.Sub("data"));
        paths.EnsureCreated();
        var store = new Store(paths.Database);
        var m = new Migrator(paths, store);
        m.Run(new MigrationOptions { SourceDir = src, Cutover = CutoverMode.None });
        m.Run(new MigrationOptions { SourceDir = src, Cutover = CutoverMode.None });
        Assert.Equal(2, store.GetMedia().Count);
        Assert.All(store.GetMedia(), x => Assert.Equal(2, x.Version));
    }
}
