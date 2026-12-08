using System.IO;
using System.Windows;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Ipc;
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

    public AppSettings? ShowSettings(AppSettings current)
    {
        var vm = new SettingsViewModel(current, this, BrowserIntegration.CreateDefault());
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

    private static MessageBoxResult Show(string title, string message, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, title, buttons, image)
            : MessageBox.Show(message, title, buttons, image);
}
