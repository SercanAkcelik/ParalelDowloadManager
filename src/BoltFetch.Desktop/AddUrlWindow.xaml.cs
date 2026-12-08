using System.Windows;
using System.Windows.Controls;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

public partial class AddUrlWindow : Window
{
    public AddUrlWindow(AddUrlViewModel viewModel)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        Width = Math.Min(640, SystemParameters.WorkArea.Width * 0.9);
        DataContext = viewModel;
        viewModel.CloseRequested += accepted => DialogResult = accepted;
        Loaded += (_, _) => UrlBox.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is AddUrlViewModel viewModel)
        {
            viewModel.BasicPassword = ((PasswordBox)sender).Password;
        }
    }
}
