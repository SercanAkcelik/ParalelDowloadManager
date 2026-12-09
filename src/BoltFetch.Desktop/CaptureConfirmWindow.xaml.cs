using System.Windows;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

/// <summary>Tarayıcıdan yakalanan indirme için küçük onay penceresi (ad, boyut, klasör, gerekirse kalite).</summary>
public partial class CaptureConfirmWindow : Window
{
    public CaptureConfirmWindow(CaptureConfirmViewModel viewModel)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        DataContext = viewModel;
        viewModel.CloseRequested += accepted => DialogResult = accepted;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }
}
