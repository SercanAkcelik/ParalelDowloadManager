using System.Net;

namespace BoltFetch.Engine;

/// <summary>Yönlendirme kararları (G1): başlık koruma, metod seçimi, Location çözümü. Saf mantık.</summary>
public static class RedirectPolicy
{
    public static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>
    /// Kullanıcının verdiği özel başlıkların (Authorization, X-Api-Key vb.) ve cookie'nin
    /// <paramref name="from"/> → <paramref name="to"/> geçişinde korunup korunmayacağı.
    /// Scheme+host+port aynıysa korunur; aksi halde (farklı host/port, https→http, http→https) düşer.
    /// <paramref name="keepOptIn"/> true ise (--keep-headers-on-redirect) HER durumda korunur,
    /// https→http downgrade dahil: bu kullanıcının bilinçli, riskini üstlendiği bir tercihtir.
    /// </summary>
    public static bool ShouldKeepHeaders(Uri from, Uri to, bool keepOptIn)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (keepOptIn)
        {
            return true;
        }

        return string.Equals(from.Scheme, to.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(from.IdnHost, to.IdnHost, StringComparison.OrdinalIgnoreCase)
            && from.Port == to.Port;
    }

    /// <summary>
    /// Yönlendirme sonrası metod. 303: HEAD korunur (RFC 9110 §15.4.4), diğer her şey GET olur (gövde yok).
    /// 301/302/307/308: metod korunur (yalnız GET/HEAD kullandığımız için POST→GET dönüşümü gerekmez;
    /// 301/302'de POST gelirse tarayıcı geleneği gibi GET'e çevrilir).
    /// </summary>
    public static HttpMethod NextMethod(HttpStatusCode status, HttpMethod current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (status == HttpStatusCode.SeeOther)
        {
            return current == HttpMethod.Head ? HttpMethod.Head : HttpMethod.Get;
        }

        if (status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found && current == HttpMethod.Post)
        {
            return HttpMethod.Get;
        }

        return current;
    }

    /// <summary>Location değerini (göreli olabilir) mevcut URI'ye göre çözer. Yoksa/geçersizse hata.</summary>
    public static Uri ResolveLocation(Uri current, string? location)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (string.IsNullOrWhiteSpace(location))
        {
            throw new BoltFetchException(BoltFetchErrorCode.InvalidRedirect, "Yönlendirme yanıtında Location başlığı yok.");
        }

        if (!Uri.TryCreate(current, location.Trim(), out var target)
            || (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps))
        {
            throw new BoltFetchException(BoltFetchErrorCode.InvalidRedirect, $"Geçersiz yönlendirme hedefi: '{location}'.");
        }

        return target;
    }

    /// <summary>Yönlendirme sayısı sınırı aşıldıysa hata fırlatır. <paramref name="followed"/>: o ana dek izlenen yönlendirme sayısı.</summary>
    public static void EnsureWithinLimit(int followed, int maxRedirects)
    {
        if (followed >= maxRedirects)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.TooManyRedirects,
                $"En fazla {maxRedirects} yönlendirme izlenebilir; sınır aşıldı.");
        }
    }
}
