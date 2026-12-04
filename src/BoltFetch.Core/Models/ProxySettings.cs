using System.Net;

namespace BoltFetch.Models;

/// <summary>Proxy kullanım biçimi.</summary>
public enum ProxyMode
{
    /// <summary>Sistem/ortam proxy ayarı (varsayılan; önceki davranış).</summary>
    System = 0,

    /// <summary>Hiçbir proxy kullanılmaz (sistem proxy'si de yok sayılır).</summary>
    None,

    /// <summary>Verilen proxy adresi kullanılır (isteğe bağlı kimlik bilgisiyle).</summary>
    Manual,
}

/// <summary>
/// İndirmenin proxy ayarı. Kimlik bilgisi yalnız bellekte tutulur ve <see cref="ToString"/> dahil hiçbir çıktıya
/// (journal, log, hata mesajı) yazılmaz. <see cref="Address"/> hiçbir zaman kullanıcı bilgisi (user:pass@) içermez.
/// </summary>
public sealed class ProxySettings
{
    /// <summary>Sistem proxy'si (varsayılan).</summary>
    public static ProxySettings System { get; } = new(ProxyMode.System, null, null);

    /// <summary>Proxy kullanma.</summary>
    public static ProxySettings None { get; } = new(ProxyMode.None, null, null);

    private readonly NetworkCredential? _credential;

    private ProxySettings(ProxyMode mode, Uri? address, NetworkCredential? credential)
    {
        Mode = mode;
        Address = address;
        _credential = credential;
    }

    public ProxyMode Mode { get; }

    /// <summary>Manual modda proxy adresi (kullanıcı bilgisi içermez); aksi halde null.</summary>
    public Uri? Address { get; }

    /// <summary>Manual modda kimlik bilgisi var mı.</summary>
    public bool HasCredentials => _credential is not null;

    /// <summary>
    /// Elle proxy. <paramref name="address"/> http/https olmalı; URL'deki <c>user:pass@</c> kısmı varsa kimlik bilgisine taşınır
    /// ve adresten çıkarılır (açıkça verilen <paramref name="userName"/>/<paramref name="password"/> önceliklidir).
    /// </summary>
    public static ProxySettings Manual(Uri address, string? userName = null, string? password = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!address.IsAbsoluteUri || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Proxy adresi http:// veya https:// ile başlayan mutlak bir URL olmalı.", nameof(address));
        }

        if (userName is null && address.UserInfo.Length > 0)
        {
            var parts = address.UserInfo.Split(':', 2);
            userName = Uri.UnescapeDataString(parts[0]);
            password = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
        }

        var clean = new UriBuilder(address) { UserName = string.Empty, Password = string.Empty }.Uri;
        var credential = userName is null ? null : new NetworkCredential(userName, password ?? string.Empty);
        return new ProxySettings(ProxyMode.Manual, clean, credential);
    }

    /// <summary>Yalnız <see cref="ConnectionFactory"/> kullanır: HttpClient'a verilecek kimlik bilgisi.</summary>
    internal NetworkCredential? GetCredential() => _credential;

    /// <summary>Mod ve adres; kimlik bilgisi asla içermez.</summary>
    public override string ToString() => Mode switch
    {
        ProxyMode.Manual => $"Manual({Address})" + (HasCredentials ? " [kimlik bilgisi var]" : string.Empty),
        ProxyMode.None => "None",
        _ => "System",
    };
}
