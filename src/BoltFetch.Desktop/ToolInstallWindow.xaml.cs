using System.ComponentModel;
using System.Windows;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

/// <summary>ffmpeg kurulumu ilerleme penceresi; kapatma/İptal kurulumu iptal eder, kurulum bitince pencere kendiliğinden kapanır.</summary>
public partial class ToolInstallWindow : Window
{
    private readonly ToolInstallViewModel _viewModel;

    public ToolInstallWindow(ToolInstallViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += () => Dispatcher.BeginInvoke(Close);
        Loaded += (_, _) =>
        {
            if (viewModel.IsFinished)
            {
                Close(); // kurulum pencere açılmadan bitti
            }
        };
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_viewModel.IsFinished)
        {
            e.Cancel = true; // kullanıcı kapatırsa kurulum iptal edilir; pencere görev bitince kapanır
            _viewModel.CancelCommand.Execute(null);
        }
    }
}
