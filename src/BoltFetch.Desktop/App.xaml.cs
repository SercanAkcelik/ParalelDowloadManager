using System.Windows;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Queue;

namespace BoltFetch.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "BoltFetch — beklenmeyen hata", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        MainViewModel? viewModel = null;
        var dialogs = new WpfDialogService(() => viewModel!);
        viewModel = new MainViewModel(new DownloadManager(), dialogs, Dispatcher);
        var window = new MainWindow(viewModel);
        MainWindow = window;
        window.Show();
    }
}
