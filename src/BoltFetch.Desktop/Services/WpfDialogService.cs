using System.IO;
using System.Windows;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Ipc;
using BoltFetch.Media.Tools;
using BoltFetch.Queue;
using BoltFetch.Settings;
using Microsoft.Win32;

namespace BoltFetch.Desktop.Services;

/// <summary>WPF iletişim kutuları ve pencereleri.</summary>
public sealed class WpfDialogService(Func<MainViewModel> mainViewModel) : IChangeUrlDialogService
{
    /// <summary>Sahip ana pencere; tepsideyse (gizli/küçültülmüş) diyalogdan önce geri getirilir.</summary>
    private static Window? Owner
    {
        get
        {
            if (Application.Current is App { MainWindow: MainWindow { IsShownNormally: false } } app)
            {
                app.BringToFront();
            }

            return Application.Current?.MainWindow;
        }
    }

    public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl = null) => ShowAddUrl(initialUrl, null, null);

    public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl, CaptureOptions? capture, Uri? captureOrigin)
    {
        using var vm = mainViewModel().CreateAddUrlViewModel(initialUrl, capture, captureOrigin);
        var window = new AddUrlWindow(vm) { Owner = Owner };
        return window.ShowDialog() == true ? vm.Result : null;
    }

    private readonly SingleDialogSlot _captureConfirmSlot = new();

    /// <summary>
    /// Faz 28.5: ekranda en çok bir onay penceresi. Yeni istek gelince açık duran eski pencere İptal'e basılmış gibi kapanır
    /// (o çağrı false döner: dosya inmez, listeye eklenmez); "aynı indirme / dosya var" seçenekleri aynı pencerenin parçasıdır.
    /// </summary>
    public bool CancelCaptureConfirm() => _captureConfirmSlot.CancelCurrent();

    public bool ShowCaptureConfirm(CaptureConfirmViewModel viewModel)
    {
        var window = new CaptureConfirmWindow(viewModel) { Owner = Owner };
        using var slot = _captureConfirmSlot.Enter(() =>
        {
            try
            {
                window.DialogResult = false;
            }
            catch (InvalidOperationException)
            {
                window.Close(); // modal döngü henüz başlamadıysa
            }
        });
        return window.ShowDialog() == true;
    }

    public AppSettings? ShowSettings(AppSettings current)
    {
        var vm = new SettingsViewModel(current, this, BrowserIntegration.CreateDefault(), FfmpegSetupService.Default, YouTubeServices.Default);
        var window = new SettingsWindow(vm) { Owner = Owner };
        return window.ShowDialog() == true ? vm.Result : null;
    }

    public bool ShowChangeUrl(ChangeUrlViewModel viewModel) =>
        new ChangeUrlWindow(viewModel) { Owner = Owner }.ShowDialog() == true;

    public bool ShowCredentials(CredentialsViewModel viewModel) =>
        new CredentialsWindow(viewModel) { Owner = Owner }.ShowDialog() == true;

    public bool Confirm(string title, string message) =>
        Show(title, message, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    public void ShowMessage(string title, string message) =>
        Show(title, message, MessageBoxButton.OK, MessageBoxImage.Information);

    public string? PickFolder(string? initial)
    {
        var dialog = new OpenFolderDialog { Title = "Hedef klasörü seçin" };
        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }

        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public string? PickFile(string title, string filter, string? initialFile = null)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        if (!string.IsNullOrWhiteSpace(initialFile) && File.Exists(initialFile))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(initialFile);
            dialog.FileName = Path.GetFileName(initialFile);
        }

        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public bool ConfirmToolInstall(ToolInstallInfo info) => info.Name == "yt-dlp"
        ? Show("yt-dlp kurulumu", YtDlpSetupService.BuildConsentMessage(info), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes
        : Show("ffmpeg kurulumu", FfmpegSetupService.BuildConsentMessage(info), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void ShowToolInstallProgress(ToolInstallViewModel viewModel) =>
        new ToolInstallWindow(viewModel) { Owner = Owner }.ShowDialog();

    private static MessageBoxResult Show(string title, string message, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, title, buttons, image)
            : MessageBox.Show(message, title, buttons, image);
}
