using System.Collections.Immutable;
using BoltFetch.Settings;

namespace BoltFetch.Models;

/// <summary>İstenen HTTP sürümü tercihi (CLI: --http 1|2|3).</summary>
public enum HttpVersionPreference
{
    Http11 = 1,
    Http2 = 2,
    Http3 = 3,
}

/// <summary>Var olan journal/.part ile devam etme politikası.</summary>
public enum ResumeMode
{
    /// <summary>Eşleşen journal ve .part varsa devam edilir, yoksa baştan başlanır.</summary>
    Auto = 0,

    /// <summary>Var olan .part/journal silinip baştan başlanır.</summary>
    Never,

    /// <summary>Devam edilecek journal yoksa hata (CLI <c>resume</c> komutu).</summary>
    Required,
}

/// <summary>Bir indirmenin kullanıcı girdileri.</summary>
public sealed class DownloadRequest
{
    public required Uri Uri { get; init; }

    /// <summary>Kullanıcının verdiği ek başlıklar (-H). Yönlendirmede <see cref="Engine.RedirectPolicy"/> kurallarına tabidir.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];

    /// <summary>
    /// User-Agent değeri (CLI: --user-agent). null → -H ile verilen User-Agent, o da yoksa <c>BoltFetch/{sürüm}</c>.
    /// User-Agent hassas sayılmaz; yönlendirmede (cross-host dahil) korunur (G1).
    /// </summary>
    public string? UserAgent { get; init; }

    /// <summary>Cookie başlığı değeri (-b). Başlıklarla aynı yönlendirme kurallarına tabidir.</summary>
    public string? Cookie { get; init; }

    /// <summary>
    /// true ise özel başlıklar ve cookie her yönlendirmede korunur; https→http düşürme dahil
    /// (kullanıcının bilinçli seçimi, G1).
    /// </summary>
    public bool KeepHeadersOnRedirect { get; init; }

    public HttpVersionPreference HttpVersion { get; init; } = HttpVersionPreference.Http2;

    public int MaxRedirects { get; init; } = 10;

    /// <summary>Paralel bağlantı/segment sayısı (aynı zamanda MaxConnectionsPerServer).</summary>
    public int Connections { get; init; } = 8;

    /// <summary>Hedef dosya yolu veya dizini; null ise geçerli dizin + probe'dan gelen ad.</summary>
    public string? OutputPath { get; init; }

    // Kuyruktan gelen yeni öğelerde OutputPath bir dizindir. Ad belirtilmediyse probe sonucu kullanılır.
    internal ImmutableArray<DownloadCategory> Categories { get; init; }

    internal string? RequestedFileName { get; init; }

    /// <summary>Tüm bağlantılar için toplam hız sınırı (bayt/sn); null = sınırsız.</summary>
    public long? MaxBytesPerSecond { get; init; }

    /// <summary>Beklenen SHA-256 (hex); null = doğrulama yok.</summary>
    public string? ExpectedSha256 { get; init; }

    /// <summary>
    /// Beklenen özet: <c>sha256:HEX</c>, <c>sha512:HEX</c> ya da yalnız hex (64 hane = SHA-256, 128 hane = SHA-512).
    /// <see cref="ExpectedSha256"/> ile birlikte verilemez.
    /// </summary>
    public string? ExpectedHash { get; init; }

    /// <summary>true ise beklenen değer verilmese de tamamlanan dosyanın SHA-256 değeri hesaplanır (büyük dosyada maliyetli).</summary>
    public bool ComputeHash { get; init; }

    /// <summary>
    /// Doğrulayıcı olmadan (güçlü ETag / yeterince eski Last-Modified yok) resume'a yine de izin verir (G3);
    /// uyarı <see cref="DownloadResult.Warnings"/> içine yazılır.
    /// </summary>
    public bool ForceResume { get; init; }

    public ResumeMode ResumeMode { get; init; } = ResumeMode.Auto;

    /// <summary>
    /// Proxy ayarı. Varsayılan <see cref="ProxySettings.System"/> (sistem proxy'si, önceki davranış).
    /// Kimlik bilgisi journal'a, loga veya hata mesajına yazılmaz.
    /// </summary>
    public ProxySettings Proxy { get; init; } = ProxySettings.System;

    /// <summary>
    /// false (varsayılan): hedef ad doluysa "ad (1).uzantı", "ad (2).uzantı"... ile benzersiz ad seçilir, mevcut dosyaya dokunulmaz.
    /// true: mevcut dosyanın üzerine yazılır.
    /// </summary>
    public bool OverwriteExisting { get; init; }

    /// <summary>
    /// true: hedef seçilirken, AYNI adresin journal'ı olan (başka bir indirmenin bitmemiş) adaylar da atlanır; yeni numaralı ad seçilir.
    /// Aynı adresten kasıtlı ikinci indirme içindir; varsayılan false (aynı adres → devam).
    /// </summary>
    public bool AvoidSameUrlPartials { get; init; }

    /// <summary>
    /// Hedef seçiminde atlanacak tam yollar (kuyruktaki başka öğelerin hedefleri). Aynı adresin iki öğesi birbirinin bitmemiş dosyasına
    /// ya da adına bağlanmasın diye yönetici verir; boş = bugünkü davranış.
    /// </summary>
    public IReadOnlyCollection<string> ReservedPaths { get; init; } = [];
}
