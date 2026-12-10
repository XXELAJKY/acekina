using PatientFlow.Core;

namespace PatientFlow.Tests;

public class CekarnaIniTests
{
    [Fact]
    public void Loads_sample_ini()
    {
        var ini = CekarnaIni.Load(Path.Combine(Samples.Dir, "CEKARNA.INI"));
        Assert.Equal(@"prezentace\oznamy.pptx", ini.Presentace1);
        Assert.Equal(@"C:\acekarna\pacienti", ini.Adresar);
        Assert.Equal("xml", ini.Pripona);
        Assert.Equal((3, 5, 3, 60), (ini.Interval, ini.Doba, ini.Radky, ini.Expirace));
    }

    [Fact]
    public void Applies_values_to_settings()
    {
        var ini = CekarnaIni.Parse("[CEKARNA]\nAdresar=D:\\nis\\out\nPripona=.XML\nInterval=2\nDoba=8\nRadky=5\nExpirace=0\n[INE]\nInterval=99");
        var s = new AppSettings();
        ini.ApplyTo(s);
        Assert.Equal((@"D:\nis\out", "XML", 2, 8, 5, 0), (s.WatchDir, s.Extension, s.PollIntervalS, s.CallDisplayS, s.InfoRows, s.ExpiryS));
    }

    [Fact]
    public void Missing_values_keep_defaults()
    {
        var s = new AppSettings();
        CekarnaIni.Parse("[CEKARNA]\nInterval=abc\n").ApplyTo(s);
        Assert.Equal(3, s.PollIntervalS);
        Assert.Equal(60, s.ExpiryS);
    }

    [Fact]
    public void SetValue_replaces_or_adds_key()
    {
        var text = "[CEKARNA]\r\nAdresar=C:\\a\r\nDoba=5\r\n\r\n[INE]\r\nAdresar=x\r\n";
        var changed = CekarnaIni.SetValue(text, "Adresar", @"C:\a_kopia");
        Assert.Contains(@"Adresar=C:\a_kopia", changed);
        Assert.Contains("Adresar=x", changed);
        var added = CekarnaIni.SetValue(text, "Nove", "1");
        Assert.Equal("1", CekarnaIni.Parse(added).Raw["Nove"]);
        Assert.Contains("[INE]\r\nAdresar=x", changed);
    }

    [Fact]
    public void Resolves_relative_presentation_paths()
    {
        var dir = Path.Combine(Path.GetTempPath(), "acekarna");
        var p = CekarnaIni.ResolvePath(dir, @"prezentace\2025\oznamy.ppt")!;
        Assert.Equal(Path.Combine(dir, "prezentace", "2025", "oznamy.ppt"), p);
        Assert.Null(CekarnaIni.ResolvePath(dir, ""));
    }
}
