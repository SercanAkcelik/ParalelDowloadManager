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
}

public sealed record DashDownloadResult(string OutputPath, int SegmentCount, long BytesWritten)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record DashProgress(
    int SegmentsDone, int SegmentsTotal, long BytesDownloaded, long? EstimatedTotalBytes, double BytesPerSecond);
