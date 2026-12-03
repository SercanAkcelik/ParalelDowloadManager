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

    public double AverageBytesPerSecond =>
        Elapsed.TotalSeconds > 0 ? TotalBytes / Elapsed.TotalSeconds : 0;
}
