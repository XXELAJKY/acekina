using System.IO.Compression;
using System.Xml.Linq;

namespace PatientFlow.Core;

/// <summary>
/// Dosadí zástupné texty (%CISPAC% ...) priamo do súboru .pptx/.ppsx/.potx alebo .odp/.otp bez Office.
/// Používa ho režim LibreOffice a náhľady. Zástupný text môže byť rozdelený do viacerých častí (runs) odseku,
/// čo PowerPoint robí po úpravách textu; nahradenie to zvláda.
/// Binárne .ppt treba najprv previesť (LibreOffice headless) alebo použiť režim PowerPoint.
/// </summary>
public static class OfficeTemplateFiller
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace OdfText = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    public static bool IsSupported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".pptx" or ".ppsx" or ".potx" or ".odp" or ".otp";

    public static void Fill(string templatePath, string outputPath, IReadOnlyDictionary<string, string> values)
    {
        if (!IsSupported(templatePath))
            throw new NotSupportedException($"Formát {Path.GetExtension(templatePath)} sa nedá vyplniť bez Office. Použite .pptx alebo .odp.");
        File.Copy(templatePath, outputPath, overwrite: true);
        using var zip = ZipFile.Open(outputPath, ZipArchiveMode.Update);
        var isOdf = Path.GetExtension(templatePath).ToLowerInvariant() is ".odp" or ".otp";
        var parts = zip.Entries
            .Where(e => isOdf
                ? e.FullName is "content.xml" or "styles.xml"
                : e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)
                  || e.FullName.StartsWith("ppt/slideLayouts/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)
                  || e.FullName.StartsWith("ppt/slideMasters/", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .ToList();

        foreach (var entry in parts)
        {
            XDocument doc;
            using (var s = entry.Open()) doc = XDocument.Load(s, LoadOptions.PreserveWhitespace);
            var paragraphs = isOdf
                ? doc.Descendants().Where(e => e.Name == OdfText + "p" || e.Name == OdfText + "h")
                : doc.Descendants(A + "p");
            var changed = false;
            foreach (var p in paragraphs.ToList())
                changed |= ReplaceInParagraph(p, values, isOdf);
            if (!changed) continue;

            var name = entry.FullName;
            entry.Delete();
            var ne = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var os = ne.Open();
            doc.Save(os, SaveOptions.DisableFormatting);
        }
    }

    /// <summary>Vráti všetky zástupné texty, ktoré šablóna obsahuje (na kontrolu pri nahratí).</summary>
    public static IReadOnlyCollection<string> FindPlaceholders(string templatePath)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        if (!IsSupported(templatePath)) return found;
        using var zip = ZipFile.OpenRead(templatePath);
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
        {
            using var s = e.Open();
            XDocument doc;
            try { doc = XDocument.Load(s); } catch { continue; }
            foreach (var p in doc.Descendants().Where(x => x.Name == A + "p" || x.Name == OdfText + "p"))
            {
                var text = string.Concat(TextNodes(p, p.Name.Namespace == OdfText).Select(t => t.Value));
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "%[A-Z0-9]+%"))
                    found.Add(m.Value);
            }
        }
        return found;
    }

    private static List<XText> TextNodes(XElement p, bool isOdf) =>
        isOdf
            ? p.DescendantNodes().OfType<XText>().ToList()
            : p.Descendants(A + "t").SelectMany(t => t.Nodes().OfType<XText>()).ToList();

    private static bool ReplaceInParagraph(XElement p, IReadOnlyDictionary<string, string> values, bool isOdf)
    {
        var nodes = TextNodes(p, isOdf);
        if (nodes.Count == 0) return false;
        var full = string.Concat(nodes.Select(n => n.Value));
        if (full.IndexOf('%') < 0) return false;

        var changed = false;
        foreach (var key in values.Keys.OrderByDescending(k => k.Length))
        {
            int idx;
            while ((idx = string.Concat(nodes.Select(n => n.Value)).IndexOf(key, StringComparison.Ordinal)) >= 0)
            {
                ReplaceSpan(nodes, idx, key.Length, values[key]);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Nahradí úsek [start, start+len) v spojenom texte uzlov; nový text ide do prvého dotknutého uzla.</summary>
    private static void ReplaceSpan(List<XText> nodes, int start, int len, string replacement)
    {
        var pos = 0;
        var remaining = len;
        var inserted = false;
        foreach (var n in nodes)
        {
            var v = n.Value;
            var nodeStart = pos;
            pos += v.Length;
            if (remaining == 0 || pos <= start) continue;
            var localStart = Math.Max(0, start - nodeStart);
            var take = Math.Min(v.Length - localStart, remaining);
            n.Value = v[..localStart] + (inserted ? "" : replacement) + v[(localStart + take)..];
            inserted = true;
            remaining -= take;
            pos = nodeStart + n.Value.Length; // dĺžka sa zmenila
            start = pos; // ďalší uzol pokračuje od začiatku
        }
    }
}
