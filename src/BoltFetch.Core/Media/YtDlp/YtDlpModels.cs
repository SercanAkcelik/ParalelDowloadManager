using System.Text.Json.Serialization;

namespace BoltFetch.Media.YtDlp;

/// <param name="FfmpegPath">ffmpeg.exe tam yolu (<c>--ffmpeg-location</c>); null → yt-dlp kendi arar.</param>
/// <param name="MergeToMp4">Ayrı ses ve görüntü <c>.mp4</c> içinde birleştirilir.</param>
/// <param name="LimitRateBytesPerSecond">Başlangıç hız sınırı (<c>--limit-rate</c>, bayt/sn); süreç başladıktan sonra değişmez. null/0 → sınırsız.</param>
public sealed record YtDlpOptions(string? FfmpegPath = null, bool MergeToMp4 = false, long? LimitRateBytesPerSecond = null);

public sealed record YtDlpProgress(long? DownloadedBytes, long? TotalBytes, long? EstimatedTotalBytes, double? SpeedBytesPerSecond);

public sealed record YtDlpChoice(string Label, string FormatSelector, bool RequiresFfmpeg);

public sealed record YtDlpVideoInfo(
    string? Id, string? Title, double? Duration, string? Uploader, YtDlpFormat[]? Formats,
    [property: JsonPropertyName("is_live")] bool? IsLive);

public sealed record YtDlpFormat(
    [property: JsonPropertyName("format_id")] string? FormatId,
    string? Ext, string? Vcodec, string? Acodec, int? Width, int? Height, double? Fps, double? Tbr,
    long? Filesize, [property: JsonPropertyName("filesize_approx")] long? FilesizeApprox, string? Protocol);

public enum YtDlpErrorCode
{
    Failed,
    LiveNotSupported,
    SignInRequired,
    Unavailable,
    DrmProtected,
    RateLimited,
    ToolNotFound,
}

public sealed class YtDlpException(YtDlpErrorCode code, string message) : Exception(message)
{
    public YtDlpErrorCode Code { get; } = code;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(YtDlpVideoInfo))]
internal sealed partial class YtDlpJsonContext : JsonSerializerContext;
