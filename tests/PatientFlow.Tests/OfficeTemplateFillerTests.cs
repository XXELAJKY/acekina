using System.IO.Compression;
using System.Xml.Linq;
using PatientFlow.Core;

namespace PatientFlow.Tests;

public class OfficeTemplateFillerTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static string AllText(string pptx)
    {
        using var zip = ZipFile.OpenRead(pptx);
        return string.Join("\n", zip.Entries.Where(e => e.FullName.StartsWith("ppt/slides/slide") || e.FullName == "content.xml")
            .Select(e => { using var s = e.Open(); return XDocument.Load(s); })
            .SelectMany(d => d.Descendants().Where(x => x.Name == A + "p" || x.Name.LocalName == "p"))
            .Select(p => string.Concat(p.DescendantNodes().OfType<XText>().Select(t => t.Value))));
    }

    private static readonly Dictionary<string, string> Values = new()
    {
        ["%CISPAC%"] = "112", ["%DVERE%"] = "Ambulancia č. 2", ["%DATUM%"] = "1.1.2026", ["%CAS%"] = "8:00",
        ["%INFO%"] = "112 ⇒ 2", ["%INFO1%"] = "111 ⇒ 1", ["%INFO2%"] = "",
    };

    [Fact]
    public void Fills_sample_pptx_template()
    {
        using var t = new TempDir();
        var src = Path.Combine(Samples.Dir, "prezentace", "vyvolanie.pptx");
        var outFile = Path.Combine(t.Path, "out.pptx");
        Assert.Contains("%CISPAC%", OfficeTemplateFiller.FindPlaceholders(src));
        OfficeTemplateFiller.Fill(src, outFile, Values);
        var text = AllText(outFile);
        Assert.Contains("112", text);
        Assert.Contains("dvere Ambulancia č. 2", text);
        Assert.DoesNotContain("%", text);
        Assert.Contains("%CISPAC%", AllText(src)); // originál nezmenený
    }

    [Fact]
    public void Handles_placeholder_split_across_runs()
    {
        using var t = new TempDir();
        var src = Path.Combine(t.Path, "split.pptx");
        File.Copy(Path.Combine(Samples.Dir, "prezentace", "vyvolanie.pptx"), src);
        // rozdelíme "%CISPAC%" na dva behy textu, ako to robí PowerPoint po úprave
        using (var zip = ZipFile.Open(src, ZipArchiveMode.Update))
        {
            var e = zip.GetEntry("ppt/slides/slide1.xml")!;
            XDocument doc;
            using (var s = e.Open()) doc = XDocument.Load(s);
            var tEl = doc.Descendants(A + "t").First(x => x.Value == "%CISPAC%");
            var run = tEl.Parent!;
            tEl.Value = "%CIS";
            run.AddAfterSelf(new XElement(A + "r", new XElement(A + "t", "PAC% ")));
            e.Delete();
            using var os = zip.CreateEntry("ppt/slides/slide1.xml").Open();
            doc.Save(os);
        }
        Assert.Contains("%CISPAC%", OfficeTemplateFiller.FindPlaceholders(src));
        var outFile = Path.Combine(t.Path, "out.pptx");
        OfficeTemplateFiller.Fill(src, outFile, Values);
        Assert.Contains("112 ", AllText(outFile));
        Assert.DoesNotContain("%CIS", AllText(outFile));
    }

    [Fact]
    public void Fills_odp()
    {
        using var t = new TempDir();
        var src = Path.Combine(t.Path, "tpl.odp");
        using (var zip = ZipFile.Open(src, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open()))
                w.Write("application/vnd.oasis.opendocument.presentation");
            using (var w = new StreamWriter(zip.CreateEntry("content.xml").Open()))
                w.Write("""
                    <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0">
                    <office:body><office:presentation><text:p>Číslo <text:span>%CIS</text:span>PAC% dvere %DVERE%</text:p></office:presentation></office:body></office:document-content>
                    """);
        }
        var outFile = Path.Combine(t.Path, "out.odp");
        OfficeTemplateFiller.Fill(src, outFile, Values);
        Assert.Contains("Číslo 112 dvere Ambulancia č. 2", AllText(outFile));
    }

    [Fact]
    public void Rejects_binary_ppt()
    {
        Assert.False(OfficeTemplateFiller.IsSupported("x.ppt"));
        Assert.Throws<NotSupportedException>(() => OfficeTemplateFiller.Fill("x.ppt", "y.ppt", Values));
    }
}
