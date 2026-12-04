namespace BoltFetch.Models;

/// <summary>Tamamlanan indirmenin özeti.</summary>
public sealed record DownloadResult(
    string FilePath,
    long TotalBytes,
    TimeSpan Elapsed,
    string? Sha256Hex,
    bool Resumed)
{
    /// <summary>Gerçekten iş alan (en az bir segment indiren) bağlantı sayısı.</summary>
    public int ConnectionsUsed { get; init; }

    /// <summary>Work-stealing ile bölünen segment sayısı.</summary>
    public int StealCount { get; init; }

    /// <summary>Geçici hata sonrası yapılan yeniden deneme sayısı (stall yeniden denemeleri dahil).</summary>
    public int RetryCount { get; init; }

    /// <summary>Watchdog'un mutlak durma (sıfır-ilerleme) nedeniyle iptal ettiği bağlantı sayısı.</summary>
    public int StallCount { get; init; }

    /// <summary>Yavaşlık kuralının işaretlediği segment sayısı.</summary>
    public int SlowMarkCount { get; init; }

    /// <summary>403/410 sonrası gerçekten yapılan re-probe sayısı (eşzamanlı istekler tek probe'a indirgenir).</summary>
    public int ReProbeCount { get; init; }

    /// <summary>Sunucudan alınan 429 (Too Many Requests) yanıtı sayısı.</summary>
    public int RateLimitCount { get; init; }

    /// <summary>429 sonrası eşzamanlı bağlantı sınırının düşürülme sayısı.</summary>
    public int ConcurrencyReductions { get; init; }

    /// <summary>Hesaplanan özet (hex, küçük harf); hesaplanmadıysa null.</summary>
    public string? Hash { get; init; }

    /// <summary>"sha256" ya da "sha512"; <see cref="Hash"/> null ise null.</summary>
    public string? HashAlgorithm { get; init; }

    /// <summary>Kullanıcıya gösterilecek uyarılar (ör. zorla resume, bozuk journal nedeniyle baştan başlama).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    public double AverageBytesPerSecond =>
        Elapsed.TotalSeconds > 0 ? TotalBytes / Elapsed.TotalSeconds : 0;
}
