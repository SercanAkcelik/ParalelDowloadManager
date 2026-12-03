using System.Net;

namespace BoltFetch;

/// <summary>BoltFetch'in tüm beklenen (kullanıcıya gösterilebilir) hataları için kodlu istisna.</summary>
public enum BoltFetchErrorCode
{
    Unknown = 0,

    /// <summary>--http 3 istendi ama QUIC/HTTP3 bu platformda kullanılamıyor.</summary>
    Http3NotSupported,

    /// <summary>Sunucu başarısız HTTP durumu döndü (<see cref="BoltFetchException.StatusCode"/> dolu).</summary>
    HttpStatus,

    /// <summary>Maksimum yönlendirme sayısı aşıldı.</summary>
    TooManyRedirects,

    /// <summary>Yönlendirme yanıtında Location yok/geçersiz ya da desteklenmeyen şema.</summary>
    InvalidRedirect,

    /// <summary>Dosya adı/yol hedef dizinin dışına çıkıyor.</summary>
    UnsafePath,

    /// <summary>Sunucu Range isteğine uygun yanıt vermedi (200, uyumsuz Content-Range vb.).</summary>
    RangeNotHonored,

    /// <summary>Content-Encoding identity değil; bayt aralıkları güvenilir değil.</summary>
    ContentEncodingNotIdentity,

    /// <summary>Uzak dosya indirme sırasında değişti (toplam boyut farklı).</summary>
    RemoteFileChanged,

    /// <summary>Hedef sürücüde yeterli boş alan yok (ön kontrol).</summary>
    InsufficientDiskSpace,

    /// <summary>Dosya, hedef dosya sisteminin (örn. FAT32) tek dosya boyut sınırını aşıyor.</summary>
    FileTooLargeForFileSystem,

    /// <summary>Yazma sırasında disk doldu (ERROR_DISK_FULL / ENOSPC).</summary>
    DiskFull,

    /// <summary>Geçici ağ/IO hataları yeniden deneme sınırını aştı.</summary>
    RetriesExhausted,

    /// <summary>Hedef dosyaya yazma sırasında (disk dolu dışında) G/Ç hatası.</summary>
    DiskWriteFailed,
}

public sealed class BoltFetchException : Exception
{
    public BoltFetchException(BoltFetchErrorCode code, string message, HttpStatusCode? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        StatusCode = statusCode;
    }

    public BoltFetchErrorCode Code { get; }

    public HttpStatusCode? StatusCode { get; }
}
