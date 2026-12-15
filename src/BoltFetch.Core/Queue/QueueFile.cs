using System.Text.Json.Serialization;
using BoltFetch.Media;
using BoltFetch.Models;

namespace BoltFetch.Queue;

/// <summary>Kuyruk dosyasının (queue.json) diske yazılan biçimi. Hassas veriler yalnız <see cref="PersistedItem.ProtectedSecrets"/> içindedir.</summary>
internal sealed class QueueFile
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public List<PersistedItem> Items { get; set; } = [];
}

internal sealed class PersistedItem
{
    public Guid Id { get; set; }

    /// <summary>Kullanıcı bilgisi içermeyen, motora verilen AbsoluteUri (journal URL eşleşmesi için her çalıştırmada aynı).</summary>
    public string Url { get; set; } = string.Empty;

    public string TargetFolder { get; set; } = string.Empty;

    public bool ApplyCategory { get; set; }

    /// <summary>İsteğe bağlı dosya adı (eski kuyruk dosyalarında yok → null).</summary>
    public string? FileName { get; set; }

    public string? FinalPath { get; set; }

    public long? TotalBytes { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<DownloadState>))]
    public DownloadState State { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<BoltFetchErrorCode>))]
    public BoltFetchErrorCode? ErrorCode { get; set; }

    public string? ErrorMessage { get; set; }

    public int? HttpStatus { get; set; }

    public DateTimeOffset AddedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public int Connections { get; set; } = 8;

    public long? MaxBytesPerSecond { get; set; }

    public string? ExpectedHash { get; set; }

    public bool? CanResume { get; set; }

    /// <summary>Geçmişe taşındı (eski dosyalarda yok → false; sürüm numarası değişmez).</summary>
    public bool Archived { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<ResumeValidatorKind>))]
    public ResumeValidatorKind? ValidatorKind { get; set; }

    public long PersistedBytes { get; set; }

    public bool RestartedFromScratch { get; set; }

    public string? Hash { get; set; }

    public string? UserAgent { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<HttpVersionPreference>))]
    public HttpVersionPreference HttpVersion { get; set; } = HttpVersionPreference.Http2;

    public bool KeepHeadersOnRedirect { get; set; }

    public bool ComputeHash { get; set; }

    public bool ForceResume { get; set; }

    /// <summary>İndirme türü (eski kuyruk dosyalarında yok → <see cref="MediaKind.File"/>).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<MediaKind>))]
    public MediaKind Media { get; set; }

    public int? MaxHeight { get; set; }

    /// <summary>Yalnız YouTube öğeleri: yt-dlp biçim seçicisi (eski dosyalarda yok → null).</summary>
    public string? FormatSelector { get; set; }

    /// <summary>Yalnız YouTube: taşıma öncesi yazılan hedef yol (eski dosyalarda yok → null).</summary>
    public string? PendingFinalPath { get; set; }

    /// <summary>Dosya indirmesi tamamlanınca değiştirilecek mevcut dosya (eski dosyalarda yok → null).</summary>
    public string? ReplaceTarget { get; set; }

    public long? ReplaceTargetSize { get; set; }

    public long? ReplaceTargetWriteTicks { get; set; }

    public string? ReplaceSourcePath { get; set; }

    public bool FileReplaced { get; set; }

    public long? ReplaceSourceSize { get; set; }

    public long? ReplaceSourceTicks { get; set; }

    public bool AvoidSameUrlPartials { get; set; }

    public string? ReplaceNote { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<ProxyMode>))]
    public ProxyMode ProxyMode { get; set; }

    /// <summary>Proxy adresi (kullanıcı bilgisi içermez).</summary>
    public string? ProxyAddress { get; set; }

    /// <summary>DPAPI ile korunmuş <see cref="SecretPayload"/> (base64); sır yoksa null.</summary>
    public string? ProtectedSecrets { get; set; }

    /// <summary>Sır vardı ama koruyucu olmadığı için yazılamadı → açılışta "kimlik bilgisi yeniden gerekli".</summary>
    public bool SecretsNotSaved { get; set; }
}

/// <summary>Şifrelenen kısım.</summary>
internal sealed class SecretPayload
{
    public List<SecretHeader> Headers { get; set; } = [];

    public string? Cookie { get; set; }

    public string? ProxyUser { get; set; }

    public string? ProxyPassword { get; set; }
}

internal sealed class SecretHeader
{
    public string Name { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(QueueFile))]
[JsonSerializable(typeof(SecretPayload))]
internal sealed partial class QueueJsonContext : JsonSerializerContext;
