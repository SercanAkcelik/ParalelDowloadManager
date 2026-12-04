using System.Windows;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        MaxHeight = SystemParameters.WorkArea.Height;
        Width = Math.Min(620, SystemParameters.WorkArea.Width * 0.9);
        DataContext = viewModel;
        ProxyPasswordBox.Password = viewModel.ProxyPassword; // PasswordBox bağlanamaz: ilk değer elle verilir
        viewModel.CloseRequested += accepted => DialogResult = accepted;
    }

    private void OnProxyPasswordChanged(object sender, RoutedEventArgs e) => _viewModel.ProxyPassword = ProxyPasswordBox.Password;
}
