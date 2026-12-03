namespace BoltFetch.Models;

/// <summary>İstenen HTTP sürümü tercihi (CLI: --http 1|2|3).</summary>
public enum HttpVersionPreference
{
    Http11 = 1,
    Http2 = 2,
    Http3 = 3,
}

/// <summary>Bir indirmenin kullanıcı girdileri.</summary>
public sealed class DownloadRequest
{
    public required Uri Uri { get; init; }

    /// <summary>Kullanıcının verdiği ek başlıklar (-H). Yönlendirmede <see cref="Engine.RedirectPolicy"/> kurallarına tabidir.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];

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

    /// <summary>Tüm bağlantılar için toplam hız sınırı (bayt/sn); null = sınırsız.</summary>
    public long? MaxBytesPerSecond { get; init; }

    /// <summary>Beklenen SHA-256 (hex); null = doğrulama yok.</summary>
    public string? ExpectedSha256 { get; init; }

    public bool ForceResume { get; init; }

    /// <summary>
    /// false (varsayılan): hedef ad doluysa "ad (1).uzantı", "ad (2).uzantı"... ile benzersiz ad seçilir, mevcut dosyaya dokunulmaz.
    /// true: mevcut dosyanın üzerine yazılır.
    /// </summary>
    public bool OverwriteExisting { get; init; }
}
