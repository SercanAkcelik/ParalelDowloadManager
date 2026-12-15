using BoltFetch.Desktop.ViewModels;
using BoltFetch.Ipc;
using BoltFetch.Media.Tools;
using BoltFetch.Queue;
using BoltFetch.Settings;

namespace BoltFetch.Desktop.Services;

/// <summary>ViewModel'lerin pencere/iletişim kutusu isteklerini görünüm katmanına bıraktığı soyutlama.</summary>
public interface IDialogService
{
    /// <summary>"URL ekle" penceresini açar (<paramref name="initialUrl"/> ön doldurulur); iptalde null.</summary>
    IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl = null);

    IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl, CaptureOptions? capture, Uri? captureOrigin) =>
        ShowAddUrl(initialUrl);

    /// <summary>Tarayıcıdan yakalanan indirme için küçük onay penceresi; İndir/Sonra indir → true, iptal → false. Varsayılan: gösterilmez.</summary>
    bool ShowCaptureConfirm(CaptureConfirmViewModel viewModel) => false;

    /// <summary>Açık duran yakalama onay penceresini İptal'e basılmış gibi kapatır (yeni yakalama geldi); açık yoksa false.</summary>
    bool CancelCaptureConfirm() => false;

    bool ShowCredentials(CredentialsViewModel viewModel) => false;

    /// <summary>Ayarlar penceresini açar; kaydedilirse yeni ayarlar, iptalde null.</summary>
    AppSettings? ShowSettings(AppSettings current);

    bool Confirm(string title, string message);

    void ShowMessage(string title, string message);

    /// <summary>Klasör seçici; iptalde null.</summary>
    string? PickFolder(string? initial);

    /// <summary>Dosya seçici (<paramref name="filter"/> Windows biçimi: <c>ad|*.uzantı</c>); iptalde null. Varsayılan: seçilemez.</summary>
    string? PickFile(string title, string filter, string? initialFile = null) => null;

    /// <summary>
    /// Araç (ffmpeg) indirme onayı: kaynak adres, yaklaşık boyut ve lisans gösterilir. Varsayılan ve reddetme = false;
    /// false dönerse hiçbir ağ isteği yapılmaz.
    /// </summary>
    bool ConfirmToolInstall(ToolInstallInfo info) => false;

    /// <summary>Kurulum ilerleme penceresi (modal; kurulum bitince <see cref="ToolInstallViewModel.CloseRequested"/> ile kapanır). Varsayılan: gösterilmez.</summary>
    void ShowToolInstallProgress(ToolInstallViewModel viewModel)
    {
    }
}
