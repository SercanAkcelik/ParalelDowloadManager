namespace BoltFetch.Media;

/// <summary>Kuyruk öğesinin indirme türü. İleride <c>Dash</c> eklenecek (21c): dağıtım bu enum üzerinden yapılır.</summary>
public enum MediaKind
{
    /// <summary>Normal dosya (motor, Range ile parçalı).</summary>
    File = 0,

    /// <summary>HLS (.m3u8) akışı: segmentler indirilip tek dosyada birleştirilir.</summary>
    Hls,
}

/// <summary>Adres ya da içerik türünden akış türünü saptayan yardımcılar.</summary>
public static class MediaDetector
{
    /// <summary>Yol (sorgu hariç) <c>.m3u8</c> ile bitiyorsa true.</summary>
    public static bool IsHlsUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>Content-Type</c> HLS liste türü mü (parametreler yok sayılır).</summary>
    public static bool IsHlsContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        var type = (semicolon >= 0 ? contentType[..semicolon] : contentType).Trim();
        return type.Equals("application/vnd.apple.mpegurl", StringComparison.OrdinalIgnoreCase)
            || type.Equals("application/x-mpegurl", StringComparison.OrdinalIgnoreCase)
            || type.Equals("audio/mpegurl", StringComparison.OrdinalIgnoreCase)
            || type.Equals("audio/x-mpegurl", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Medya listesi okunmadan önce adres için tahmini dosya adı (<c>ad.ts</c>); kategori önerisi için.</summary>
    public static string SuggestHlsFileName(Uri uri)
    {
        var name = Storage.FilenameSanitizer.Resolve(null, uri);
        var stem = name.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
        return Storage.FilenameSanitizer.Sanitize(stem) + ".ts";
    }
}
