using System.Text.Json.Serialization;

namespace PatientFlow.Core;

[JsonConverter(typeof(JsonStringEnumConverter<DisplayMode>))]
public enum DisplayMode
{
    /// <summary>Vlastný prehrávač vo WebView2 (predvolený, najľahší).</summary>
    Playlist,
    /// <summary>MS PowerPoint cez COM, ako stará ACekarna.</summary>
    PowerPoint,
    /// <summary>LibreOffice Impress.</summary>
    LibreOffice,
}

/// <summary>Obrazovka (TV) pripojená k tomuto PC.</summary>
public sealed class DisplayConfig
{
    public string Id { get; set; } = "tv1";
    public string Name { get; set; } = "TV čakáreň";
    /// <summary>Index monitora vo Windows (0 = prvý).</summary>
    public int MonitorIndex { get; set; }
    public DisplayMode Mode { get; set; } = DisplayMode.Playlist;
    /// <summary>Id média pre slučku oznamov (dnešné Presentace1). Pri playliste sa ignoruje, použije sa Playlist.</summary>
    public string? LoopMediaId { get; set; }
    /// <summary>Id média so šablónou vyvolania (dnešné Presentace2).</summary>
    public string? CallTemplateMediaId { get; set; }
    /// <summary>Poradie médií v režime playlist.</summary>
    public List<PlaylistEntry> Playlist { get; set; } = [];
    /// <summary>Zahrať gong pri vyvolaní.</summary>
    public bool Gong { get; set; } = true;
}

public sealed class PlaylistEntry
{
    public string MediaId { get; set; } = "";
    /// <summary>Dĺžka zobrazenia v sekundách (pre video 0 = celé video).</summary>
    public int DurationS { get; set; } = 10;
}

/// <summary>Dvere (DVEREID z NIS) a obrazovka, na ktorej sa ukazujú.</summary>
public sealed class DoorConfig
{
    public string Id { get; set; } = "1";
    public string Label { get; set; } = "1";
    public string DisplayId { get; set; } = "tv1";
}

/// <summary>
/// Nastavenia služby. Predvolené hodnoty zodpovedajú CEKARNA.INI (Interval=3, Doba=5, Radky=3, Expirace=60).
/// </summary>
public sealed class AppSettings
{
    /// <summary>Adresár, kam NIS zapisuje XML (INI: Adresar).</summary>
    public string WatchDir { get; set; } = OperatingSystem.IsWindows() ? @"C:\acekarna\pacienti" : "./pacienti";
    /// <summary>Prípona sledovaných súborov (INI: Pripona).</summary>
    public string Extension { get; set; } = "xml";
    /// <summary>Kontrola adresára v sekundách (INI: Interval).</summary>
    public int PollIntervalS { get; set; } = 3;
    /// <summary>Ako dlho svieti vyvolanie v sekundách (INI: Doba).</summary>
    public int CallDisplayS { get; set; } = 5;
    /// <summary>Počet riadkov v informačnom okienku (INI: Radky).</summary>
    public int InfoRows { get; set; } = 3;
    /// <summary>Po koľkých sekundách sa riadok zmaže, 0 = nemazať (INI: Expirace).</summary>
    public int ExpiryS { get; set; } = 60;
    /// <summary>Súbežný test: kópiu každého súboru z NIS odložiť sem pre starú ACekarnu.</summary>
    public string? ForwardDir { get; set; }
    /// <summary>Po spracovaní presunúť XML do archívu (inak zmazať).</summary>
    public bool ArchiveProcessed { get; set; } = true;
    /// <summary>Koľko dní držať archív XML a históriu volaní.</summary>
    public int RetentionDays { get; set; } = 30;

    public int ConsolePort { get; set; } = 8080;
    /// <summary>Povoliť prístup ku konzole a API z iných PC (vyžaduje API kľúč).</summary>
    public bool AllowRemote { get; set; }
    public string ApiKey { get; set; } = "";
    /// <summary>Adresa centrálnej aplikácie pre heartbeat (voliteľné).</summary>
    public string? CentralUrl { get; set; }
    public int HeartbeatIntervalS { get; set; } = 60;
    /// <summary>Názov pracoviska, ako ho uvidí centrála.</summary>
    public string SiteName { get; set; } = "Pracovisko";

    public List<DisplayConfig> Displays { get; set; } = [new DisplayConfig()];
    public List<DoorConfig> Doors { get; set; } = [new DoorConfig()];

    public string DisplayIdForDoor(string doorId) =>
        Doors.FirstOrDefault(d => d.Id == doorId)?.DisplayId ?? Displays.FirstOrDefault()?.Id ?? "tv1";

    /// <summary>Názov dverí na TV: vlastný názov z konzoly, inak text DVERE z NIS, inak DVEREID.</summary>
    public string DoorLabel(string doorId, string? fromNis)
    {
        var configured = Doors.FirstOrDefault(d => d.Id == doorId)?.Label;
        if (!string.IsNullOrWhiteSpace(configured) && configured != doorId) return configured;
        return fromNis ?? configured ?? doorId;
    }

    /// <summary>Overí nastavenia a vráti zoznam chýb (prázdny = v poriadku).</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(WatchDir)) errors.Add("Adresár NIS nesmie byť prázdny.");
        if (string.IsNullOrWhiteSpace(Extension)) errors.Add("Prípona nesmie byť prázdna.");
        if (PollIntervalS is < 1 or > 3600) errors.Add("Interval musí byť 1 až 3600 s.");
        if (CallDisplayS is < 1 or > 600) errors.Add("Doba vyvolania musí byť 1 až 600 s.");
        if (InfoRows is < 0 or > 20) errors.Add("Počet riadkov musí byť 0 až 20.");
        if (ExpiryS < 0) errors.Add("Expirácia nesmie byť záporná.");
        if (ConsolePort is < 1 or > 65535) errors.Add("Neplatný port konzoly.");
        if (Displays.Count == 0) errors.Add("Treba aspoň jednu obrazovku.");
        if (Displays.Select(d => d.Id).Distinct().Count() != Displays.Count) errors.Add("Id obrazoviek musia byť jedinečné.");
        if (Doors.Select(d => d.Id).Distinct().Count() != Doors.Count) errors.Add("Id dverí musia byť jedinečné.");
        foreach (var door in Doors.Where(d => Displays.All(x => x.Id != d.DisplayId)))
            errors.Add($"Dvere {door.Id} odkazujú na neexistujúcu obrazovku {door.DisplayId}.");
        if (AllowRemote && string.IsNullOrWhiteSpace(ApiKey)) errors.Add("Pri vzdialenom prístupe treba API kľúč.");
        if (!string.IsNullOrWhiteSpace(CentralUrl) && !Uri.TryCreate(CentralUrl, UriKind.Absolute, out _))
            errors.Add("Neplatná adresa centrály.");
        return errors;
    }

    public static string NewApiKey() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}
