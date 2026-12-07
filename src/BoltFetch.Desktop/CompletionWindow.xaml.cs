using System.Windows;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

/// <summary>Odak çalmayan, sağ altta açılan küçük "indirme tamamlandı" penceresi.</summary>
public partial class CompletionWindow : Window
{
    private const double EdgeMargin = 12;

    public CompletionWindow(CompletionViewModel viewModel)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height / 2; // uzun yol/uyarı pencereyi çalışma alanından büyütmesin
        DataContext = viewModel;
        viewModel.CloseRequested += Close;
        SizeChanged += (_, _) => PlaceBottomRight();
        Loaded += (_, _) => PlaceBottomRight();
    }

    /// <summary>Çalışma alanının (görev çubuğu hariç) sağ altı; SystemParameters değerleri DPI'ye uygun DIP'tir.</summary>
    private void PlaceBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - EdgeMargin;
        Top = area.Bottom - ActualHeight - EdgeMargin;
    }
}
