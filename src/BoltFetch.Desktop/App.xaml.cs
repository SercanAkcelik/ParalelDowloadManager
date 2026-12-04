using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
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

    private readonly Queue<CommandLineRequest> _pending = new();
    private int _outstanding; // kabul edilmiş ama henüz işlenmemiş istekler (sunucu + UI iş parçacığı)
    private SingleInstancePipeServer? _server;
    private MainViewModel? _viewModel;
    private DispatcherTimer? _retryTimer;
    private bool _ready;
    private bool _pumping;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(args.Exception.Message, "BoltFetch — beklenmeyen hata", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        // Tek örnek denetimi her şeyden önce: SettingsStore/DownloadManager kurulmadan, ikinci örnek queue.json'a dokunmaz.
        var request = CommandLineRequest.Parse(e.Args);
        if (request.Kind == CommandKind.Invalid)
        {
            MessageBox.Show(request.Error, "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(5);
            return;
        }

        if (!first)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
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
                "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(5);
            return;
        }

        MainViewModel? viewModel = null;
        var dialogs = new WpfDialogService(() => viewModel!);
        var settingsStore = new SettingsStore();
        var settings = settingsStore.Load(); // bozuk dosya yedeklenir, varsayılanlar; hata Initialize'da gösterilir
        viewModel = new MainViewModel(new DownloadManager(), dialogs, Dispatcher, settingsStore, settings);
        _viewModel = viewModel;
        var window = new MainWindow(viewModel);
        MainWindow = window;
        // Initialize (Loaded'da) tamamlandıktan sonra çalışır: bekleyen ve ilk argümandan gelen istekler işlenir.
        window.Loaded += (_, _) =>
        {
            _ready = true;
            Pump();
        };
        if (request.Kind == CommandKind.Add)
        {
            Interlocked.Increment(ref _outstanding);
            _pending.Enqueue(request);
        }

        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _retryTimer?.Stop();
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
                        "BoltFetch çalışıyor görünüyor ama çalışan örneğe ulaşılamadı. Birkaç saniye sonra yeniden deneyin.",
                        "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show("Çalışan örneğe ulaşılamadı: " + ex.Message, "BoltFetch", MessageBoxButton.OK, MessageBoxImage.Warning);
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

        BringToFront();
        if (request.Kind == CommandKind.Add)
        {
            _pending.Enqueue(request); // sayaç Pump'ta kuyruktan çıkarılınca düşer
            Pump();
        }
        else
        {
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

                var request = _pending.Dequeue();
                Interlocked.Decrement(ref _outstanding);
                if (request.Url is null)
                {
                    continue;
                }

                BringToFront();
                if (request.Start)
                {
                    _viewModel.AddAndStart(request.Url);
                }
                else
                {
                    _viewModel.OpenAddDialogFor(request.Url);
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

    private void BringToFront()
    {
        if (MainWindow is not { } window)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Show();
        window.Activate();
        window.Topmost = true; // ön plan kısıtına takılırsa görev çubuğunda yanıp sönmek yerine öne çıkar
        window.Topmost = false;
        window.Focus();
    }
}
