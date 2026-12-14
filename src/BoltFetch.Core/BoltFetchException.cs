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

    /// <summary>İlk probe (sunucu keşfi) <c>ProbeTimeout</c> içinde yanıtlanmadı.</summary>
    ProbeTimeout,

    /// <summary>Aynı hedef için başka bir indirme (süreç) zaten çalışıyor; kilit alınamadı.</summary>
    DownloadInProgress,

    /// <summary>Doğrulayıcı (güçlü ETag / yeterince eski Last-Modified) yok; otomatik resume güvenli değil (--force-resume gerekir).</summary>
    ResumeNotSafe,

    /// <summary>İndirilen dosyanın özeti beklenen değerle uyuşmuyor.</summary>
    HashMismatch,

    /// <summary>Beklenen hash değeri geçersiz biçimde (uzunluk/hex/algoritma).</summary>
    InvalidHash,

    /// <summary>Resume istendi (ResumeMode.Required) ama devam edilecek journal/.part yok.</summary>
    NothingToResume,

    /// <summary>Journal (.idm.meta) bozuk, sürümü desteklenmiyor ya da .part ile tutarsız.</summary>
    CorruptJournal,

    /// <summary>Sunucu hız sınırı (429) uyguluyor; tek bağlantıya inilse de ilerleme kaydedilemedi. Journal korunur.</summary>
    RateLimited,

    /// <summary>Tüm bağlantılar (worker'lar) durdu: sunucu yanıt vermeyi kesti. Journal korunur; daha sonra resume ile devam edilir.</summary>
    AllStalled,

    /// <summary>Canlı (bitmeyen) HLS akışı; yalnız kayıttan oynatma (VOD) listeleri indirilebilir.</summary>
    MediaLiveStreamNotSupported,

    /// <summary>Akış desteklenmeyen biçimde şifreli (DRM/SAMPLE-AES) ya da şifre çözülemedi.</summary>
    MediaEncrypted,

    /// <summary>Ses ayrı bir listede; ses ile görüntüyü birleştirmek (ffmpeg) bu sürümde yok.</summary>
    MediaSeparateAudio,

    /// <summary>HLS listesi geçersiz, çok büyük ya da desteklenmeyen bir yapıda.</summary>
    MediaMalformed,

    /// <summary>Ses ve görüntü ayrı akışlarda; birleştirmek için ffmpeg gerekli ama bulunamadı.</summary>
    MediaMuxerRequired,

    /// <summary>ffmpeg ses ile görüntüyü birleştiremedi.</summary>
    MediaMuxFailed,

    /// <summary>yt-dlp.exe bulunamadı (YouTube öğesi başlatılamadı); kullanıcı onayıyla kurulabilir.</summary>
    YtDlpNotFound,

    /// <summary>YouTube videosu oturum açmayı gerektiriyor (yaş sınırı, "bot değilim" doğrulaması); tarayıcı çerezi desteklenmiyor.</summary>
    YtDlpSignInRequired,

    /// <summary>YouTube videosu kullanılamıyor (özel, kaldırılmış, bölge kısıtlı).</summary>
    YtDlpUnavailable,

    /// <summary>YouTube istek sınırı uyguluyor (HTTP 429); daha sonra devam edilmeli.</summary>
    YtDlpRateLimited,

    /// <summary>yt-dlp başka bir nedenle başarısız oldu.</summary>
    YtDlpFailed,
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

    /// <summary>Sunucunun 429/503 yanıtındaki Retry-After bekleme süresi (üst sınırsız ham değer); yoksa null.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Motor hedef yolu seçtikten sonra oluşan hatada o hedef (yönetici öğenin <c>FinalPath</c>'ini bununla doldurur); yoksa null.</summary>
    public string? TargetPath { get; internal set; }
}
