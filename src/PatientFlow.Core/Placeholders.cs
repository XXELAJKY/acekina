using System.Globalization;

namespace PatientFlow.Core;

/// <summary>
/// Zástupné texty zo šablón ACekarny: %CISPAC% %DATUM% %CAS% %INFO% %INFO1% %INFO2% %STAPRO%.
/// Nové: %DVERE% (názov dverí), %INFO3%..., %TICKER% (alias %STAPRO%).
/// </summary>
public static class Placeholders
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("sk-SK");

    public static IReadOnlyDictionary<string, string> Build(Call? current, IReadOnlyList<Call> info, DateTimeOffset now, int infoRows = 3)
    {
        var local = now.ToLocalTime();
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["%CISPAC%"] = current?.PatientNo ?? "",
            ["%DVERE%"] = current?.DoorLabel ?? "",
            ["%DATUM%"] = local.ToString("d.M.yyyy", Culture),
            ["%CAS%"] = local.ToString("H:mm", Culture),
        };
        // %INFO% = najnovší riadok, %INFO1% druhý, %INFO2% tretí ... (ako v ACekarne)
        var rows = Math.Max(infoRows, 3);
        for (var i = 0; i < rows; i++)
        {
            var key = i == 0 ? "%INFO%" : $"%INFO{i}%";
            map[key] = i < info.Count ? FormatInfo(info[i]) : "";
        }
        var ticker = string.Join("   ", info.Select(FormatInfo));
        map["%STAPRO%"] = ticker;
        map["%TICKER%"] = ticker;
        return map;
    }

    public static string FormatInfo(Call c) => $"{c.PatientNo}  ⇒  {c.DoorLabel}";

    public static string Apply(string text, IReadOnlyDictionary<string, string> values)
    {
        if (text.IndexOf('%') < 0) return text;
        // dlhšie kľúče najprv, aby %INFO1% nenahradilo %INFO%
        foreach (var kv in values.OrderByDescending(k => k.Key.Length))
            text = text.Replace(kv.Key, kv.Value, StringComparison.Ordinal);
        return text;
    }
}
