namespace BoltFetch.Models;

/// <summary>Tamamlanan indirmenin özeti.</summary>
public sealed record DownloadResult(
    string FilePath,
    long TotalBytes,
    TimeSpan Elapsed,
    string? Sha256Hex,
    bool Resumed)
{
    public double AverageBytesPerSecond =>
        Elapsed.TotalSeconds > 0 ? TotalBytes / Elapsed.TotalSeconds : 0;
}
