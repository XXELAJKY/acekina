namespace PatientFlow.Core;

public static class MediaKinds
{
    public const string Presentation = "presentation";
    public const string Image = "image";
    public const string Video = "video";

    public static readonly string[] PresentationExt = [".ppt", ".pptx", ".pps", ".ppsx", ".odp"];
    public static readonly string[] ImageExt = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];
    public static readonly string[] VideoExt = [".mp4", ".webm", ".m4v"];

    public const long MaxBytes = 500L * 1024 * 1024;

    public static string? KindOf(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (PresentationExt.Contains(ext)) return Presentation;
        if (ImageExt.Contains(ext)) return Image;
        if (VideoExt.Contains(ext)) return Video;
        return null;
    }

    public static string ContentType(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".ppsx" => "application/vnd.openxmlformats-officedocument.presentationml.slideshow",
        ".ppt" or ".pps" => "application/vnd.ms-powerpoint",
        ".odp" => "application/vnd.oasis.opendocument.presentation",
        _ => "application/octet-stream",
    };
}

/// <summary>Položka knižnice médií: prezentácia, obrázok alebo video.</summary>
public sealed record MediaItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Kind { get; init; }
    /// <summary>Názov súboru v adresári media.</summary>
    public required string FileName { get; init; }
    public long SizeBytes { get; init; }
    public int Version { get; init; } = 1;
    public DateTimeOffset CreatedAt { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidTo { get; init; }
    /// <summary>Počet slajdov prevedených na obrázky (náhľady, režim playlist).</summary>
    public int SlideCount { get; init; }
    public string? Placeholders { get; init; }
    /// <summary>ok, converting, error</summary>
    public string Status { get; init; } = "ok";
    public string? Error { get; init; }

    public bool IsValidOn(DateOnly day) => (ValidFrom is null || ValidFrom <= day) && (ValidTo is null || ValidTo >= day);
}

/// <summary>Kontrola súboru pred uložením do knižnice.</summary>
public static class MediaValidator
{
    public static string? Validate(string fileName, long size, Stream? content = null)
    {
        var kind = MediaKinds.KindOf(fileName);
        if (kind is null) return $"Nepodporovaná prípona {Path.GetExtension(fileName)}.";
        if (size <= 0) return "Súbor je prázdny.";
        if (size > MediaKinds.MaxBytes) return $"Súbor je väčší ako {MediaKinds.MaxBytes / 1024 / 1024} MB.";
        if (content is null) return null;

        // rýchla kontrola hlavičky: zip (pptx/odp), OLE (ppt) alebo obrázok
        Span<byte> head = stackalloc byte[8];
        var read = content.Read(head);
        if (content.CanSeek) content.Seek(0, SeekOrigin.Begin);
        if (read < 4) return "Súbor je poškodený.";
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        bool isZip = head[0] == 0x50 && head[1] == 0x4B;
        bool isOle = head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0;
        return ext switch
        {
            ".pptx" or ".ppsx" or ".odp" when !isZip => "Súbor nie je platná prezentácia (očakávaný ZIP formát).",
            ".ppt" or ".pps" when !isOle => "Súbor nie je platná prezentácia PowerPoint 97-2003.",
            ".png" when !(head[0] == 0x89 && head[1] == 0x50) => "Súbor nie je PNG.",
            ".jpg" or ".jpeg" when !(head[0] == 0xFF && head[1] == 0xD8) => "Súbor nie je JPEG.",
            _ => null,
        };
    }
}
