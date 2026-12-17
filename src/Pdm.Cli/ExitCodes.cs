using System.Net.Http;
using Pdm.Media.Dash;
using Pdm.Media.Hls;
using Pdm.Media.YtDlp;

namespace Pdm.Cli;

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

    public static int FromErrorCode(PdmErrorCode code) => code switch
    {
        PdmErrorCode.Unknown => Unexpected,
        PdmErrorCode.Http3NotSupported => Usage,
        PdmErrorCode.InvalidHash => Usage,
        PdmErrorCode.HttpStatus => Network,
        PdmErrorCode.TooManyRedirects => Network,
        PdmErrorCode.InvalidRedirect => Network,
        PdmErrorCode.RangeNotHonored => Network,
        PdmErrorCode.ContentEncodingNotIdentity => Network,
        PdmErrorCode.RetriesExhausted => Network,
        PdmErrorCode.MediaLiveStreamNotSupported => Usage,
        PdmErrorCode.MediaEncrypted => Usage,
        PdmErrorCode.MediaSeparateAudio => Usage,
        PdmErrorCode.MediaMuxerRequired => Usage,
        PdmErrorCode.MediaMuxFailed => Disk,
        PdmErrorCode.MediaMalformed => Network,
        PdmErrorCode.YtDlpNotFound => Usage, // kuyruk hatası; "bulunamadı" çıkış kodu (9) CLI ytdlp komutunun kendi özel durumundadır
        PdmErrorCode.YtDlpSignInRequired => Usage,
        PdmErrorCode.YtDlpUnavailable => Usage,
        PdmErrorCode.YtDlpRateLimited => Network,
        PdmErrorCode.YtDlpFailed => Network,
        PdmErrorCode.RateLimited => Network,
        PdmErrorCode.AllStalled => Network,
        PdmErrorCode.ProbeTimeout => Network,
        PdmErrorCode.RemoteFileChanged => RemoteChanged,
        PdmErrorCode.UnsafePath => Disk,
        PdmErrorCode.InsufficientDiskSpace => Disk,
        PdmErrorCode.FileTooLargeForFileSystem => Disk,
        PdmErrorCode.DiskFull => Disk,
        PdmErrorCode.DiskWriteFailed => Disk,
        PdmErrorCode.HashMismatch => HashMismatch,
        PdmErrorCode.ResumeNotSafe => ResumeNotPossible,
        PdmErrorCode.NothingToResume => ResumeNotPossible,
        PdmErrorCode.CorruptJournal => ResumeNotPossible,
        PdmErrorCode.DownloadInProgress => Busy,
        _ => Unexpected,
    };

    public static int FromException(Exception ex) => ex switch
    {
        PdmException b => FromErrorCode(b.Code),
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
        if (ex is PdmException b)
        {
            var hint = b.Code switch
            {
                PdmErrorCode.ResumeNotSafe => "Sunucu güvenilir bir doğrulayıcı vermiyor; yine de devam etmek için --force-resume kullanın.",
                PdmErrorCode.NothingToResume => "Yeni bir indirme başlatmak için 'pdm download' kullanın.",
                PdmErrorCode.CorruptJournal => "İndirmeyi baştan başlatmak için 'pdm download --no-resume' kullanın.",
                PdmErrorCode.DownloadInProgress => "Aynı hedef için başka bir pdm süreci çalışıyor.",
                PdmErrorCode.Http3NotSupported => "HTTP/3 için QUIC (MsQuic) gerekir; --http 2 veya --http 1 deneyin.",
                PdmErrorCode.HashMismatch => "İndirilen dosya silindi; dosya bozuk ya da beklenen özet yanlış olabilir.",
                PdmErrorCode.RateLimited => "Sunucu hız sınırı uyguluyor; daha sonra 'pdm resume' ile devam edin veya -c 1 deneyin.",
                PdmErrorCode.AllStalled => "Sunucu yanıt vermeyi kesti; yarım kalan indirme korundu. Daha sonra 'pdm resume' ile devam edin.",
                PdmErrorCode.InvalidHash => "Beklenen biçim: 64 haneli SHA-256, 128 haneli SHA-512 veya sha256:/sha512: önekli hex.",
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
