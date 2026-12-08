using BoltFetch.Models;

namespace BoltFetch.Media.Dash;

public enum DashErrorCode
{
    Malformed,
    TooLarge,
    LiveNotSupported,
    MultiPeriodNotSupported,
    EncryptionNotSupported,
    NoMatchingRepresentation,
    RangeNotHonored,
    MuxerRequired,
    MediaMuxFailed,
    ResumeConflict,
}

public sealed class DashException(DashErrorCode code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public DashErrorCode Code { get; } = code;
}

public sealed record DashManifest(
    Uri Uri, TimeSpan? MediaPresentationDuration,
    IReadOnlyList<DashRepresentation> VideoRepresentations, IReadOnlyList<DashRepresentation> AudioRepresentations);

public sealed record DashRepresentation(
    string Id, long Bandwidth, int? Width, int? Height, string? Codecs, IReadOnlyList<DashSegment> Segments);

public sealed record DashSegment(Uri Uri, DashByteRange? ByteRange = null);

public sealed record DashByteRange(long Start, long Length)
{
    public long End => checked(Start + (Length - 1));
}

public sealed record DashDownloadRequest
{
    public required Uri ManifestUri { get; init; }
    public string OutputPath { get; init; } = string.Empty;
    public int Connections { get; init; } = 6;
    public int? MaxHeight { get; init; }
    public string? FfmpegPath { get; init; }
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
    public string? Cookie { get; init; }
    public string? UserAgent { get; init; }
    public ProxySettings Proxy { get; init; } = ProxySettings.System;
    public bool KeepHeadersOnRedirect { get; init; }
    public HttpVersionPreference HttpVersion { get; init; } = HttpVersionPreference.Http2;
    public long? MaxBytesPerSecond { get; init; }
    public Guid? OwnerId { get; init; }

    /// <summary>Çalışırken hızı değiştirilebilen öğe kovası (verilirse <see cref="MaxBytesPerSecond"/> yok sayılır).</summary>
    public Throttling.SharedTokenBucket? RateBucket { get; init; }

    /// <summary>Tüm indirmelerin ortak (küresel) hız kovası.</summary>
    public Throttling.SharedTokenBucket? GlobalBucket { get; init; }

    /// <summary>
    /// <see cref="OutputPath"/> boşsa kullanılır: önerilen dosya adını (<c>ad.mp4</c>) alıp tam taban yolu döndürür (klasör/kategori çağıranın işi).
    /// Taban doluysa <c>ad (1)</c>, <c>ad (2)</c>... denenir; çıktı her zaman <c>.mp4</c> olur.
    /// </summary>
    public Func<string, string>? ResolveOutputBase { get; init; }

    /// <summary>Nihai yol seçilip hedef kilidi alındıktan sonra, ilk segmentten önce çağrılır.</summary>
    public Action<string>? OutputSelected { get; init; }
}

public sealed record DashDownloadResult(string OutputPath, int SegmentCount, long BytesWritten)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record DashProgress(
    int SegmentsDone, int SegmentsTotal, long BytesDownloaded, long? EstimatedTotalBytes, double BytesPerSecond);
