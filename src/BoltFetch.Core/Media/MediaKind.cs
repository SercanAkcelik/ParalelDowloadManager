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

    /// <summary>YouTube videosu: yt-dlp süreci öğe olarak çalışır (adres bir YouTube izleme sayfasıdır); ses ve görüntü gerekirse ffmpeg ile birleştirilir.</summary>
    YouTube,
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

    /// <summary>Akış ipucunun IPC/uzantı metni (<c>"hls"</c>/<c>"dash"</c>/<c>"youtube"</c>); dosya türü için null.</summary>
    public static string? ToHint(MediaKind? kind) => kind switch
    {
        MediaKind.Hls => "hls",
        MediaKind.Dash => "dash",
        MediaKind.YouTube => "youtube",
        _ => null,
    };

    /// <summary>İpucu metnini türe çevirir; yalnız <c>"hls"</c>/<c>"dash"</c>/<c>"youtube"</c> geçerlidir.</summary>
    public static bool TryParseHint(string? hint, out MediaKind kind)
    {
        kind = hint switch
        {
            "hls" => MediaKind.Hls,
            "dash" => MediaKind.Dash,
            "youtube" => MediaKind.YouTube,
            _ => MediaKind.File,
        };
        return kind != MediaKind.File;
    }

    /// <summary>
    /// Adres bir YouTube video sayfası mı: yalnız <c>youtube.com</c>, <c>www.</c>, <c>m.</c> (tam eşleşme; alt alan adı eki yok) için <c>/watch?v=</c> ve
    /// <c>/shorts/</c>, ve <c>youtu.be/</c> için kimlik yolu. Kullanıcı bilgisi ve varsayılan dışı port reddedilir. Liste/kanal/ana sayfa değildir.
    /// </summary>
    public static bool IsYouTubeUrl(Uri? uri) => TryGetYouTubeVideoId(uri, out _);

    /// <summary><see cref="IsYouTubeUrl"/> kuralıyla video kimliğini (yalnız <c>[A-Za-z0-9_-]</c>, en çok 32 karakter) çıkarır.</summary>
    public static bool TryGetYouTubeVideoId(Uri? uri, out string id)
    {
        id = string.Empty;
        if (uri is not { IsAbsoluteUri: true } || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0 || !uri.IsDefaultPort)
        {
            return false;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        string? candidate = null;
        if (host == "youtu.be")
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            candidate = segments.Length == 1 ? segments[0] : null;
        }
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com")
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments is ["watch"])
            {
                foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = pair.IndexOf('=', StringComparison.Ordinal);
                    if (eq > 0 && pair[..eq] == "v")
                    {
                        candidate = Uri.UnescapeDataString(pair[(eq + 1)..]);
                        break;
                    }
                }
            }
            else if (segments is ["shorts", var shortId])
            {
                candidate = shortId;
            }
        }

        if (candidate is not { Length: > 0 and <= 32 } || !candidate.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            return false;
        }

        id = candidate;
        return true;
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
