using System.Windows;
using System.Windows.Controls;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

public partial class SettingsWindow : Window
{
    public static string? RequestedSection { get; set; }

    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        MaxHeight = SystemParameters.WorkArea.Height;
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width * 0.9));
        DataContext = viewModel;
        ProxyPasswordBox.Password = viewModel.ProxyPassword; // PasswordBox bağlanamaz: ilk değer elle verilir
        viewModel.CloseRequested += accepted => DialogResult = accepted;

        if (RequestedSection is { } requestedSection)
        {
            RequestedSection = null;
            foreach (TabItem section in Sections.Items)
            {
                if (section.Visibility == Visibility.Visible && Equals(section.Header, requestedSection))
                {
                    Sections.SelectedItem = section;
                    break;
                }
            }
        }
    }

    private void OnProxyPasswordChanged(object sender, RoutedEventArgs e) => _viewModel.ProxyPassword = ProxyPasswordBox.Password;
}
