using System.Windows;
using System.Windows.Controls;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

public partial class CredentialsWindow : Window
{
    public CredentialsWindow(CredentialsViewModel viewModel)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        Width = Math.Min(540, SystemParameters.WorkArea.Width * 0.9);
        DataContext = viewModel;
        viewModel.Saved += () => DialogResult = true;
        Loaded += (_, _) => BasicUserBox.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is CredentialsViewModel viewModel)
        {
            viewModel.BasicPassword = ((PasswordBox)sender).Password;
        }
    }
}
