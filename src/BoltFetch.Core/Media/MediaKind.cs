namespace BoltFetch.Media;

/// <summary>Kuyruk öğesinin indirme türü: dağıtım bu enum üzerinden yapılır. Yeni değerler sona eklenir (kalıcı).</summary>
public enum MediaKind
{
    /// <summary>Normal dosya (motor, Range ile parçalı).</summary>
    File = 0,

    /// <summary>HLS (.m3u8) akışı: segmentler indirilip tek dosyada birleştirilir.</summary>
    Hls,

    /// <summary>DASH (.mpd) akışı: ses ve görüntü izleri indirilip (gerekirse ffmpeg ile) tek <c>.mp4</c> dosyasında birleştirilir.</summary>
    Dash,
}

/// <summary>Adres ya da içerik türünden akış türünü saptayan yardımcılar.</summary>
public static class MediaDetector
{
    /// <summary>Yol (sorgu hariç) <c>.m3u8</c> ile bitiyorsa true.</summary>
    public static bool IsHlsUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);

    /// <summary>Yol (sorgu hariç) <c>.mpd</c> ile bitiyorsa true.</summary>
    public static bool IsDashUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>Content-Type</c> DASH bildirimi (<c>application/dash+xml</c>) mi (parametreler yok sayılır).</summary>
    public static bool IsDashContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        var type = (semicolon >= 0 ? contentType[..semicolon] : contentType).Trim();
        return type.Equals("application/dash+xml", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Akış ipucunun IPC/uzantı metni (<c>"hls"</c>/<c>"dash"</c>); dosya türü için null.</summary>
    public static string? ToHint(MediaKind? kind) => kind switch
    {
        MediaKind.Hls => "hls",
        MediaKind.Dash => "dash",
        _ => null,
    };

    /// <summary>İpucu metnini türe çevirir; yalnız <c>"hls"</c>/<c>"dash"</c> geçerlidir.</summary>
    public static bool TryParseHint(string? hint, out MediaKind kind)
    {
        kind = hint switch
        {
            "hls" => MediaKind.Hls,
            "dash" => MediaKind.Dash,
            _ => MediaKind.File,
        };
        return kind != MediaKind.File;
    }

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

    /// <summary>Bildirim okunmadan önce adres için tahmini dosya adı (<c>ad.mp4</c>); kategori önerisi için.</summary>
    public static string SuggestDashFileName(Uri uri)
    {
        var name = Storage.FilenameSanitizer.Resolve(null, uri);
        var stem = name.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return Storage.FilenameSanitizer.Sanitize(stem) + ".mp4";
    }
}
