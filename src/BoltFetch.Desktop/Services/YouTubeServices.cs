using BoltFetch.Media.Tools;
using BoltFetch.Media.YtDlp;

namespace BoltFetch.Desktop.Services;

/// <summary>
/// YouTube (yt-dlp) arayüz bağımlılıkları: araç bulucular, süreç çalıştırıcılar ve onaylı kurucular. Uygulama varsayılanları gerçektir;
/// testler hiçbir süreç/ağ kullanmayan sahtelerini verir (makinede gerçek ffmpeg/yt-dlp olabilir).
/// </summary>
public sealed class YouTubeServices
{
    public static YouTubeServices Default { get; } = new();

    /// <summary>yt-dlp.exe bulucu (ayar yolu → bulunan yol).</summary>
    public Func<string?, string?> FindYtDlp { get; init; } = YtDlpLocator.Find;

    /// <summary>ffmpeg.exe bulucu (ayar yolu → bulunan yol); yalnız dosya varlığına bakar.</summary>
    public Func<string?, string?> FindFfmpeg { get; init; } = FfmpegLocator.Find;

    /// <summary><c>yt-dlp -J</c> çalıştırıcısı; null → gerçek süreç.</summary>
    public IStreamingProcessRunner? Runner { get; init; }

    /// <summary><c>yt-dlp --version</c> çalıştırıcısı; null → gerçek süreç.</summary>
    public IProcessRunner? VersionRunner { get; init; }

    public YtDlpSetupService YtDlpSetup { get; init; } = YtDlpSetupService.Default;

    public FfmpegSetupService FfmpegSetup { get; init; } = FfmpegSetupService.Default;
}
