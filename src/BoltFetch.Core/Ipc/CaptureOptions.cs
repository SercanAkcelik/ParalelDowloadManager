namespace BoltFetch.Ipc;

/// <summary>
/// Tarayıcıdan (pipe üzerinden) gelen isteğe bağlı ek alanlar: referer, cookie, dosya adı.
/// Cookie hassastır: <see cref="ToString"/> değerleri yazmaz. Komut satırı bu alanları asla dolduramaz.
/// </summary>
public sealed record CaptureOptions
{
    public Uri? Referer { get; init; }

    public string? Cookie { get; init; }

    public string? FileName { get; init; }

    public bool Refresh { get; init; }

    /// <summary>İstek tarayıcı uzantısından geldi (başka meta veri olmasa da). Masaüstü bu isteklerde sormadan başlatmaz, onay penceresi açar.</summary>
    public bool FromBrowser { get; init; }

    public long? TotalBytes { get; init; }

    /// <summary>Tarayıcının bildirdiği akış türü ipucu (<see cref="global::BoltFetch.Media.MediaKind.Hls"/> ya da <see cref="global::BoltFetch.Media.MediaKind.Dash"/> ya da <see cref="global::BoltFetch.Media.MediaKind.YouTube"/>); yoksa null.</summary>
    public global::BoltFetch.Media.MediaKind? Media { get; init; }

    /// <summary>
    /// Tarayıcıdan gelen referer/cookie yalnız aynı köken (şema + host + port) için taşınır: farklı host, https→http düşüşü
    /// ya da farklı port'ta cookie/referer verilmez.
    /// </summary>
    public static bool IsSameOrigin(Uri a, Uri b) =>
        Uri.Compare(a, b, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;

    public bool IsEmpty => Referer is null && Cookie is null && FileName is null && !Refresh && !FromBrowser && TotalBytes is null && Media is null;

    /// <summary>Değerler (özellikle cookie) hiçbir metne sızmasın diye yalnız hangi alanların dolu olduğu yazılır.</summary>
    public override string ToString() =>
        $"CaptureOptions {{ Referer = {(Referer is null ? "-" : "set")}, Cookie = {(Cookie is null ? "-" : "set")}, FileName = {(FileName is null ? "-" : "set")}, Refresh = {(Refresh ? "set" : "-")}, TotalBytes = {(TotalBytes is null ? "-" : "set")}, Media = {(Media is null ? "-" : "set")} }}";
}

/// <summary>Referer/cookie/dosya adı doğrulaması (pipe ve native host ortak). Hata metinleri alan DEĞERİ içermez.</summary>
public static class CaptureValidator
{
    public const int MaxRefererLength = 8 * 1024;
    public const int MaxCookieLength = 32 * 1024;
    public const int MaxFileNameLength = 255;

    /// <summary>Tarayıcıdan gelen bir isteğin metadata'sı: alanlar boş olsa da <see cref="CaptureOptions.FromBrowser"/> ile null olmayan bir sonuç döner.</summary>
    public static CaptureOptions MarkFromBrowser(CaptureOptions? options) => (options ?? new CaptureOptions()) with { FromBrowser = true };

    /// <summary>Alanlar boşsa <c>options</c> null döner. Geçersizse false ve değer içermeyen hata.</summary>
    public static bool TryValidate(
        string? referer, string? cookie, string? fileName, out CaptureOptions? options, out string error,
        bool refresh = false, long? totalBytes = null, string? media = null)
    {
        options = null;
        global::BoltFetch.Media.MediaKind? mediaKind = null;
        if (media is not null)
        {
            if (!global::BoltFetch.Media.MediaDetector.TryParseHint(media, out var parsedKind))
            {
                error = "media yalnız \"hls\", \"dash\" ya da \"youtube\" olabilir.";
                return false;
            }

            mediaKind = parsedKind;
        }

        if (totalBytes is <= 0)
        {
            error = "İndirme boyutu sıfırdan büyük olmalı.";
            return false;
        }

        Uri? refererUri = null;
        if (!string.IsNullOrEmpty(referer))
        {
            if (referer.Length > MaxRefererLength)
            {
                error = "Referer çok uzun.";
                return false;
            }

            if (HasControlOrWhitespace(referer)
                || !Uri.TryCreate(referer, UriKind.Absolute, out refererUri)
                || refererUri.Scheme is not ("http" or "https")
                || refererUri.UserInfo.Length > 0)
            {
                error = "Referer geçerli bir http/https adresi değil.";
                return false;
            }

            // Fragment (#...) Referer başlığına yazılmaz.
            refererUri = new Uri(refererUri.GetLeftPart(UriPartial.Query), UriKind.Absolute);
        }

        if (!string.IsNullOrEmpty(cookie))
        {
            if (cookie.Length > MaxCookieLength)
            {
                error = "Cookie çok uzun.";
                return false;
            }

            foreach (var c in cookie)
            {
                if (c is < ' ' or > '~')
                {
                    error = "Cookie yalnız görünür ASCII karakter içerebilir.";
                    return false;
                }
            }
        }
        else
        {
            cookie = null;
        }

        if (!string.IsNullOrEmpty(fileName))
        {
            if (fileName.Length > MaxFileNameLength)
            {
                error = "Dosya adı çok uzun.";
                return false;
            }

            var trimmed = fileName.Trim();
            if (trimmed.Length == 0
                || trimmed.AsSpan().IndexOfAny('/', '\\') >= 0
                || trimmed.Trim('.').Length == 0
                || trimmed.Any(static c => char.IsControl(c) || ":<>|?*\"".Contains(c)))
            {
                error = "Dosya adı geçersiz (boş, yol ayırıcı, '..', denetim karakteri ya da : < > | ? * \").";
                return false;
            }
        }
        else
        {
            fileName = null;
        }

        error = string.Empty;
        var capture = new CaptureOptions
        {
            Referer = refererUri, Cookie = cookie, FileName = fileName?.Trim(), Refresh = refresh, TotalBytes = totalBytes, Media = mediaKind,
        };
        options = capture.IsEmpty ? null : capture;
        return true;
    }

    private static bool HasControlOrWhitespace(string text)
    {
        foreach (var c in text)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }
}
