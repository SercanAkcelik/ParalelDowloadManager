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
        SizeChanged += (_, _) => ClampDetailsHeight();
        // Küçült → tepsi: pencere gizlenir (görev çubuğundan kalkar); simge tepside zaten hep görünür.
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
            {
                RestoreState = WindowState; // küçültmeden önceki durum (Normal/Maximized)
            }
            else if (TrayAvailable?.Invoke() == true)
            {
                Hide(); // simge tepside yoksa gizlenmez (uygulama kaybolmasın)
            }
        };
    }

    /// <summary>Küçültmeden önceki durum; tepsiden geri getirmede bu duruma dönülür.</summary>
    public WindowState RestoreState { get; private set; } = WindowState.Normal;

    /// <summary>Tepsi simgesi eklenmiş mi; yalnızca öyleyse küçültünce pencere gizlenir.</summary>
    public Func<bool>? TrayAvailable { get; set; }

    /// <summary>Pencere görünür ve küçültülmemiş mi (tepside/gizliyken bildirim gösterilir).</summary>
    public bool IsShownNormally => IsVisible && WindowState != WindowState.Minimized;

    /// <summary>Geçerli URL(ler) bırakıldı (UI iş parçacığı; modal açmadan, App sıraya alır).</summary>
    public event Action<IReadOnlyList<Uri>>? UrlsDropped;

    /// <summary>Pencere hiç gösterilmeden başlatma (<c>--minimized</c>): <c>Loaded</c> gelmeyeceği için Initialize elle çalışır.</summary>
    public void InitializeWithoutShowing()
    {
        new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        _viewModel.Initialize();
    }

    /// <summary>Tepsideyken sahipli diyalog görünmeyen sahibe bağlanmasın: göstermeden önce pencere geri getirilir.</summary>
    private void EnsureVisibleForDialog()
    {
        if (!IsShownNormally && Application.Current is App app)
        {
            app.BringToFront();
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = _viewModel.IsInteractive && Services.DropData.HasSupportedData(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!_viewModel.IsInteractive)
        {
            return;
        }

        var urls = Services.DropData.ExtractUrls(e.Data);
        if (urls.Count > 0)
        {
            UrlsDropped?.Invoke(urls); // diyalog sürükleyen uygulamayı bekletmesin: App ertelenmiş sıradan açar
        }
    }

    private void OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        _viewModel.SetSelection(Grid.SelectedItems.OfType<DownloadItemViewModel>());

    private const double MinListHeight = 160;
    private bool _detailsSized;

    /// <summary>Ayrıntı panelinin üst sınırı: liste için en az <see cref="MinListHeight"/> DIP kalır (panel kapalıyken sınır yok sayılır).</summary>
    private double MaxDetailsHeight() =>
        Math.Max(60, ListHost.ActualHeight + (DetailsExpander.IsExpanded ? DetailsScroll.ActualHeight : 0) - MinListHeight);

    private void ClampDetailsHeight()
    {
        if (DetailsExpander.IsExpanded)
        {
            DetailsScroll.Height = Math.Clamp(DetailsScroll.Height, 60, MaxDetailsHeight());
        }
    }

    /// <summary>İlk açılışta yükseklik pencerenin ~%40'ı (en çok 260); her açılışta liste payı korunur.</summary>
    private void OnDetailsExpanded(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (!_detailsSized)
            {
                _detailsSized = true;
                DetailsScroll.Height = Math.Min(260, ActualHeight * 0.4);
            }

            UpdateLayout();
            ClampDetailsHeight();
        }, System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>Yukarı sürükleme paneli büyütür; liste için en az 160 DIP kalır.</summary>
    private void OnSplitterDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e) =>
        DetailsScroll.Height = Math.Clamp(DetailsScroll.Height - e.VerticalChange, 60, MaxDetailsHeight());

    /// <summary>"Kuyruk bitince" öğeleri OneWay bağlı; tıklamada WPF'nin çevirdiği işareti bağdaki değere döndürür (komut yeni değeri yine yazar).</summary>
    private void OnCompletionActionClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.MenuItem { IsCheckable: true } item)
        {
            item.GetBindingExpression(System.Windows.Controls.MenuItem.IsCheckedProperty)?.UpdateTarget();
        }
    }

    /// <summary>Sağ tık: tıklanan satır seçili değilse önce tek seçim yapılır; seçiliyse çoklu seçim korunur.</summary>
    private void OnGridRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && FindRowObject(source) is { IsSelected: false } row)
        {
            Grid.SelectedItems.Clear();
            row.IsSelected = true;
        }
    }

    /// <summary>Fare tekeri tık başına ~3 satır (48 DIP) kaydırır (içteki kontroller olayı yutmasın).</summary>
    private void OnDetailsMouseWheel(object sender, MouseWheelEventArgs e)
    {
        DetailsScroll.ScrollToVerticalOffset(DetailsScroll.VerticalOffset - (e.Delta / 120.0 * 48));
        e.Handled = true;
    }

    /// <summary>"Diğer" menüsü: ContextMenu doğrudan açılır (yerleşim düğmenin altı).</summary>
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } target)
        {
            menu.PlacementTarget = target;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    /// <summary>"Zamanlayıcı…": Ayarlar penceresini Zamanlayıcı bölümünde açar.</summary>
    private void OnOpenScheduler(object sender, RoutedEventArgs e)
    {
        if (_viewModel.OpenSettingsCommand.CanExecute(null))
        {
            SettingsWindow.RequestedSection = "Zamanlayıcı";
            _viewModel.OpenSettingsCommand.Execute(null);
        }
    }

    /// <summary>Sağ tık menüsü "Ayrıntılar": ContextMenu görsel ağaçta olmadığından ElementName yerine code-behind.</summary>
    private void OnShowDetails(object sender, RoutedEventArgs e) => DetailsExpander.IsExpanded = true;

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindRow(source) && _viewModel.OpenFileCommand.CanExecute(null))
        {
            _viewModel.OpenFileCommand.Execute(null);
        }
    }

    private static bool FindRow(DependencyObject source) => FindRowObject(source) is not null;

    private static System.Windows.Controls.DataGridRow? FindRowObject(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.DataGridRow row)
            {
                return row;
            }

            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return null;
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

        if (_viewModel.HasRunningDownloads && !IsShownNormally && Application.Current is App app)
        {
            // Closing içinde Show() çağrılamaz: pencere sonraki turda görünür olarak yeniden kapatılır, onay o zaman sorulur.
            _ = Dispatcher.BeginInvoke(() =>
            {
                app.BringToFront();
                Close();
            });
            return;
        }

        if (_viewModel.HasRunningDownloads)
        {
            EnsureVisibleForDialog();
            if (MessageBox.Show(
                    this,
                    "İndirmeler sürüyor. Devam ettirilebilen indirmeler sonraki açılışta kaldığı yerden sürer; devam desteklemeyenler baştan başlar. Çıkılsın mı?",
                    "BoltFetch",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        _shuttingDown = true;
        try
        {
            if (!await _viewModel.ShutdownAsync())
            {
                EnsureVisibleForDialog();
                MessageBox.Show(
                    this, "Kapanış 15 saniyede tamamlanamadı; uygulama yine de kapatılıyor. Son kuyruk durumu tam kaydedilmemiş olabilir.",
                    "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            EnsureVisibleForDialog();
            MessageBox.Show(this, "Kapanışta hata: " + ex.Message, "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        _shutdownDone = true;
        // Eşzamanlı biten kapanışta await aynı çağrıda sürer; Close() OnClosing içinden çağrılamaz → ertele.
        _ = Dispatcher.BeginInvoke(Close);
    }
}
