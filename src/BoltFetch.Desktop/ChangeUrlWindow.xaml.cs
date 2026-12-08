using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Integration;

namespace BoltFetch.Desktop;

public partial class ChangeUrlWindow : Window
{
    private readonly ChangeUrlViewModel _viewModel;

    public ChangeUrlWindow(ChangeUrlViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
        if (viewModel.NewUrl.Length == 0)
        {
            try
            {
                if (Clipboard.ContainsText() && ClipboardUrlFilter.TryGetUrl(Clipboard.GetText(), out var url))
                {
                    viewModel.NewUrl = url.AbsoluteUri;
                }
            }
            catch (ExternalException)
            {
                // Pano başka bir süreç tarafından kullanılıyor olabilir.
            }
        }

        Loaded += (_, _) =>
        {
            NewUrlBox.Focus();
            NewUrlBox.SelectAll();
        };
    }

    private void OnDone(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => CancelOrClose();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelOrClose();
        }
    }

    private void CancelOrClose()
    {
        if (_viewModel.IsBusy)
        {
            _viewModel.CancelOperation();
        }
        else
        {
            Close();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
            _viewModel.CancelOperation();
        }
    }
}
