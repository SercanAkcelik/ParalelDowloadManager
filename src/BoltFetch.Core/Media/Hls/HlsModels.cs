using BoltFetch.Models;

namespace BoltFetch.Media.Hls;

public enum HlsErrorCode
{
    NotPlaylist,
    LiveStreamNotSupported,
    EncryptionNotSupported,
    Malformed,
    TooLarge,
    SeparateAudioRequiresMuxer,
    RangeNotHonored,
    UnsupportedMapChange,
    NoMatchingVariant,
    InvalidEncryption,
}

public sealed class HlsException(HlsErrorCode code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public HlsErrorCode Code { get; } = code;
}

public abstract record HlsPlaylist(Uri Uri);

public sealed record HlsMasterPlaylist(
    Uri Uri, IReadOnlyList<HlsVariantInfo> Variants, IReadOnlyList<HlsRendition> Renditions) : HlsPlaylist(Uri);

public sealed record HlsVariantInfo(
    Uri Uri, long Bandwidth, long? AverageBandwidth, int? Width, int? Height,
    string? Codecs, string? AudioGroup, double? FrameRate);

public enum HlsRenditionType { Audio, Subtitles }

public sealed record HlsRendition(
    HlsRenditionType Type, string GroupId, string Name, string? Language, bool IsDefault, Uri? Uri);

public sealed record HlsMediaPlaylist(
    Uri Uri, long? TargetDuration, ulong MediaSequence, string? PlaylistType,
    IReadOnlyList<HlsSegment> Segments) : HlsPlaylist(Uri);

public sealed record HlsSegment(
    Uri Uri, double Duration, ulong Sequence, HlsByteRange? ByteRange,
    HlsKey? Key, HlsMap? Map, bool Discontinuity);

public sealed record HlsByteRange(long Start, long Length)
{
    public long End => checked(Start + (Length - 1));
}

/// <summary>IvHex, varsa 128 bitlik IV'nin sıfırla doldurulmuş hex gösterimidir.</summary>
public sealed record HlsKey(Uri Uri, string? IvHex);

public sealed record HlsMap(Uri Uri, HlsByteRange? ByteRange, HlsKey? Key);

public sealed record HlsDownloadRequest
{
    public required Uri PlaylistUri { get; init; }

    /// <summary>Dosya yolu. Boş bırakılırsa liste adından ve medya türünden üretilir.</summary>
    public string OutputPath { get; init; } = string.Empty;

    public int Connections { get; init; } = 6;
    public int? MaxHeight { get; init; }
    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
    public string? Cookie { get; init; }
    public string? UserAgent { get; init; }
    public ProxySettings Proxy { get; init; } = ProxySettings.System;
    public bool KeepHeadersOnRedirect { get; init; }
    public HttpVersionPreference HttpVersion { get; init; } = HttpVersionPreference.Http2;

    /// <summary>Segment ve init aktarımı için toplam hız sınırı (bayt/sn).</summary>
    public long? MaxBytesPerSecond { get; init; }

    /// <summary>
    /// <see cref="OutputPath"/> boşsa kullanılır: önerilen dosya adını (uzantı medya listesinden: <c>.ts</c>/<c>.mp4</c>) alıp tam taban yolu
    /// döndürür (klasör/kategori/kullanıcı adı çağıranın işidir). Taban doluysa <c>ad (1)</c>, <c>ad (2)</c>... denenir.
    /// </summary>
    public Func<string, string>? ResolveOutputBase { get; init; }

    /// <summary>Nihai yol seçilip hedef kilidi alındıktan sonra, ilk segmentten önce çağrılır (yalnız bu istek yolunda).</summary>
    public Action<string>? OutputSelected { get; init; }

    /// <summary>
    /// Bu indirmenin sahibi (kuyruk öğesi kimliği). Devam bilgisi yazılırken kaydedilir; başka sahibin devam bilgisi olan hedef
    /// kullanılmaz (<c>ad (1)</c> / <see cref="BoltFetchException"/>). CLI'da null.
    /// </summary>
    public string? OwnerId { get; init; }

    /// <summary>Çalışırken hızı değiştirilebilen öğe kovası (verilirse <see cref="MaxBytesPerSecond"/> yok sayılır).</summary>
    public Throttling.SharedTokenBucket? RateBucket { get; init; }

    /// <summary>Tüm indirmelerin ortak (küresel) hız kovası.</summary>
    public Throttling.SharedTokenBucket? GlobalBucket { get; init; }

    /// <summary>Ses ayrı bir akıştaysa birleştirmek için kullanılacak ffmpeg.exe yolu (boşsa <c>FfmpegLocator</c> sırası).</summary>
    public string? FfmpegPath { get; init; }
}

public sealed record HlsDownloadResult(string OutputPath, Uri? VariantUri, int SegmentCount, long BytesWritten)
{
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record HlsProgress(
    int SegmentsDone, int SegmentsTotal, long BytesDownloaded, long? EstimatedTotalBytes, double BytesPerSecond);
