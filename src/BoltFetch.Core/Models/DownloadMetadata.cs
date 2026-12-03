using System.Text.Json.Serialization;

namespace BoltFetch.Models;

/// <summary>Resume journal (.idm.meta) içeriği. Yalnız diske yazılmış (PersistedOffset) ilerleme tutulur.</summary>
public sealed class DownloadMetadata
{
    public int FormatVersion { get; set; } = 1;

    public string Url { get; set; } = string.Empty;

    public string FinalUrl { get; set; } = string.Empty;

    public long TotalBytes { get; set; }

    /// <summary>Yalnız güçlü ETag; zayıf ise null.</summary>
    public string? ETag { get; set; }

    public bool IsWeakETag { get; set; }

    public DateTimeOffset? LastModified { get; set; }

    public DateTimeOffset? Date { get; set; }

    public List<SegmentRecord> Segments { get; set; } = [];
}

/// <summary>Yarı-açık [Start, End) segmenti; PersistedOffset diske yazılmış son bayt + 1.</summary>
public sealed class SegmentRecord
{
    public long Start { get; set; }

    public long End { get; set; }

    public long PersistedOffset { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(DownloadMetadata))]
public sealed partial class BoltFetchJsonContext : JsonSerializerContext;
