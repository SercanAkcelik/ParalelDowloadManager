using System.IO;
using System.Net.Http;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Media.Tools;
using BoltFetch.Media.YtDlp;

namespace BoltFetch.Desktop.Services;

/// <summary>
/// yt-dlp'nin kullanıcı onaylı kurulumu ve güncellemesi (<see cref="FfmpegSetupService"/> ile aynı desen): önce onay diyaloğu (kaynak, boyut, lisans),
/// onay yoksa hiçbir ağ isteği yapılmaz; onaydan sonra iptal edilebilir ilerleme penceresiyle <see cref="YtDlpInstaller"/> çalışır.
/// Güncelleme de aynı onay akışıdır (yeni sürüm indirilip değiştirilir; <c>yt-dlp -U</c> kullanılmaz).
/// </summary>
public sealed class YtDlpSetupService(YtDlpInstaller? installer = null)
{
    /// <summary>Uygulamanın kullandığı varsayılan örnek (gerçek kaynak: github.com/yt-dlp/yt-dlp). Testler kendi örneğini verir.</summary>
    public static YtDlpSetupService Default { get; } = new();

    private readonly YtDlpInstaller _installer = installer ?? new YtDlpInstaller();
    private bool _running;

    /// <summary>Onay diyaloğunun metni: kaynak adres, yaklaşık boyut, lisans ve indirmenin nereden yapıldığı.</summary>
    public static string BuildConsentMessage(ToolInstallInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return $"{info.Name} kurulsun ya da güncellensin mi?\n\n"
            + "yt-dlp, YouTube videolarını indirmek için kullanılan açık kaynak bir araçtır. YouTube kullanım şartları indirmeyi kısıtlayabilir; "
            + "yalnız hakkınız olan içerikleri indirin.\n\n"
            + $"Kaynak: {info.SourceUrl.AbsoluteUri}\n"
            + $"Yaklaşık boyut: ~{Formatting.Bytes(info.ApproxSizeBytes)}\n"
            + $"Lisans: {info.License}\n\n"
            + "BoltFetch bu dosyayı GitHub'daki yt-dlp/yt-dlp sürümünden indirir. Dosyanın SHA-256 özeti sürümle yayımlanan listeyle doğrulanır "
            + "ve yalnız yt-dlp.exe, kullanıcı klasörünüzdeki BoltFetch araçlar dizinine yazılır. Onaylamazsanız hiçbir şey indirilmez.";
    }

    /// <summary>Kurulumu başlatır. Kurulan yolu döner; onay verilmediyse, iptal edildiyse ya da hata olduysa null (hata kullanıcıya gösterilir).</summary>
    public Task<string?> InstallAsync(IDialogService dialogs) => RunAsync(dialogs, static (installer, consent, progress, token) =>
        installer.InstallAsync(consent, progress, token));

    /// <summary>Yeni sürümü aynı onay akışıyla indirip kurulu dosyanın yerine koyar (bkz. <see cref="InstallAsync"/>).</summary>
    public Task<string?> UpdateAsync(IDialogService dialogs) => RunAsync(dialogs, static (installer, consent, progress, token) =>
        installer.UpdateAsync(consent, progress, token));

    private async Task<string?> RunAsync(IDialogService dialogs,
        Func<YtDlpInstaller, IToolInstallConsent, IProgress<ToolInstallProgress>, CancellationToken, Task<string?>> run)
    {
        ArgumentNullException.ThrowIfNull(dialogs);
        if (_running)
        {
            return null;
        }

        _running = true;
        var progress = new ToolInstallViewModel("yt-dlp");
        try
        {
            // Onay görevin ilk satırlarında, çağıran (arayüz) iş parçacığında ve ağ isteğinden ÖNCE istenir.
            var task = run(_installer, new DialogConsent(dialogs), progress, progress.Token);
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
            dialogs.ShowMessage("yt-dlp kurulamadı", "yt-dlp kurulumu tamamlanamadı: " + ex.Message);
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
