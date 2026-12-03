using System.Text.Json.Serialization;

namespace BoltFetch.Models;

/// <summary>Resume journal (.idm.meta) içeriği. Yalnız diske yazılmış (PersistedOffset) ilerleme tutulur.</summary>
public sealed class DownloadMetadata
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public string Url { get; set; } = string.Empty;

    public string FinalUrl { get; set; } = string.Empty;

    public long TotalBytes { get; set; }

    /// <summary>Yalnız güçlü ETag; zayıf ise null.</summary>
    public string? ETag { get; set; }

    public bool IsWeakETag { get; set; }

    public DateTimeOffset? LastModified { get; set; }

    public DateTimeOffset? Date { get; set; }

    /// <summary>Resume sırasında hangi doğrulayıcıya güvenileceği (G3).</summary>
    public ResumeValidatorKind ValidatorKind { get; set; }

    /// <summary>Nihai dosya adı (dizinsiz).</summary>
    public string FileName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<SegmentRecord> Segments { get; set; } = [];
}

/// <summary>Resume'da kullanılabilen doğrulayıcı türü (G3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResumeValidatorKind>))]
public enum ResumeValidatorKind
{
    /// <summary>Güvenilir doğrulayıcı yok: otomatik resume yapılmaz (ForceResume gerekir).</summary>
    None = 0,

    /// <summary>Güçlü ETag.</summary>
    StrongETag,

    /// <summary>Last-Modified, Date'ten >= 60 sn eski olduğu için güçlü sayıldı.</summary>
    LastModified,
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
