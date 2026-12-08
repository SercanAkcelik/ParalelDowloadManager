using System.IO;
using System.Net.Http;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Media.Tools;

namespace BoltFetch.Desktop.Services;

/// <summary>
/// ffmpeg'in kullanıcı onaylı kurulumu: önce onay diyaloğu (kaynak, boyut, lisans), onay yoksa hiçbir ağ isteği yapılmaz;
/// onaydan sonra iptal edilebilir ilerleme penceresiyle <see cref="FfmpegInstaller"/> çalışır.
/// </summary>
public sealed class FfmpegSetupService(FfmpegInstaller? installer = null)
{
    /// <summary>Uygulamanın kullandığı varsayılan örnek (gerçek kaynak: BtbN/FFmpeg-Builds). Testler kendi örneğini verir.</summary>
    public static FfmpegSetupService Default { get; } = new();

    private readonly FfmpegInstaller _installer = installer ?? new FfmpegInstaller();
    private bool _running;

    /// <summary>Onay diyaloğunun metni: kaynak adres, yaklaşık boyut, lisans ve indirmenin nereden yapıldığı.</summary>
    public static string BuildConsentMessage(ToolInstallInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return $"{info.Name} kurulsun mu?\n\n"
            + "ffmpeg, ses ve görüntüsü ayrı akışlarda olan videoları (DASH ve bazı HLS) tek dosyada birleştirmek için gerekir.\n\n"
            + $"Kaynak: {info.SourceUrl.AbsoluteUri}\n"
            + $"Yaklaşık boyut: ~{Formatting.Bytes(info.ApproxSizeBytes)}\n"
            + $"Lisans: {info.License}\n\n"
            + "BoltFetch bu dosyayı GitHub'daki BtbN/FFmpeg-Builds sürümünden indirir. Arşivin SHA-256 özeti doğrulanır ve yalnız "
            + "ffmpeg.exe, kullanıcı klasörünüzdeki BoltFetch araçlar dizinine çıkarılır. Onaylamazsanız hiçbir şey indirilmez.";
    }

    /// <summary>Kurulumu başlatır. Kurulan yolu döner; onay verilmediyse, iptal edildiyse ya da hata olduysa null (hata kullanıcıya gösterilir).</summary>
    public async Task<string?> InstallAsync(IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        if (_running)
        {
            return null;
        }

        _running = true;
        var progress = new ToolInstallViewModel("ffmpeg");
        try
        {
            // Onay InstallAsync'in ilk satırlarında, çağıran (arayüz) iş parçacığında ve ağ isteğinden ÖNCE istenir.
            var task = _installer.InstallAsync(new DialogConsent(dialogs), progress, progress.Token);
            if (!task.IsCompleted)
            {
                _ = task.ContinueWith(static (_, state) => ((ToolInstallViewModel)state!).Finish(), progress, TaskScheduler.Default);
                dialogs.ShowToolInstallProgress(progress);
            }

            return await task.ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            dialogs.ShowMessage("ffmpeg kurulamadı", "ffmpeg kurulumu tamamlanamadı: " + ex.Message);
            return null;
        }
        finally
        {
            _running = false;
            progress.Dispose();
        }
    }

    private sealed class DialogConsent(IDialogService dialogs) : IToolInstallConsent
    {
        public Task<bool> ConfirmAsync(ToolInstallInfo info, CancellationToken cancellationToken) =>
            Task.FromResult(dialogs.ConfirmToolInstall(info));
    }
}
