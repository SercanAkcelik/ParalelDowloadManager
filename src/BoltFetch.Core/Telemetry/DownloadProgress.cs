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
    SegmentSummary Segments);
