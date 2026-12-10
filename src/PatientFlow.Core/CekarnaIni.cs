namespace PatientFlow.Core;

/// <summary>Obsah starého CEKARNA.INI (sekcia [CEKARNA]).</summary>
public sealed class CekarnaIni
{
    public string? Presentace1 { get; init; }
    public string? Presentace2 { get; init; }
    public string? Adresar { get; init; }
    public string? Pripona { get; init; }
    public int? Interval { get; init; }
    public int? Doba { get; init; }
    public int? Radky { get; init; }
    public int? Expirace { get; init; }
    public IReadOnlyDictionary<string, string> Raw { get; init; } = new Dictionary<string, string>();

    /// <summary>Načíta INI v kódovaní windows-1250.</summary>
    public static CekarnaIni Load(string path) =>
        Parse(File.ReadAllText(path, Encodings.Windows1250));

    public static CekarnaIni Parse(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? section = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            // akceptujeme sekciu CEKARNA aj kľúče bez sekcie
            if (section is not null && !section.Equals("CEKARNA", StringComparison.OrdinalIgnoreCase)) continue;
            values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }

        int? Int(string k) => values.TryGetValue(k, out var v) && int.TryParse(v, out var i) ? i : null;
        string? Str(string k) => values.TryGetValue(k, out var v) && v.Length > 0 ? v : null;

        return new CekarnaIni
        {
            Presentace1 = Str("Presentace1"),
            Presentace2 = Str("Presentace2"),
            Adresar = Str("Adresar"),
            Pripona = Str("Pripona")?.TrimStart('.'),
            Interval = Int("Interval"),
            Doba = Int("Doba"),
            Radky = Int("Radky"),
            Expirace = Int("Expirace"),
            Raw = values,
        };
    }

    /// <summary>Prenesie hodnoty z INI do nastavení (chýbajúce ostanú predvolené).</summary>
    public void ApplyTo(AppSettings s)
    {
        if (Adresar is not null) s.WatchDir = Adresar;
        if (Pripona is not null) s.Extension = Pripona;
        if (Interval is > 0) s.PollIntervalS = Interval.Value;
        if (Doba is > 0) s.CallDisplayS = Doba.Value;
        if (Radky is >= 0) s.InfoRows = Radky.Value;
        if (Expirace is >= 0) s.ExpiryS = Expirace.Value;
    }

    /// <summary>Cesta k prezentácii; relatívne cesty sú voči adresáru INI.</summary>
    public static string? ResolvePath(string iniDir, string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        var isDrivePath = p.Length > 2 && p[1] == ':' && (p[2] == '\\' || p[2] == '/');
        if (isDrivePath && !OperatingSystem.IsWindows()) return p; // windowsová cesta mimo Windows
        p = p.Replace('\\', Path.DirectorySeparatorChar);
        return Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(iniDir, p));
    }

    /// <summary>Zmení jeden kľúč v INI (pri súbežnom teste presmeruje starú ACekarnu na kópie).</summary>
    public static string SetValue(string text, string key, string value)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var inSection = false;
        var sectionEnd = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            var t = lines[i].Trim();
            if (t.StartsWith('['))
            {
                if (inSection) { sectionEnd = i; break; }
                inSection = t.Equals("[CEKARNA]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            var eq = t.IndexOf('=');
            if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key}={value}";
                return string.Join("\r\n", lines);
            }
        }
        if (inSection && sectionEnd < 0) sectionEnd = lines.Count;
        if (sectionEnd < 0) { lines.Add("[CEKARNA]"); sectionEnd = lines.Count; }
        // vložiť pred prázdne riadky na konci sekcie
        while (sectionEnd > 0 && lines[sectionEnd - 1].Trim().Length == 0) sectionEnd--;
        lines.Insert(sectionEnd, $"{key}={value}");
        return string.Join("\r\n", lines);
    }
}
