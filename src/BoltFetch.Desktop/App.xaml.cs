using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Integration;
using BoltFetch.Ipc;
using BoltFetch.Queue;
using BoltFetch.Settings;

namespace BoltFetch.Desktop;

public partial class App : Application
{
    // Süreç ömrü boyunca tutulur (GC/Dispose mutex'i bırakmasın).
    private static Mutex? s_singleInstanceMutex;

    private static readonly TimeSpan SecondInstanceRetryWindow = TimeSpan.FromSeconds(3);

    /// <summary>Bekleyen (henüz işlenmemiş) uzak istek üst sınırı; aşılınca yeni istek reddedilir.</summary>
    private const int MaxPendingRequests = 32;

    /// <summary>İşlenmeyi bekleyen Ekle isteği (komut satırı/pipe tek URL; sürükle-bırak ve pano çok/tek URL; start=false → Ekle penceresi).</summary>
    private sealed record PendingAdd(IReadOnlyList<Uri> Urls, bool Start, CaptureOptions? Capture = null);

    private readonly Queue<PendingAdd> _pending = new();
    private int _outstanding; // kabul edilmiş ama henüz işlenmemiş istekler (sunucu + UI iş parçacığı)
    private SingleInstancePipeServer? _server;
    private MainViewModel? _viewModel;
    private DispatcherTimer? _retryTimer;
    private bool _ready;
    private bool _shown; // ana pencere gösterildi (Loaded) ya da hiç gösterilmeyecek (tepsi): Ekle penceresi (Start=false) ancak bundan sonra açılır
    private bool _pumping;
    private TrayIcon? _tray;
    private CompletionWindow? _completionWindow;
    private PowerCountdownWindow? _powerCountdownWindow;
    private bool _showCompletionDialog = true;
    private ClipboardMonitor? _clipboard;
    private ThemeService? _themeService;
    private ContextMenu? _trayMenu;
    private MenuItem? _pauseAllItem;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "PDM — beklenmeyen hata", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        // Tarayıcı kaydı: mutex/pipe/SettingsStore'a (queue.json'a) dokunmadan iş yapıp çıkar.
        if (BrowserRegistration.TryParseCommand(e.Args, out var registerBrowser, out var silent))
        {
            Shutdown(RunBrowserRegistration(registerBrowser, silent));
            return;
        }

        // Tek örnek denetimi her şeyden önce: SettingsStore/DownloadManager kurulmadan, ikinci örnek queue.json'a dokunmaz.
        var request = CommandLineRequest.Parse(e.Args);
        if (request.Kind == CommandKind.Invalid)
        {
            MessageBox.Show(request.Error, "PDM", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }

        bool first;
        try
        {
            s_singleInstanceMutex = new Mutex(false, SingleInstancePipe.DefaultMutexName());
            first = s_singleInstanceMutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            first = true; // önceki sahip çökmüş; mutex artık bizde
        }
        catch (UnauthorizedAccessException ex)
        {
            // Aynı oturumda başka bir kullanıcı/süreç mutex'i kısıtlayıcı ACL ile oluşturmuş; devralma yok.
            MessageBox.Show(
                "Tek örnek kilidi açılamadı (başka bir program aynı adı kullanıyor olabilir): " + ex.Message,
                "PDM", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(5);
            return;
        }

        if (!first)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (request.Minimized)
            {
                Shutdown(0); // --minimized (ör. Windows ile başlat) ikinci örnekte: ilk örneğe hiçbir şey göndermez, öne almaz
                return;
            }

            _ = RunSecondInstanceAsync(request);
            return;
        }

        try
        {
            _server = new SingleInstancePipeServer(SingleInstancePipe.DefaultPipeName(), OnRemoteRequest);
            _server.Start();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                "Tek örnek kanalı açılamadı (başka bir program aynı adı kullanıyor olabilir): " + ex.Message,
                "PDM", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(5);
            return;
        }

        MainViewModel? viewModel = null;
        var dialogs = new WpfDialogService(() => viewModel!);
        var settingsStore = new SettingsStore();
        var settings = settingsStore.Load(); // bozuk dosya yedeklenir, varsayılanlar; hata Initialize'da gösterilir
        var themeService = new ThemeService(this, settingsStore.Path);
        _themeService = themeService;
        settings.Settings.Theme = themeService.RequestedTheme;
        var manager = new DownloadManager();
        var queueAutomation = new QueueAutomationViewModel(manager, settings.Settings, new DispatcherTimeProvider(Dispatcher),
            TimeZoneInfo.Local, action => Dispatcher.BeginInvoke(DispatcherPriority.Normal, action),
            new WindowsPowerActions(
                () => (MainWindow as MainWindow)?.RequestExit(CloseSource.QueueExit),
                message => Dispatcher.BeginInvoke(() => MessageBox.Show(message, "PDM", MessageBoxButton.OK, MessageBoxImage.Error))),
            new WindowsExecutionStateGuard(Dispatcher));
        viewModel = new MainViewModel(manager, dialogs, Dispatcher, settingsStore, settings, new RegistryRunValueStore(), queueAutomation);
        viewModel.SettingsApplied += edited =>
        {
            try
            {
                themeService.SaveAndApply(edited.Theme);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                dialogs.ShowMessage("Tema kaydedilemedi", "Tema bu oturum için uygulandı ama dosyaya yazılamadı: " + ex.Message);
            }
        };
        _viewModel = viewModel;
        var window = new MainWindow(viewModel);
        MainWindow = window;
        queueAutomation.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(QueueAutomationViewModel.RemainingSeconds))
            {
                UpdatePowerCountdownWindow(queueAutomation);
            }
        };
        // Start=true istekleri pencere çizilmeden işlenir (aşağıda); Loaded yalnız Ekle penceresi (Start=false) isteklerini serbest bırakır.
        window.Loaded += (_, _) =>
        {
            _ready = true;
            _shown = true;
            Pump();
        };
        window.UrlsDropped += urls => QueueLocalAdd(new PendingAdd(urls, false));
        if (request is { Kind: CommandKind.Add, Url: { } firstUrl })
        {
            Interlocked.Increment(ref _outstanding);
            _pending.Enqueue(new PendingAdd([firstUrl], request.Start));
        }

        SetUpTray(window, viewModel, settings.Settings);
        // Ayar açıksa Run değeri bu exe yoluyla eşitlenir (kapalıyken yalnız varsa silinir). Açılıştaki eşitleme hatası sessizce yutulur
        // (kullanıcıya yalnız ayar kaydında gösterilir).
        viewModel.SyncStartupRegistration(report: false);

        // Kuyruk yükleme ve Start=true istekleri pencere gösterilmeden önce çalışır (HTTP isteği ilk çizimi beklemez).
        var hiddenToTray = request.Minimized && _tray is { IsAdded: true };
        if (request.Minimized && !hiddenToTray)
        {
            window.WindowState = WindowState.Minimized; // simge yok: görev çubuğunda küçültülmüş kalır (kaybolmaz)
        }

        window.InitializeWithoutShowing();
        if (hiddenToTray)
        {
            window.ShowTrayHint();
        }

        _ready = true;
        _shown = hiddenToTray; // pencere hiç gösterilmeyecek: Loaded gelmez; diğer kiplerde Loaded sonrası Ekle penceresi açılır
        Pump();
        if (!hiddenToTray)
        {
            // Show() (pencere oluşturma + ilk çizim) Background önceliğiyle ertelenir: açılışta pipe'tan gelen ve Normal
            // önceliğiyle kuyruğa alınmış Enqueue çağrıları (Start=true → motor başlar) önce çalışır. Tepsi kipinde pencere hiç
            // gösterilmediği için istekler zaten beklemez.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_viewModel is { IsClosing: false })
                {
                    window.Show();
                    BrowserIntegration.QueueAutoRegistration(settings.Settings.AutoRegisterBrowser);
                }
            });
        }
        else
        {
            BrowserIntegration.QueueAutoRegistration(settings.Settings.AutoRegisterBrowser);
        }
    }

    /// <summary><c>--register-browser</c>/<c>--unregister-browser</c>: 0 başarı, 6 hata. <paramref name="silent"/> sonuç kutusunu gizler.</summary>
    private static int RunBrowserRegistration(bool register, bool silent)
    {
        var error = BrowserIntegration.CreateDefault().Run(register);
        if (!silent)
        {
            MessageBox.Show(
                error ?? (register ? "Tarayıcı entegrasyonu kaydedildi (Chrome, Edge ve Firefox)." : "Tarayıcı entegrasyonu kaldırıldı."),
                "PDM", MessageBoxButton.OK, error is null ? MessageBoxImage.Information : MessageBoxImage.Error);
        }

        return error is null ? 0 : 6;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel && MainWindow is MainWindow window)
        {
            window.EndSession();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _themeService?.Dispose();
        _viewModel?.QueueAutomation.Dispose();
        _retryTimer?.Stop();
        _clipboard?.Dispose();
        _tray?.Dispose(); // NIM_DELETE: hayalet simge kalmaz
        _tray = null;
        try
        {
            _server?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
            // kapanışta sunucu hatası önemsiz
        }

        base.OnExit(e);
    }

    private void UpdatePowerCountdownWindow(QueueAutomationViewModel viewModel)
    {
        if (viewModel.RemainingSeconds == 0)
        {
            _powerCountdownWindow?.Close();
            return;
        }

        if (_powerCountdownWindow is not null)
        {
            return;
        }

        try
        {
            var window = new PowerCountdownWindow { DataContext = viewModel };
            _powerCountdownWindow = window;
            window.Closed += (_, _) =>
            {
                _powerCountdownWindow = null;
                if (viewModel.RemainingSeconds > 0)
                {
                    viewModel.CancelCountdown();
                }
            };
            window.Show();
        }
        catch
        {
            _powerCountdownWindow = null;
            viewModel.CancelCountdown();
            throw;
        }
    }

    // ---- İkinci örnek ----

    private async Task RunSecondInstanceAsync(CommandLineRequest request)
    {
        var code = 4;
        try
        {
            var pipeName = SingleInstancePipe.DefaultPipeName();
            var deadline = DateTime.UtcNow + SecondInstanceRetryWindow;
            var result = PipeSendResult.NotListening;
            while (true)
            {
                result = await SingleInstancePipeClient.SendAsync(
                    pipeName, request, TimeSpan.FromMilliseconds(500), pid => Win32.AllowSetForegroundWindow(pid));
                if (result is PipeSendResult.Accepted or PipeSendResult.Rejected || DateTime.UtcNow >= deadline)
                {
                    break;
                }

                await Task.Delay(250); // ilk örnek henüz açılıyor/kapanıyor olabilir; asla devralınmaz
            }

            switch (result)
            {
                case PipeSendResult.Accepted:
                    code = 0;
                    break;
                case PipeSendResult.Rejected:
                    code = 3;
                    break;
                default:
                    MessageBox.Show(
                        "PDM çalışıyor görünüyor ama çalışan örneğe ulaşılamadı. Birkaç saniye sonra yeniden deneyin.",
                        "PDM", MessageBoxButton.OK, MessageBoxImage.Warning);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show("Çalışan örneğe ulaşılamadı: " + ex.Message, "PDM", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Shutdown(code);
    }

    // ---- İlk örnek: gelen istekler ----

    /// <summary>Sunucu iş parçacığından çağrılır: isteği UI iş parçacığına taşır.</summary>
    private bool OnRemoteRequest(CommandLineRequest request)
    {
        // IsClosing burada arka plan iş parçacığından kilitsiz okunur (yalnız erken red; en iyi çaba).
        // Asıl karar UI iş parçacığında Enqueue'da verilir.
        if (Dispatcher.HasShutdownStarted || _viewModel is { IsClosing: true })
        {
            return false;
        }

        // Üst sınır: işlenmemiş istek sayısı 32'yi aşarsa red.
        while (true)
        {
            var current = Volatile.Read(ref _outstanding);
            if (current >= MaxPendingRequests)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _outstanding, current + 1, current) == current)
            {
                break;
            }
        }

        Dispatcher.BeginInvoke(() => Enqueue(request));
        return true;
    }

    private void Enqueue(CommandLineRequest request)
    {
        if (_viewModel is not { IsClosing: false })
        {
            Interlocked.Decrement(ref _outstanding);
            return;
        }

        if (request is { Kind: CommandKind.Add, Url: { } url })
        {
            // Adres değiştirme yakalaması yalnız tarayıcı kaynaklı isteklerde (Capture != null); komut satırı --add bu yolu tüketemez.
            if (request.Capture is not null && _viewModel.TryCaptureChangeUrl(url, request.Capture))
            {
                Interlocked.Decrement(ref _outstanding);
                return;
            }

            var start = request.Start && request.Capture is null; // yakalamalar her zaman sorulur (uzantının start bayrağı yok sayılır)
            _pending.Enqueue(new PendingAdd([url], start, request.Capture)); // sayaç Pump'ta kuyruktan çıkarılınca düşer
            if (start)
            {
                Pump(); // indirme önce başlar; pencereyi Pump öne getirir
                if (_pending.Count > 0)
                {
                    BringToFront(); // bekleyen (diyalog açık) istek: pencere yine de öne gelsin
                }
            }
            else
            {
                BringToFront();
                Pump();
            }
        }
        else
        {
            BringToFront();
            Interlocked.Decrement(ref _outstanding);
        }
    }

    /// <summary>İstekleri sırayla işler; bir diyalog açıksa (ana pencere devre dışı) bekler ve yeniden dener.</summary>
    private void Pump()
    {
        if (!_ready || _pumping || _viewModel is null)
        {
            return;
        }

        _pumping = true;
        try
        {
            while (_pending.Count > 0)
            {
                if (_viewModel.IsClosing)
                {
                    Interlocked.Add(ref _outstanding, -_pending.Count);
                    _pending.Clear();
                    return;
                }

                if (IsMainWindowBlocked())
                {
                    ScheduleRetry();
                    return;
                }

                if (!_shown && !_pending.Peek().Start)
                {
                    return; // Ekle penceresi ana pencere gösterilene kadar bekler; Loaded Pump'ı yeniden çağırır
                }

                var request = _pending.Dequeue();
                Interlocked.Decrement(ref _outstanding);
                if (request.Urls.Count == 0)
                {
                    continue;
                }

                if (request.Capture is { Refresh: true } capture)
                {
                    BringToFront();
                    _viewModel.OpenRefreshDialog(request.Urls[0], capture);
                    continue;
                }

                if (request.Start)
                {
                    // Komut satırı --add --start (yakalama yok): önce indirme başlar, pencere ardından öne gelir (gösterim/çizim isteği geciktirmez).
                    foreach (var url in request.Urls)
                    {
                        _viewModel.AddAndStart(url, request.Capture);
                    }

                    BringToFront();
                    continue;
                }

                if (CaptureConfirmViewModel.Applies(request.Capture))
                {
                    BringToFront();
                    foreach (var url in request.Urls)
                    {
                        try
                        {
                            _viewModel.OpenCaptureConfirm(url, request.Capture!);
                        }
                        catch (Exception ex)
                        {
                            // Onay penceresi açılamazsa yakalama sessizce kaybolmasın; Ekle penceresine düş.
                            Trace.TraceError("PDM: onay penceresi açılamadı: " + ex);
                            _viewModel.OpenAddDialogFor(url, request.Capture);
                        }
                    }

                    continue;
                }

                BringToFront(); // gizliyse (tepside) pencere önce geri gelir; Ekle penceresi görünmeyen sahibe bağlanmaz
                if (request.Urls.Count == 1)
                {
                    _viewModel.OpenAddDialogFor(request.Urls[0], request.Capture);
                }
                else
                {
                    _viewModel.OpenAddDialogFor(request.Urls);
                }
            }
        }
        finally
        {
            _pumping = false;
        }
    }

    private bool IsMainWindowBlocked()
    {
        var handle = new WindowInteropHelper(MainWindow).Handle;
        return handle != IntPtr.Zero && !Win32.IsWindowEnabled(handle);
    }

    private void ScheduleRetry()
    {
        _retryTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
        {
            _retryTimer!.Stop();
            Pump();
        }, Dispatcher);
        _retryTimer.Start();
    }

    // ---- Tepsi, bildirim, pano ----

    private void SetUpTray(MainWindow window, MainViewModel viewModel, AppSettings settings)
    {
        var tray = new TrayIcon($"PDM — {viewModel.CountsText}");
        _tray = tray;
        window.Tray = tray;
        BuildTrayMenu(window, viewModel);
        tray.Selected += BringToFront;
        tray.ContextMenuRequested += OpenTrayMenu;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CountsText))
            {
                tray.SetTooltip($"PDM — {viewModel.CountsText}");
            }
        };

        // Tamamlanma/hata balonu yalnız pencere görünmüyorken (tepside/gizli ya da küçültülmüş); tıklanınca pencere gelir, öğe seçilir.
        viewModel.NoticeRaised += notice =>
        {
            if (!window.IsShownNormally)
            {
                tray.ShowBalloon(notice.Title, notice.Text, notice.IsError, () =>
                {
                    BringToFront();
                    viewModel.RevealItem(notice.ItemId);
                });
            }
        };

        // "İndirme tamamlandı" penceresi: ana pencere görünür olsa da açılır; yalnız başarılı bitişte, ayar açıkken ve
        // tam ekran/"Rahatsız etmeyin" yokken (o durumda balon yeterli).
        _showCompletionDialog = settings.ShowCompletionDialog;
        viewModel.SettingsApplied += applied => _showCompletionDialog = applied.ShowCompletionDialog;
        viewModel.NoticeRaised += notice =>
        {
            if (!notice.IsError && notice.Item is { } item && _showCompletionDialog && Win32.UserAcceptsNotifications())
            {
                ShowCompletion(item, notice.Stats, viewModel);
            }
        };

        var clipboard = new ClipboardMonitor(tray, viewModel.HasUrl, Dispatcher);
        _clipboard = clipboard;
        clipboard.UrlCopied += url =>
        {
            if (viewModel.IsClosing)
            {
                return;
            }

            tray.ShowBalloon(
                "Bağlantı kopyalandı — eklemek için tıklayın", url.AbsoluteUri, isError: false,
                () => QueueLocalAdd(new PendingAdd([url], false))); // mevcut bekleyen kuyruk/Pump yolu: modal açıksa beklenir
        };
        clipboard.SetEnabled(settings.MonitorClipboard);
        viewModel.SettingsApplied += applied => clipboard.SetEnabled(applied.MonitorClipboard);
    }

    /// <summary>Windows klasöründeki tam yollu explorer.exe (PATH aramasına bırakılmaz); yol tam nitelikli değilse açılmaz.</summary>
    private static void RevealInExplorer(string path)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!Path.IsPathFullyQualified(explorer))
        {
            throw new InvalidOperationException("Explorer konumu bulunamadı.");
        }

        // ArgumentList kullanılmaz: explorer "/select,\"yol\"" biçimini tek argüman olarak bekler.
        Process.Start(new ProcessStartInfo(explorer) { Arguments = $"/select,\"{path}\"", UseShellExecute = true });
    }

    private void ShowCompletion(DownloadItem item, TransferStats? stats, MainViewModel viewModel)
    {
        if (_completionWindow is { DataContext: CompletionViewModel open })
        {
            open.Add(item, stats); // tek pencere: yeni tamamlanma sıraya eklenir
            return;
        }

        var vm = new CompletionViewModel(
            File.Exists,
            path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }),
            RevealInExplorer,
            viewModel.SetShowCompletionDialog);
        if (!vm.Add(item, stats))
        {
            return;
        }

        var win = new CompletionWindow(vm);
        win.Closed += (_, _) => _completionWindow = null;
        _completionWindow = win;
        win.Show(); // ShowActivated=false: odak çalmaz
    }

    private void BuildTrayMenu(MainWindow window, MainViewModel viewModel)
    {
        var show = new MenuItem { Header = "PDM'yi aç", FontWeight = FontWeights.SemiBold };
        show.Click += (_, _) => BringToFront();

        var pauseAll = new MenuItem { Header = "Hepsini duraklat" };
        pauseAll.Click += (_, _) =>
        {
            // Modal bir diyalog açıkken ikinci diyalog açılmaz; onay gerekirse diyalog pencereyi kendisi geri getirir.
            if (IsMainWindowBlocked())
            {
                BringToFront();
            }
            else if (viewModel.PauseAllCommand.CanExecute(null))
            {
                viewModel.PauseAllCommand.Execute(null);
            }
        };
        _pauseAllItem = pauseAll;

        var exit = new MenuItem { Header = "Çık" };
        exit.Click += (_, _) =>
        {
            if (IsMainWindowBlocked())
            {
                BringToFront(); // açık diyalog önce kapatılsın
                return;
            }

            window.RequestExit(CloseSource.TrayExit);
        };

        _trayMenu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        _trayMenu.Items.Add(show);
        _trayMenu.Items.Add(pauseAll);
        _trayMenu.Items.Add(new Separator());
        _trayMenu.Items.Add(exit);
    }

    private void OpenTrayMenu()
    {
        if (_trayMenu is null || _tray is null || _pauseAllItem is null)
        {
            return;
        }

        _pauseAllItem.IsEnabled = _viewModel is { } vm && vm.PauseAllCommand.CanExecute(null);
        _trayMenu.IsOpen = false;
        _trayMenu.IsOpen = true;
        // Menü popup'ının kendi hwnd'si ön plana alınır (yoksa dışarı tıklayınca menü kapanmaz).
        if (PresentationSource.FromVisual(_trayMenu) is HwndSource source)
        {
            Win32.SetForegroundWindow(source.Handle);
        }
    }

    /// <summary>Sürükle-bırak ve pano balonu: istek ertelenir (kaynak uygulama bloklanmaz) ve bekleyen kuyruk/Pump yolundan geçer.</summary>
    private void QueueLocalAdd(PendingAdd add) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (_viewModel is not { IsClosing: false })
            {
                return;
            }

            Interlocked.Increment(ref _outstanding);
            _pending.Enqueue(add);
            BringToFront();
            Pump();
        });

    /// <summary>Tek geri getirme yolu: tepsi simgesi/menü, balon tıklaması, IPC ve diyalog öncesi. Gizliyse Show, küçültülmüşse Normal.</summary>
    internal void BringToFront()
    {
        if (MainWindow is not { } window)
        {
            return;
        }

        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = (window as MainWindow)?.RestoreState ?? WindowState.Normal; // önce Show: HWND gizliyken durum değişikliği uygulanmıyordu (pencere ikonik kalıyordu)
        }

        window.Activate();
        window.Topmost = true; // ön plan kısıtına takılırsa görev çubuğunda yanıp sönmek yerine öne çıkar
        window.Topmost = false;
        window.Focus();
    }
}
