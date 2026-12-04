using BoltFetch.Engine;

namespace BoltFetch.Telemetry;

/// <summary>Periyodik ilerleme raporu.</summary>
/// <param name="TotalBytes">Toplam boyut; bilinmiyorsa null.</param>
/// <param name="PersistedBytes">Diske yazılmış bayt (K1).</param>
/// <param name="ReceivedBytes">Ağdan alınmış bayt (tamponda olanlar dahil).</param>
/// <param name="BytesPerSecond">Kayan pencere toplam hız.</param>
/// <param name="Eta">Kalan süre tahmini; bilinmiyorsa null.</param>
/// <param name="ActiveConnections">Şu an veri çeken worker sayısı.</param>
/// <param name="Segments">Segment durum özeti.</param>
public sealed record DownloadProgress(
    long? TotalBytes,
    long PersistedBytes,
    long ReceivedBytes,
    double BytesPerSecond,
    TimeSpan? Eta,
    int ActiveConnections,
    SegmentSummary Segments)
{
    /// <summary>
    /// Segment haritası: [0, Total) aralığını boşluksuz kaplayan en çok <see cref="Engine.SegmentManager.MaxMapEntries"/> giriş.
    /// Toplam boyut bilinmiyorsa boştur.
    /// </summary>
    public IReadOnlyList<SegmentSnapshot> SegmentMap { get; init; } = [];

    /// <summary>Şu ana kadarki yeniden deneme sayısı.</summary>
    public int Retries { get; init; }

    /// <summary>Durma (stall) nedeniyle iptal edilen deneme sayısı.</summary>
    public int Stalls { get; init; }

    /// <summary>Alınan HTTP 429 sayısı.</summary>
    public int RateLimits { get; init; }
}
