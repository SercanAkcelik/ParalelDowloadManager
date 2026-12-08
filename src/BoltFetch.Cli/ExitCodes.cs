using System.Net.Http;
using BoltFetch.Media.Dash;
using BoltFetch.Media.Hls;
using BoltFetch.Media.YtDlp;

namespace BoltFetch.Cli;

/// <summary>Çıkış kodları ve hata→kod/ileti eşlemesi (README tablosuyla aynı olmalı).</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Unexpected = 1;
    public const int Usage = 2;
    public const int Network = 3;
    public const int RemoteChanged = 4;
    public const int Disk = 5;
    public const int HashMismatch = 6;
    public const int ResumeNotPossible = 7;
    public const int Busy = 8;
    public const int ToolNotFound = 9;
    public const int Cancelled = 130;

    public static int FromErrorCode(BoltFetchErrorCode code) => code switch
    {
        BoltFetchErrorCode.Unknown => Unexpected,
        BoltFetchErrorCode.Http3NotSupported => Usage,
        BoltFetchErrorCode.InvalidHash => Usage,
        BoltFetchErrorCode.HttpStatus => Network,
        BoltFetchErrorCode.TooManyRedirects => Network,
        BoltFetchErrorCode.InvalidRedirect => Network,
        BoltFetchErrorCode.RangeNotHonored => Network,
        BoltFetchErrorCode.ContentEncodingNotIdentity => Network,
        BoltFetchErrorCode.RetriesExhausted => Network,
        BoltFetchErrorCode.MediaLiveStreamNotSupported => Usage,
        BoltFetchErrorCode.MediaEncrypted => Usage,
        BoltFetchErrorCode.MediaSeparateAudio => Usage,
        BoltFetchErrorCode.MediaMuxerRequired => Usage,
        BoltFetchErrorCode.MediaMuxFailed => Disk,
        BoltFetchErrorCode.MediaMalformed => Network,
        BoltFetchErrorCode.YtDlpNotFound => Usage, // kuyruk hatası; "bulunamadı" çıkış kodu (9) CLI ytdlp komutunun kendi özel durumundadır
        BoltFetchErrorCode.YtDlpSignInRequired => Usage,
        BoltFetchErrorCode.YtDlpUnavailable => Usage,
        BoltFetchErrorCode.YtDlpRateLimited => Network,
        BoltFetchErrorCode.YtDlpFailed => Network,
        BoltFetchErrorCode.RateLimited => Network,
        BoltFetchErrorCode.AllStalled => Network,
        BoltFetchErrorCode.ProbeTimeout => Network,
        BoltFetchErrorCode.RemoteFileChanged => RemoteChanged,
        BoltFetchErrorCode.UnsafePath => Disk,
        BoltFetchErrorCode.InsufficientDiskSpace => Disk,
        BoltFetchErrorCode.FileTooLargeForFileSystem => Disk,
        BoltFetchErrorCode.DiskFull => Disk,
        BoltFetchErrorCode.DiskWriteFailed => Disk,
        BoltFetchErrorCode.HashMismatch => HashMismatch,
        BoltFetchErrorCode.ResumeNotSafe => ResumeNotPossible,
        BoltFetchErrorCode.NothingToResume => ResumeNotPossible,
        BoltFetchErrorCode.CorruptJournal => ResumeNotPossible,
        BoltFetchErrorCode.DownloadInProgress => Busy,
        _ => Unexpected,
    };

    public static int FromException(Exception ex) => ex switch
    {
        BoltFetchException b => FromErrorCode(b.Code),
        HlsException { Code: HlsErrorCode.NoMatchingVariant or HlsErrorCode.SeparateAudioRequiresMuxer } => Usage,
        HlsException => Network,
        DashException { Code: DashErrorCode.LiveNotSupported or DashErrorCode.MultiPeriodNotSupported or
            DashErrorCode.EncryptionNotSupported or DashErrorCode.NoMatchingRepresentation or DashErrorCode.MuxerRequired } => Usage,
        DashException { Code: DashErrorCode.ResumeConflict } => ResumeNotPossible,
        DashException { Code: DashErrorCode.MediaMuxFailed } => Unexpected,
        DashException => Network,
        YtDlpException { Code: YtDlpErrorCode.ToolNotFound } => ToolNotFound,
        YtDlpException { Code: YtDlpErrorCode.LiveNotSupported or
            YtDlpErrorCode.SignInRequired or YtDlpErrorCode.DrmProtected } => Usage,
        YtDlpException { Code: YtDlpErrorCode.Failed } => Unexpected,
        YtDlpException => Network,
        OperationCanceledException => Cancelled,
        HttpRequestException => Network,
        TimeoutException => Network,
        UnauthorizedAccessException => Disk,
        IOException => Disk,
        _ => Unexpected,
    };

    /// <summary>Tek satır Türkçe özet + (varsa) ipucu.</summary>
    public static (string Message, string? Hint) Describe(Exception ex)
    {
        if (ex is BoltFetchException b)
        {
            var hint = b.Code switch
            {
                BoltFetchErrorCode.ResumeNotSafe => "Sunucu güvenilir bir doğrulayıcı vermiyor; yine de devam etmek için --force-resume kullanın.",
                BoltFetchErrorCode.NothingToResume => "Yeni bir indirme başlatmak için 'boltfetch download' kullanın.",
                BoltFetchErrorCode.CorruptJournal => "İndirmeyi baştan başlatmak için 'boltfetch download --no-resume' kullanın.",
                BoltFetchErrorCode.DownloadInProgress => "Aynı hedef için başka bir boltfetch süreci çalışıyor.",
                BoltFetchErrorCode.Http3NotSupported => "HTTP/3 için QUIC (MsQuic) gerekir; --http 2 veya --http 1 deneyin.",
                BoltFetchErrorCode.HashMismatch => "İndirilen dosya silindi; dosya bozuk ya da beklenen özet yanlış olabilir.",
                BoltFetchErrorCode.RateLimited => "Sunucu hız sınırı uyguluyor; daha sonra 'boltfetch resume' ile devam edin veya -c 1 deneyin.",
                BoltFetchErrorCode.AllStalled => "Sunucu yanıt vermeyi kesti; yarım kalan indirme korundu. Daha sonra 'boltfetch resume' ile devam edin.",
                BoltFetchErrorCode.InvalidHash => "Beklenen biçim: 64 haneli SHA-256, 128 haneli SHA-512 veya sha256:/sha512: önekli hex.",
                _ => null,
            };
            return (b.Message, hint);
        }

        return ex switch
        {
            HlsException { Code: HlsErrorCode.SeparateAudioRequiresMuxer } hls => (hls.Message, "ffmpeg.exe yolunu --ffmpeg ile verin."),
            HlsException hls => (hls.Message, null),
            DashException { Code: DashErrorCode.MuxerRequired } dash => (dash.Message, "ffmpeg.exe yolunu --ffmpeg ile verin."),
            DashException dash => (dash.Message, null),
            YtDlpException { Code: YtDlpErrorCode.ToolNotFound } ytdlp =>
                (ytdlp.Message, "Masaüstünden kurun ya da --ytdlp ile yol verin."),
            YtDlpException ytdlp => (ytdlp.Message, null),
            OperationCanceledException => ("İşlem iptal edildi.", null),
            HttpRequestException h => ($"Ağ hatası: {h.Message}", null),
            UnauthorizedAccessException u => ($"Erişim reddedildi: {u.Message}", null),
            IOException io => ($"Dosya/G-Ç hatası: {io.Message}", null),
            _ => ($"Beklenmeyen hata: {ex.Message}", "Ayrıntı için --verbose kullanın."),
        };
    }
}
