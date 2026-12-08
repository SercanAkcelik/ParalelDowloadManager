using BoltFetch.Desktop.ViewModels;
using BoltFetch.Ipc;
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

    bool ShowCredentials(CredentialsViewModel viewModel) => false;

    /// <summary>Ayarlar penceresini açar; kaydedilirse yeni ayarlar, iptalde null.</summary>
    AppSettings? ShowSettings(AppSettings current);

    bool Confirm(string title, string message);

    void ShowMessage(string title, string message);

    /// <summary>Klasör seçici; iptalde null.</summary>
    string? PickFolder(string? initial);
}
