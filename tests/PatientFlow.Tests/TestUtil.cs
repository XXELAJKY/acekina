using System.Text;
using PatientFlow.Core;

namespace PatientFlow.Tests;

public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pf-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }
    public string Sub(string name) { var p = System.IO.Path.Combine(Path, name); Directory.CreateDirectory(p); return p; }
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public static class Samples
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "samples", "acekarna");

    /// <summary>Skopíruje anonymizovanú ukážku starej ACekarny do dočasného adresára.</summary>
    public static string CopyLegacy(TempDir t)
    {
        var target = t.Sub("acekarna");
        foreach (var f in Directory.GetFiles(Dir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(Dir, f);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(target, rel))!);
            File.Copy(f, Path.Combine(target, rel));
        }
        // Adresar v INI ukáže do dočasného adresára (na Linuxe neexistuje C:\)
        var ini = Path.Combine(target, "CEKARNA.INI");
        var text = File.ReadAllText(ini, Encodings.Windows1250);
        File.WriteAllText(ini, CekarnaIni.SetValue(text, "Adresar", Path.Combine(target, "pacienti")), Encodings.Windows1250);
        return target;
    }

    public static byte[] Xml(string patient, string door, string? label = null, bool declaration = true, string encoding = "windows-1250")
    {
        var body = $"<CEKARNA><CISLOPACIENTA>{patient}</CISLOPACIENTA><DVEREID>{door}</DVEREID>{(label is null ? "" : $"<DVERE>{label}</DVERE>")}</CEKARNA>";
        var text = (declaration ? $"<?xml version=\"1.0\" encoding=\"{encoding}\"?>\r\n" : "") + body;
        Encodings.EnsureRegistered();
        return Encoding.GetEncoding(encoding).GetBytes(text);
    }
}
