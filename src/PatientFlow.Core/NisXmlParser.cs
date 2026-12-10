using System.Text;
using System.Xml.Linq;

namespace PatientFlow.Core;

/// <summary>Jedna správa z NIS: poradové číslo pacienta a dvere. Žiadne meno ani rodné číslo.</summary>
public sealed record NisMessage(string PatientNo, string DoorId, string? DoorLabel);

/// <summary>
/// Číta XML, ktoré NIS zapisuje pre ACekarnu:
/// &lt;CEKARNA&gt;&lt;CISLOPACIENTA&gt;112&lt;/CISLOPACIENTA&gt;&lt;DVEREID&gt;1&lt;/DVEREID&gt;&lt;DVERE&gt;1&lt;/DVERE&gt;&lt;/CEKARNA&gt;
/// Kódovanie windows-1250 (s deklaráciou alebo bez nej). Pozná aj starší prvok CISLODVERI.
/// </summary>
public static class NisXmlParser
{
    public static NisMessage Parse(byte[] data)
    {
        Encodings.EnsureRegistered();
        var text = Decode(data);
        XDocument doc;
        try
        {
            doc = XDocument.Parse(text);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new FormatException($"Neplatné XML z NIS: {ex.Message}", ex);
        }

        var root = doc.Root ?? throw new FormatException("XML nemá koreňový prvok.");
        if (!root.Name.LocalName.Equals("CEKARNA", StringComparison.OrdinalIgnoreCase))
            throw new FormatException($"Očakávaný prvok CEKARNA, nájdený {root.Name.LocalName}.");

        string? Get(string name) => root.Elements()
            .FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();

        var patient = Get("CISLOPACIENTA");
        if (string.IsNullOrEmpty(patient))
            throw new FormatException("Chýba CISLOPACIENTA.");

        var doorId = Get("DVEREID");
        if (string.IsNullOrEmpty(doorId)) doorId = Get("CISLODVERI");
        if (string.IsNullOrEmpty(doorId)) doorId = "1";

        var label = Get("DVERE");
        return new NisMessage(patient, doorId, string.IsNullOrEmpty(label) ? null : label);
    }

    public static NisMessage ParseFile(string path) => Parse(File.ReadAllBytes(path));

    private static string Decode(byte[] data)
    {
        // BOM -> nech rozhodne XmlReader
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return Encoding.UTF8.GetString(data, 3, data.Length - 3);

        var head = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 200));
        var declared = DeclaredEncoding(head);
        Encoding enc;
        if (declared is not null)
        {
            try { enc = Encoding.GetEncoding(declared); }
            catch (ArgumentException) { enc = Encodings.Windows1250; }
        }
        else
        {
            // Bez deklarácie: platné UTF-8 berieme ako UTF-8, inak windows-1250 (NIS).
            enc = IsValidUtf8(data) ? new UTF8Encoding(false) : Encodings.Windows1250;
        }

        var text = enc.GetString(data);
        // deklaráciu odstránime, lebo reťazec je už dekódovaný
        if (text.StartsWith("<?xml", StringComparison.Ordinal))
        {
            var end = text.IndexOf("?>", StringComparison.Ordinal);
            if (end > 0) text = text[(end + 2)..];
        }
        return text.Trim('\0', ' ', '\r', '\n', '\t');
    }

    private static string? DeclaredEncoding(string head)
    {
        var i = head.IndexOf("encoding", StringComparison.OrdinalIgnoreCase);
        if (i < 0 || !head.StartsWith("<?xml", StringComparison.Ordinal)) return null;
        var q = head.IndexOfAny(['"', '\''], i);
        if (q < 0) return null;
        var q2 = head.IndexOf(head[q], q + 1);
        return q2 > q ? head[(q + 1)..q2] : null;
    }

    private static bool IsValidUtf8(byte[] data)
    {
        try
        {
            _ = new UTF8Encoding(false, true).GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Zapíše správu v rovnakom formáte ako NIS (na testy a súbežný beh).</summary>
    public static byte[] Write(NisMessage m)
    {
        var xml = "<?xml version=\"1.0\" encoding=\"windows-1250\"?>\r\n<CEKARNA>\r\n" +
                  $"  <CISLOPACIENTA>{System.Security.SecurityElement.Escape(m.PatientNo)}</CISLOPACIENTA>\r\n" +
                  $"  <DVEREID>{System.Security.SecurityElement.Escape(m.DoorId)}</DVEREID>\r\n" +
                  $"  <DVERE>{System.Security.SecurityElement.Escape(m.DoorLabel ?? m.DoorId)}</DVERE>\r\n</CEKARNA>\r\n";
        return Encodings.Windows1250.GetBytes(xml);
    }
}
