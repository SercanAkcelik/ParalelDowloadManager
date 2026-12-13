using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

/// <summary>Odak çalmayan, sağ altta açılan küçük "indirme tamamlandı" penceresi.</summary>
public partial class CompletionWindow : Window
{
    private const double EdgeMargin = 12;

    private HwndSource? _source;
    private bool _moved;

    public CompletionWindow(CompletionViewModel viewModel)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height / 2; // uzun yol/uyarı pencereyi çalışma alanından büyütmesin
        DataContext = viewModel;
        Action close = Close;
        viewModel.CloseRequested += close;
        Closed += (_, _) => viewModel.CloseRequested -= close;
        SizeChanged += (_, _) => PlaceBottomRight();
        Loaded += (_, _) => PlaceBottomRight();
        SourceInitialized += (_, _) =>
        {
            _source = (HwndSource)PresentationSource.FromVisual(this)!;
            _source.AddHook(WndProc);
        };
        Closed += (_, _) => _source?.RemoveHook(WndProc);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    /// <summary>
    /// Modal diyalog (ShowDialog) iş parçacığındaki tüm pencereleri devre dışı bırakır; bu pencere tıklamaları yutmasın diye
    /// WM_ENABLE(0) alınca iletiden sonra yeniden etkinleştirilir. WPF diyalog kapanınca zaten etkin olanı tekrar etkinleştirir (zararsız).
    /// </summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (CompletionWindowGuard.ShouldReenable(msg, wParam))
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_source is { IsDisposed: false } src && !Win32.IsWindowEnabled(src.Handle))
                {
                    Win32.EnableWindow(src.Handle, true);
                }
            });
        }

        return IntPtr.Zero;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            _moved = true;
            DragMove();
        }
    }

    /// <summary>Çalışma alanının (görev çubuğu hariç) sağ altı; SystemParameters değerleri DPI'ye uygun DIP'tir.</summary>
    private void PlaceBottomRight()
    {
        if (_moved)
        {
            return; // kullanıcı taşıdıysa konumu koru
        }

        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - EdgeMargin;
        Top = area.Bottom - ActualHeight - EdgeMargin;
    }
}
