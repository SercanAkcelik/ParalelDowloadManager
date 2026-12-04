using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _shutdownDone;
    private bool _shuttingDown;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(1100, work.Width * 0.9);
        Height = Math.Min(620, work.Height * 0.9);
        InitializeComponent();
        DataContext = viewModel;
        viewModel.ItemRevealRequested += row =>
        {
            Grid.SelectedItems.Clear();
            Grid.SelectedItem = row;
            Grid.ScrollIntoView(row);
        };
        Loaded += (_, _) => _viewModel.Initialize();
    }

    private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        _viewModel.SetSelection(Grid.SelectedItems.OfType<DownloadItemViewModel>());

    /// <summary>Ayrıntı panelinin yüksekliği: yukarı sürükleme büyütür; liste için en az 120 DIP kalır.</summary>
    private void OnSplitterDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        var maxHeight = Math.Max(60, ActualHeight - 260);
        DetailsScroll.Height = Math.Clamp(DetailsScroll.Height - e.VerticalChange, 60, maxHeight);
    }

    /// <summary>Fare tekeri tık başına ~3 satır (48 DIP) kaydırır (içteki kontroller olayı yutmasın).</summary>
    private void OnDetailsMouseWheel(object sender, MouseWheelEventArgs e)
    {
        DetailsScroll.ScrollToVerticalOffset(DetailsScroll.VerticalOffset - (e.Delta / 120.0 * 48));
        e.Handled = true;
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindRow(source) && _viewModel.OpenFileCommand.CanExecute(null))
        {
            _viewModel.OpenFileCommand.Execute(null);
        }
    }

    private static bool FindRow(DependencyObject source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.DataGridRow)
            {
                return true;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && _viewModel.RemoveFromListCommand.CanExecute(null))
        {
            _viewModel.RemoveFromListCommand.Execute(null);
            e.Handled = true;
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_shutdownDone)
        {
            return;
        }

        e.Cancel = true; // kapanış asenkron biter; UI donmaz
        if (_shuttingDown)
        {
            return;
        }

        if (_viewModel.HasRunningDownloads
            && MessageBox.Show(
                this,
                "İndirmeler sürüyor. Devam ettirilebilen indirmeler sonraki açılışta kaldığı yerden sürer; devam desteklemeyenler baştan başlar. Çıkılsın mı?",
                "BoltFetch",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _shuttingDown = true;
        try
        {
            if (!await _viewModel.ShutdownAsync())
            {
                MessageBox.Show(
                    this, "Kapanış 15 saniyede tamamlanamadı; uygulama yine de kapatılıyor. Son kuyruk durumu tam kaydedilmemiş olabilir.",
                    "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show(this, "Kapanışta hata: " + ex.Message, "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _shutdownDone = true;
        // Eşzamanlı biten kapanışta await aynı çağrıda sürer; Close() OnClosing içinden çağrılamaz → ertele.
        _ = Dispatcher.BeginInvoke(Close);
    }
}
