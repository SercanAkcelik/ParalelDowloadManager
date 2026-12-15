using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using System.Windows.Threading;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Integration;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.Queue;
using BoltFetch.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>Tepsi bildirimi için indirme geçişi (iş kuralı değil; yalnız metin ve hedef öğe).</summary>
public sealed record DownloadNotice(Guid ItemId, bool IsError, string Title, string Text, DownloadItem? Item = null, TransferStats? Stats = null);

/// <summary>Ana pencere: indirme listesi, komutlar ve durum çubuğu. İş kuralı <see cref="DownloadManager"/>'dadır.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan UiTick = TimeSpan.FromMilliseconds(250);

    private readonly DownloadManager _manager;
    private readonly DownloadEngine _probeEngine = new();
    private readonly IChangeUrlDialogService _dialogs;
    private ChangeUrlViewModel? _changeUrlDialog;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<Guid, DownloadItemViewModel> _byId = [];
    private readonly SettingsStore _settingsStore;
    private AppSettings _settings;
    private readonly string? _settingsLoadWarning;
    private readonly IRunValueStore _runStore;

    /// <summary>Çift tıkla açılırken onay istenen (çalıştırılabilir/betik) uzantılar.</summary>
    private static readonly HashSet<string> ExecutableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msp", ".mst", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".scr", ".com",
        ".lnk", ".reg", ".hta", ".jar", ".cpl", ".msc", ".pif", ".appx", ".msix", ".appinstaller", ".application", ".gadget", ".inf", ".url", ".dll",
        ".iso", ".img", ".vhd", ".vhdx", ".chm", ".scf", ".ps1xml", ".psd1", ".ws", ".settingcontent-ms", ".library-ms", ".xll", ".appref-ms",
    };

    /// <summary>İş parçacığından gelen son ilerleme (kimlik başına yalnız en yeni değer tutulur).</summary>
    private readonly ConcurrentDictionary<Guid, BoltFetch.Telemetry.DownloadProgress> _latestProgress = new();

    private IReadOnlyList<DownloadItemViewModel> _selected = [];
    private bool _initialized;
    private readonly FfmpegSetupService _ffmpegSetup;
    private readonly YouTubeServices _youTube;

    public MainViewModel(
        DownloadManager manager, IChangeUrlDialogService dialogs, Dispatcher dispatcher, SettingsStore settingsStore, SettingsLoadResult settings,
        IRunValueStore runStore, QueueAutomationViewModel queueAutomation, FfmpegSetupService? ffmpegSetup = null, YouTubeServices? youTube = null)
    {
        _ffmpegSetup = ffmpegSetup ?? FfmpegSetupService.Default;
        _youTube = youTube ?? YouTubeServices.Default;
        _runStore = runStore;
        _manager = manager;
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        _settingsStore = settingsStore;
        _settings = settings.Settings;
        _settingsLoadWarning = settings.Warning;
        QueueAutomation = queueAutomation;
        QueueAutomation.CompletionActionChanged += SaveCompletionAction;
        _settings.ApplyTo(_manager);
        _timer = new DispatcherTimer(UiTick, DispatcherPriority.Background, OnTick, dispatcher) { IsEnabled = false };
    }

    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];

    // Faz 28.6: ana liste = arşivlenmemiş satırlar, Geçmiş = önceki oturumlardan kalan tamamlananlar (en yeni üstte, arama süzgeçli).
    // Görünümler tembel kurulur (yalnız arayüz kullanır); satırın Archived değeri çalışma anında değişmez.
    private ListCollectionView? _downloadsView;
    private ListCollectionView? _historyView;

    public ListCollectionView DownloadsView => _downloadsView ??= new ListCollectionView(Items)
    {
        Filter = static o => o is DownloadItemViewModel { Item.Archived: false },
    };

    public ListCollectionView HistoryView => _historyView ??= CreateHistoryView();

    private ListCollectionView CreateHistoryView()
    {
        var view = new ListCollectionView(Items)
        {
            Filter = o => o is DownloadItemViewModel { Item.Archived: true } row && MatchesHistorySearch(row),
        };
        view.SortDescriptions.Add(new System.ComponentModel.SortDescription("FinishedSortKey", System.ComponentModel.ListSortDirection.Descending));
        return view;
    }

    private bool MatchesHistorySearch(DownloadItemViewModel row)
    {
        var text = HistorySearch?.Trim();
        return string.IsNullOrEmpty(text)
            || row.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            || row.FolderText.Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    /// <summary>Üst çubuk geçişi: false = İndirmeler, true = Geçmiş.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDownloads))]
    private bool _showHistory;

    /// <summary>"İndirmeler" düğmesi (<see cref="ShowHistory"/>'nin tersi; RadioButton yalnız true yazar).</summary>
    public bool ShowDownloads
    {
        get => !ShowHistory;
        set
        {
            if (value)
            {
                ShowHistory = false;
            }
        }
    }

    [ObservableProperty]
    private string _historySearch = string.Empty;

    partial void OnHistorySearchChanged(string value) => _historyView?.Refresh();

    public QueueAutomationViewModel QueueAutomation { get; }

    /// <summary>Çağıran, ekleme sonrası satırı seçip görünür kılmak için kullanır.</summary>
    public event Action<DownloadItemViewModel>? ItemRevealRequested;

    /// <summary>Bir indirme tamamlandı/başarısız oldu (yalnız durum geçişinde; ilk yükleme, duraklatma ve kaldırma değil). UI iş parçacığı.</summary>
    public event Action<DownloadNotice>? NoticeRaised;

    /// <summary>Ayarlar uygulandı (kaydedildi): tepsi/pano izleme canlı güncellenir.</summary>
    public event Action<AppSettings>? SettingsApplied;

    /// <summary>Verilen öğeyi listede seçip görünür kılar (bildirim tıklaması).</summary>
    public void RevealItem(Guid id)
    {
        if (_byId.TryGetValue(id, out var row))
        {
            // Faz 25 "göster": kayıt Geçmiş'teyse arama süzgeci temizlenip Geçmiş'e, değilse İndirmeler'e geçilir.
            if (row.Item.Archived)
            {
                HistorySearch = string.Empty;
                ShowHistory = true;
            }
            else
            {
                ShowHistory = false;
            }

            ItemRevealRequested?.Invoke(row);
        }
    }

    /// <summary>Aynı URL kuyrukta zaten var mı (pano bildirimi tekrarını önler).</summary>
    public bool HasUrl(Uri url) =>
        Items.Any(r => string.Equals(r.Item.Url.AbsoluteUri, url.AbsoluteUri, StringComparison.Ordinal));

    /// <summary>
    /// "Windows ile başlat" Run değerini ayarla eşitler (kapalıyken yalnız varsa silinir). Hata metni ya da null.
    /// <paramref name="report"/> true ise hata kullanıcıya gösterilir.
    /// </summary>
    public string? SyncStartupRegistration(bool report)
    {
        var error = StartupRegistration.Apply(_runStore, _settings.StartWithWindows, Environment.ProcessPath);
        if (error is not null && report)
        {
            _dialogs.ShowMessage("Windows ile başlat", error);
        }

        return error;
    }

    [ObservableProperty]
    private string _totalSpeedText = "0 B/sn";

    [ObservableProperty]
    private string _countsText = "Aktif: 0 · Kuyrukta: 0";

    [ObservableProperty]
    private string _persistWarning = string.Empty;

    /// <summary>Seçili tek öğenin ayrıntı paneli; tek seçim yoksa null.</summary>
    [ObservableProperty]
    private ItemDetailsViewModel? _details;

    public string DetailsHint => _selected.Count switch
    {
        0 => "Ayrıntıları görmek için bir indirme seçin.",
        _ => "Ayrıntılar için tek bir indirme seçin.",
    };

    /// <summary>Durum çubuğundaki hızlı aç/kapa: küresel hız sınırı (değer Ayarlar'da).</summary>
    public bool GlobalLimitEnabled
    {
        get => _settings.GlobalSpeedLimitEnabled;
        set
        {
            if (value == _settings.GlobalSpeedLimitEnabled)
            {
                return;
            }

            if (value && _settings.GlobalSpeedLimitBytesPerSecond is not > 0)
            {
                _dialogs.ShowMessage("Küresel hız sınırı", "Önce Ayarlar penceresinde bir küresel hız sınırı değeri girin.");
                _dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(GlobalLimitEnabled))); // onay kutusunu geri al
                OpenSettings();
                return;
            }

            var next = _settings.Clone();
            next.GlobalSpeedLimitEnabled = value;
            ApplySettings(next);
        }
    }

    public string GlobalLimitText => _settings.GlobalSpeedLimitBytesPerSecond is > 0 and var bps
        ? $"Küresel hız sınırı ({Formatting.Bytes(bps)}/sn)"
        : "Küresel hız sınırı";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInteractive))]
    private bool _isClosing;

    public bool IsInteractive => !IsClosing;

    partial void OnIsClosingChanged(bool value) => RaiseCommandStates();

    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        foreach (var item in _manager.Items)
        {
            AddRow(item);
        }

        _manager.ItemChanged += OnItemChanged;
        _manager.ItemProgress += OnItemProgress;
        _manager.ItemRemoved += OnItemRemoved;
        _timer.Start();
        QueueAutomation.ApplyScheduleSettings(_settings);
        _manager.Start();
        UpdateStatusBar();
        RaiseCommandStates();
        if (_settingsLoadWarning is not null)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _dialogs.ShowMessage("Ayarlar", _settingsLoadWarning));
        }
    }

    /// <summary>Seçim değişince görünüm tarafından çağrılır (komut durumları yenilenir).</summary>
    public void SetSelection(IEnumerable<DownloadItemViewModel> selected)
    {
        _selected = [.. selected];
        UpdateDetails();
        RaiseCommandStates();
    }

    private void UpdateDetails()
    {
        OnPropertyChanged(nameof(DetailsHint));
        if (_selected is [var row])
        {
            if (Details is { } current && current.Item.Id == row.Id)
            {
                return;
            }

            Details?.Dispose();
            Details = new ItemDetailsViewModel(_manager, row, RunSuggestedActionAsync, () => IsInteractive);
            return;
        }

        Details?.Dispose();
        Details = null;
    }

    // ---- Olaylar (iş parçacığından bağımsız) ----

    private void OnItemChanged(DownloadItem item)
    {
        if (!item.IsActive)
        {
            _latestProgress.TryRemove(item.Id, out _);
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (_byId.TryGetValue(item.Id, out var row))
            {
                var previous = row.State;
                row.Update(item);
                TrackRun(item);
                NotifyOnTransition(row, previous);
            }
            else if (_manager.Get(item.Id) is not null)
            {
                AddRow(item);
            }

            RaiseCommandStates();
            UpdateStatusBar();
        });
    }

    /// <summary>Yalnız → Completed ve → Failed geçişleri bildirilir; yeni yüklenen (AddRow) terminal öğeler geçiş sayılmaz.</summary>
    private void NotifyOnTransition(DownloadItemViewModel row, DownloadState previous)
    {
        if (IsClosing || previous == row.State)
        {
            return;
        }

        if (row.State == DownloadState.Completed)
        {
            NoticeRaised?.Invoke(new DownloadNotice(row.Id, false, "İndirme tamamlandı", row.Name, row.Item, StatsFor(row.Item)));
            if (row.Item.ReplaceNote is { } note)
            {
                _dialogs.ShowMessage("Mevcut dosya değiştirilemedi", $"{row.Name}{Environment.NewLine}{Environment.NewLine}{note}");
            }
        }
        else if (row.State == DownloadState.Failed)
        {
            var info = row.Item.ErrorCode is { } code ? ErrorCatalog.Get(code, row.Item.HttpStatus).Message : "Bilinmeyen hata";
            NoticeRaised?.Invoke(new DownloadNotice(row.Id, true, "İndirme başarısız", $"{row.Name} — {info}"));
        }
    }

    private void OnItemProgress(ItemProgressEventArgs e) => _latestProgress[e.Id] = e.Progress;

    private void OnItemRemoved(Guid id)
    {
        _latestProgress.TryRemove(id, out _);
        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            _runs.Remove(id);
            if (_byId.Remove(id, out var row))
            {
                Items.Remove(row);
            }

            RaiseCommandStates();
            UpdateStatusBar();
        });
    }

    private void OnTick(object? sender, EventArgs e)
    {
        foreach (var id in _latestProgress.Keys)
        {
            if (_latestProgress.TryRemove(id, out var progress) && _byId.TryGetValue(id, out var row))
            {
                row.ApplyProgress(progress); // aktif olmayan öğede yok sayılır
            }
        }

        UpdateStatusBar();
        PersistWarning = _manager.LastPersistError is { } error ? "Kuyruk dosyası yazılamadı: " + error.Message : string.Empty;
    }

    private void AddRow(DownloadItem item)
    {
        var row = new DownloadItemViewModel(item);
        _byId[item.Id] = row;
        Items.Add(row);
        TrackRun(item);
    }

    /// <summary>Bu oturumda gözlenen "çalışıyor" (Starting/Downloading) aralıkları; kalıcı değil.</summary>
    private sealed class RunTracker
    {
        public long? RunStartTimestamp;
        public TimeSpan Total;
        public long StartBytes;
    }

    private readonly Dictionary<Guid, RunTracker> _runs = [];

    /// <summary>Durum geçişinde çalışma aralığını açar/kapatır (UI iş parçacığı). İlk gözlemde başlangıç bayt sayısı alınır.</summary>
    private void TrackRun(DownloadItem item)
    {
        var running = item.State is DownloadState.Starting or DownloadState.Downloading;
        if (!_runs.TryGetValue(item.Id, out var tracker))
        {
            if (!running)
            {
                return;
            }

            tracker = new RunTracker { StartBytes = item.PersistedBytes };
            _runs[item.Id] = tracker;
        }

        if (running && tracker.RunStartTimestamp is null)
        {
            tracker.RunStartTimestamp = Stopwatch.GetTimestamp();
        }
        else if (!running && tracker.RunStartTimestamp is { } started)
        {
            tracker.Total += Stopwatch.GetElapsedTime(started);
            tracker.RunStartTimestamp = null;
        }
    }

    private TransferStats? StatsFor(DownloadItem item) =>
        _runs.TryGetValue(item.Id, out var t) && t.Total > TimeSpan.Zero
            ? new TransferStats(t.Total, item.TotalBytes is { } total ? Math.Max(0, total - t.StartBytes) : null)
            : null;

    private void UpdateStatusBar()
    {
        double speed = 0;
        int active = 0, queued = 0;
        foreach (var row in Items)
        {
            if (row.Item.IsActive)
            {
                active++;
                speed += row.BytesPerSecond;
            }
            else if (row.State == DownloadState.Queued)
            {
                queued++;
            }
        }

        TotalSpeedText = Formatting.Speed(speed) is "—" ? "0 B/sn" : Formatting.Speed(speed);
        CountsText = $"Aktif: {active} · Kuyrukta: {queued}";
    }

    // ---- Komutlar ----

    private IEnumerable<DownloadItemViewModel> Selected => _selected;

    private void RaiseCommandStates()
    {
        AddUrlCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        PauseCommand.NotifyCanExecuteChanged();
        ChangeUrlCommand.NotifyCanExecuteChanged();
        EditCredentialsCommand.NotifyCanExecuteChanged();
        RemoveFromListCommand.NotifyCanExecuteChanged();
        DeleteWithFilesCommand.NotifyCanExecuteChanged();
        OpenFileCommand.NotifyCanExecuteChanged();
        ShowInFolderCommand.NotifyCanExecuteChanged();
        StartAllCommand.NotifyCanExecuteChanged();
        PauseAllCommand.NotifyCanExecuteChanged();
        OpenSettingsCommand.NotifyCanExecuteChanged();
        (Details?.ErrorActionCommand as IRelayCommand)?.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(IsInteractive))]
    private void AddUrl() => AddUrlCore(null);

    private void AddUrlCore(string? initialUrl, CaptureOptions? capture = null, Uri? captureOrigin = null)
    {
        if (_dialogs.ShowAddUrl(initialUrl, capture, captureOrigin) is not { Count: > 0 } requests)
        {
            return;
        }

        AddRequests(requests);
    }

    private static IReadOnlyList<KeyValuePair<string, string>> HeadersFor(CaptureOptions? capture) =>
        capture?.Referer is { } referer ? [new("Referer", referer.AbsoluteUri)] : [];

    /// <summary>YouTube öğesi tarayıcı oturumunu taşımaz: yt-dlp çerez/başlık kullanmaz, kuyruk dosyasına da yazılmaz.</summary>
    private static bool IsYouTube(Uri url) => MediaDetector.IsYouTubeUrl(url);

    /// <summary>Tek örnek IPC / <c>--add</c>: URL dolu Ekle penceresini açar (start=false). Tarayıcıdan geldiyse referer/cookie yalnız aynı köken (şema+host+port) için taşınır.</summary>
    public void OpenAddDialogFor(Uri url, CaptureOptions? capture = null) => AddUrlCore(url.AbsoluteUri, capture, url);

    /// <summary>Tarayıcıdan yakalanan indirme: küçük onay penceresi; İndir → ekle+başlat, Sonra indir → ekle (duraklatılmış), İptal → hiçbir şey.</summary>
    public void OpenCaptureConfirm(Uri url, CaptureOptions capture)
    {
        using var vm = CreateCaptureConfirmViewModel(url, capture);
        if (!_dialogs.ShowCaptureConfirm(vm))
        {
            return;
        }

        switch (vm.Outcome)
        {
            case CaptureOutcome.Add when vm.Result is { Count: > 0 } requests:
                AddRequests(requests);
                break;
            case CaptureOutcome.ShowExistingDownload when vm.ExistingItemId is { } id:
                ShowExistingDownload(id, vm.ResumeExisting);
                break;
            case CaptureOutcome.ShowExistingFile when vm.ExistingFilePath is { } path:
                ShowFileInExplorer(path);
                break;
        }
    }

    /// <summary>Yeni yakalama geldi: açık onay penceresi (varsa) İptal gibi kapanır. true = açık pencere vardı.</summary>
    public bool CancelOpenCaptureConfirm() => _dialogs.CancelCaptureConfirm();

    public CaptureConfirmViewModel CreateCaptureConfirmViewModel(Uri url, CaptureOptions capture) =>
        new(CreateAddUrlViewModel(url.AbsoluteUri, capture, url), capture, _manager, _settings, RememberDuplicateChoice);

    /// <summary>"Seçimimi hatırla": yalnız ilgili tercih güncellenir ve kaydedilir.</summary>
    private void RememberDuplicateChoice(DuplicateInListAction? inList, ExistingFileAction? existing)
    {
        var next = _settings.Clone();
        next.DuplicateInListAction = inList ?? next.DuplicateInListAction;
        next.ExistingFileAction = existing ?? next.ExistingFileAction;
        SaveSingleSetting(next);
    }

    /// <summary>Listede zaten olan indirmeyi seçer; <paramref name="resume"/> ise duraklatılmış/hatalı öğeyi devam ettirir (yeni öğe eklenmez).</summary>
    private void ShowExistingDownload(Guid id, bool resume)
    {
        if (_manager.Get(id) is not { } item)
        {
            return;
        }

        if (resume)
        {
            if (item.State == DownloadState.Paused)
            {
                _manager.Resume(id);
            }
            else if (item.State == DownloadState.Failed)
            {
                _manager.Retry(id);
            }
        }

        RevealItem(id);
    }

    private void ShowFileInExplorer(string path)
    {
        if (!File.Exists(path))
        {
            _dialogs.ShowMessage("Dosya bulunamadı", path);
            return;
        }

        try
        {
            // ArgumentList kullanılmaz: explorer "/select,\"yol\"" biçimini tek argüman olarak bekler.
            Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"", UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _dialogs.ShowMessage("Klasör açılamadı", ex.Message);
        }
    }

    /// <summary>Sürükle-bırak: birden çok URL, Ekle penceresinin çok satırlı alanında (start=false).</summary>
    public void OpenAddDialogFor(IReadOnlyList<Uri> urls) =>
        AddUrlCore(string.Join(Environment.NewLine, urls.Select(static u => u.AbsoluteUri)));

    /// <summary>Tek örnek IPC / <c>--add --start</c>: varsayılan ayarlarla Core ekleme yolundan ekler ve başlatır.</summary>
    public void AddAndStart(Uri url, CaptureOptions? capture = null)
    {
        var request = new AddDownloadRequest
        {
            Uri = url,
            FileName = _settings.CategorizeDownloads || IsYouTube(url) ? null : capture?.FileName,
            ApplyCategory = _settings.CategorizeDownloads,
            Headers = IsYouTube(url) ? [] : HeadersFor(capture),
            Cookie = IsYouTube(url) ? null : capture?.Cookie,
            TargetFolder = string.IsNullOrWhiteSpace(_settings.DefaultFolder) ? AddUrlViewModel.DefaultFolder() : _settings.DefaultFolder,
            StartImmediately = true,
            Connections = _settings.DefaultConnections,
            Proxy = _settings.CreateProxySettings(),
            UserAgent = _settings.UserAgent,
            HttpVersion = _settings.EffectiveHttpVersion,
            ComputeHash = _settings.ComputeHash,
            Media = IsYouTube(url) ? MediaKind.YouTube // en iyi kalite (varsayılan biçim seçicisi); uzantı ipucu yalnız YouTube adresiyle geçerli
                : capture?.Media == MediaKind.Hls || MediaDetector.IsHlsUrl(url) ? MediaKind.Hls
                : capture?.Media == MediaKind.Dash || MediaDetector.IsDashUrl(url) ? MediaKind.Dash : MediaKind.File, // en yüksek kalite (MaxHeight boş)
        };
        AddRequests([request]);
    }

    private void AddRequests(IReadOnlyList<AddDownloadRequest> requests)
    {
        var errors = new List<string>();
        DownloadItem? last = null;
        var existed = 0;
        var added = new List<DownloadItem>();
        foreach (var request in requests)
        {
            try
            {
                var item = _manager.Add(request, out var already);
                if (already)
                {
                    existed++;
                }

                last = item;
                added.Add(item);
            }
            catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException or IOException)
            {
                errors.Add($"{request.Uri}: {ex.Message}");
            }
        }

        // Satırlar yöneticinin ekleme sırasıyla hemen eklenir (ItemChanged sonradan Update ile birleşir).
        foreach (var item in added)
        {
            if (!_byId.ContainsKey(item.Id))
            {
                AddRow(item);
            }
        }

        if (last is not null && _byId.TryGetValue(last.Id, out var row))
        {
            ItemRevealRequested?.Invoke(row);
        }

        if (errors.Count > 0)
        {
            _dialogs.ShowMessage("Eklenemedi", string.Join(Environment.NewLine, errors));
        }

        if (existed > 0)
        {
            _dialogs.ShowMessage("Zaten listede", existed == 1
                ? "Bu URL aynı klasör için zaten listede; mevcut satır seçildi."
                : $"{existed} URL aynı klasör için zaten listede; yeniden eklenmedi.");
        }
    }

    public AddUrlViewModel CreateAddUrlViewModel(string? initialUrl = null, CaptureOptions? capture = null, Uri? captureOrigin = null) =>
        new(_probeEngine, _dialogs, _settings.Clone(), initialUrl, capture, captureOrigin, _youTube, MarkYouTubeNoticeShown);

    private static bool IsCredentialEditable(DownloadItem item) =>
        item.State is not (DownloadState.Starting or DownloadState.Downloading or DownloadState.Pausing);

    private bool CanEditCredentials() =>
        IsInteractive && _selected is [var row] && IsCredentialEditable(row.Item);

    [RelayCommand(CanExecute = nameof(CanEditCredentials))]
    private void EditCredentials()
    {
        if (_selected is [var row])
        {
            OpenCredentials(row.Id);
        }
    }

    private void OpenCredentials(Guid id)
    {
        if (_manager.Get(id) is not { } item || !IsCredentialEditable(item) || _manager.GetCredentials(id) is not { } summary)
        {
            return;
        }

        var dialog = new CredentialsViewModel(DownloadItemViewModel.GetName(item), summary,
            update => _manager.UpdateCredentials(id, update));
        if (_dialogs.ShowCredentials(dialog) && dialog.ResumeImmediately)
        {
            Restart(id);
        }
    }

    private bool CanChangeUrl() =>
        IsInteractive && _changeUrlDialog is null && _selected is [var row] && ChangeUrlViewModel.CanChange(row.Item);

    [RelayCommand(CanExecute = nameof(CanChangeUrl))]
    private void ChangeUrl()
    {
        if (_selected is [var row] && _manager.Get(row.Id) is { } item && ChangeUrlViewModel.CanChange(item))
        {
            OpenChangeUrl(item);
        }
    }

    /// <summary>Açık diyalog yakalama bekliyorsa istek ekleme kuyruğuna girmeden burada işlenir.</summary>
    public bool TryCaptureChangeUrl(Uri url, CaptureOptions? capture) =>
        _changeUrlDialog is { } dialog && _manager.Get(dialog.ItemId) is { } item
        && ChangeUrlViewModel.CanChange(item) && dialog.TryAcceptCapture(url, capture);

    public void OpenRefreshDialog(Uri url, CaptureOptions capture)
    {
        var candidates = _manager.Items
            .Where(item => ChangeUrlViewModel.CanChange(item)
                && ChangeUrlViewModel.MatchesCapture(DownloadItemViewModel.GetName(item), item.TotalBytes, url, capture, requireName: true))
            .Take(2)
            .ToArray();
        if (candidates is [var target])
        {
            RevealItem(target.Id);
            OpenChangeUrl(target, url, capture);
        }
        else
        {
            _dialogs.ShowMessage("Adresi değiştir", "Güncellenecek öğe bulunamadı. Tarayıcıdan yakalamak için ilgili öğede “Adresi değiştir…” penceresini açın.");
        }
    }

    private void OpenChangeUrl(DownloadItem item, Uri? capturedUrl = null, CaptureOptions? capture = null)
    {
        var dialog = new ChangeUrlViewModel(item, DownloadItemViewModel.GetName(item),
            (url, mode, credentials, token) => _manager.ChangeUrlAsync(item.Id, url, mode, credentials, token));
        if (capturedUrl is not null)
        {
            dialog.SetCapture(capturedUrl, capture);
        }

        _changeUrlDialog = dialog;
        ChangeUrlCommand.NotifyCanExecuteChanged();
        try
        {
            if (_dialogs.ShowChangeUrl(dialog) && dialog.IsApplied && dialog.ResumeImmediately)
            {
                _manager.Resume(item.Id);
            }
        }
        finally
        {
            dialog.StopCapture();
            _changeUrlDialog = null;
            ChangeUrlCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanStart() => IsInteractive && Selected.Any(static r => r.State is DownloadState.Paused or DownloadState.Failed);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        foreach (var row in Selected.ToList())
        {
            if (row.State == DownloadState.Failed)
            {
                _manager.Retry(row.Id);
            }
            else if (row.State == DownloadState.Paused)
            {
                _manager.Resume(row.Id);
            }
        }
    }

    private bool CanPause() => IsInteractive && Selected.Any(static r => r.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading);

    [RelayCommand(CanExecute = nameof(CanPause))]
    private async Task PauseAsync()
    {
        var needConfirm = new List<DownloadItemViewModel>();
        foreach (var row in Selected.Where(static r => r.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading).ToList())
        {
            if (await _manager.PauseAsync(row.Id) == PauseResult.RequiresConfirmation)
            {
                needConfirm.Add(row);
            }
        }

        if (needConfirm.Count > 0 && _dialogs.Confirm(
                "İlerleme kaybolacak",
                $"{needConfirm.Count} indirme için sunucu devam etmeyi desteklemiyor. Duraklatırsanız bu indirmeler baştan başlar. Yine de duraklatılsın mı?"))
        {
            foreach (var row in needConfirm)
            {
                await _manager.PauseAsync(row.Id, allowProgressLoss: true);
            }
        }
    }

    private bool CanStartAll() => IsInteractive && Items.Any(static r => r.State is DownloadState.Paused);

    [RelayCommand(CanExecute = nameof(CanStartAll))]
    private void StartAll() => _manager.ResumeAll();

    private bool CanPauseAll() => IsInteractive && Items.Any(static r => r.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading);

    [RelayCommand(CanExecute = nameof(CanPauseAll))]
    private async Task PauseAllAsync()
    {
        var needConfirm = await _manager.PauseAllAsync();
        if (needConfirm.Count > 0 && _dialogs.Confirm(
                "İlerleme kaybolacak",
                $"{needConfirm.Count} indirme için sunucu devam etmeyi desteklemiyor. Duraklatırsanız bu indirmeler baştan başlar. Yine de duraklatılsın mı?"))
        {
            foreach (var id in needConfirm)
            {
                await _manager.PauseAsync(id, allowProgressLoss: true);
            }
        }
    }

    private bool HasSelection() => IsInteractive && _selected.Count > 0;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RemoveFromListAsync()
    {
        foreach (var row in Selected.ToList())
        {
            await _manager.RemoveAsync(row.Id, deleteFiles: false);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteWithFilesAsync()
    {
        var rows = Selected.ToList();
        var message = rows.Count == 1
            ? $"\"{rows[0].Name}\" listeden kaldırılacak ve diskteki dosyası (ya da yarım kalan parçası) silinecek. Devam edilsin mi?"
            : $"{rows.Count} indirme listeden kaldırılacak ve diskteki dosyaları silinecek. Devam edilsin mi?";
        if (!_dialogs.Confirm("Dosyayla birlikte sil", message))
        {
            return;
        }

        var failed = new List<string>();
        var skipped = new List<string>();
        var reasons = new HashSet<string>();
        foreach (var row in rows)
        {
            var result = await _manager.RemoveWithResultAsync(row.Id, deleteFiles: true);
            failed.AddRange(result.FailedPaths);
            skipped.AddRange(result.SkippedPaths);
            if (result.SkippedReason is { } reason)
            {
                reasons.Add(reason);
            }
        }

        if (skipped.Count > 0)
        {
            _dialogs.ShowMessage(
                "Bazı dosyalar silinmedi",
                "Öğe listeden kaldırıldı ama şu dosyalara dokunulmadı:" + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine, skipped) + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, reasons));
        }

        if (failed.Count > 0)
        {
            _dialogs.ShowMessage(
                "Bazı dosyalar silinemedi",
                "Öğe listeden kaldırıldı ama şu dosyalar silinemedi (başka bir program kullanıyor olabilir); elle silebilirsiniz:"
                + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, failed));
        }
    }

    private DownloadItemViewModel? SingleCompletedWithFile()
    {
        if (IsInteractive && _selected is [var row] && row.State == DownloadState.Completed && row.Item.FinalPath is not null)
        {
            return row;
        }

        return null;
    }

    private bool CanOpen() => SingleCompletedWithFile() is not null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void OpenFile()
    {
        if (SingleCompletedWithFile()?.Item.FinalPath is not { } path)
        {
            return;
        }

        if (!File.Exists(path))
        {
            _dialogs.ShowMessage("Dosya bulunamadı", path);
            return;
        }

        if (ExecutableExtensions.Contains(Path.GetExtension(path))
            && !_dialogs.Confirm(
                "Çalıştırılabilir dosya",
                $"\"{Path.GetFileName(path)}\" bir program ya da betik olabilir; internetten indirilen dosyaları çalıştırmak güvenli olmayabilir. " +
                "Kaynağa güveniyorsanız devam edin. Yine de açılsın mı?"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _dialogs.ShowMessage("Dosya açılamadı", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void ShowInFolder()
    {
        if (SingleCompletedWithFile()?.Item.FinalPath is not { } path)
        {
            return;
        }

        if (!File.Exists(path))
        {
            _dialogs.ShowMessage("Dosya bulunamadı", path);
            return;
        }

        try
        {
            // ArgumentList kullanılmaz: explorer "/select,\"yol\"" biçimini tek argüman olarak bekler.
            Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"", UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _dialogs.ShowMessage("Klasör açılamadı", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(IsInteractive))]
    private void OpenSettings()
    {
        if (_dialogs.ShowSettings(_settings.Clone()) is { } edited)
        {
            ApplySettings(edited);
        }
    }

    /// <summary>Ayarları kaydeder ve çalışırken uygulanabilenleri yöneticiye verir.</summary>
    private void ApplySettings(AppSettings next)
    {
        try
        {
            _settings = _settingsStore.Save(next);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _settings = next.Clone().Normalize();
            _dialogs.ShowMessage("Ayarlar kaydedilemedi", "Ayarlar bu oturum için uygulandı ama dosyaya yazılamadı: " + ex.Message);
        }

        _settings.ApplyTo(_manager);
        QueueAutomation.ApplyScheduleSettings(_settings);
        OnPropertyChanged(nameof(GlobalLimitEnabled));
        OnPropertyChanged(nameof(GlobalLimitText));
        SyncStartupRegistration(report: true);
        SettingsApplied?.Invoke(_settings.Clone());
    }

    private void SaveCompletionAction(QueueCompletionAction value)
    {
        var next = _settings.Clone();
        next.OnQueueComplete = value;
        SaveSingleSetting(next);
    }

    /// <summary>"Bir daha gösterme" kutusu: yalnız bu ayarı kaydeder (diğer ayarlar ve Run değeri dokunulmaz).</summary>
    public void SetShowCompletionDialog(bool value)
    {
        if (_settings.ShowCompletionDialog == value)
        {
            return;
        }

        var next = _settings.Clone();
        next.ShowCompletionDialog = value;
        SaveSingleSetting(next);
        SettingsApplied?.Invoke(_settings.Clone());
    }

    /// <summary>YouTube kullanım şartları notu Ekle penceresinde gösterildi: bir daha gösterilmez (yalnız bu ayar kaydedilir).</summary>
    private void MarkYouTubeNoticeShown()
    {
        if (_settings.YouTubeNoticeShown)
        {
            return;
        }

        var next = _settings.Clone();
        next.YouTubeNoticeShown = true;
        SaveSingleSetting(next);
    }

    private void SaveSingleSetting(AppSettings next)
    {
        try
        {
            _settings = _settingsStore.Save(next);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _settings = next.Normalize();
            _dialogs.ShowMessage("Ayar kaydedilemedi", "Ayar bu oturum için uygulandı ama dosyaya yazılamadı: " + ex.Message);
        }
    }

    // ---- Hata eylemleri ----

    private Task RunSuggestedActionAsync(DownloadItemViewModel row)
    {
        if (IsClosing || row.Item.ErrorCode is not { } code)
        {
            return Task.CompletedTask;
        }

        var item = row.Item;
        switch (ErrorCatalog.Get(code, item.HttpStatus).Action)
        {
            case SuggestedAction.Retry or SuggestedAction.ResumeLater or SuggestedAction.FreeDiskSpace:
                Restart(item.Id);
                break;
            case SuggestedAction.RetryWithFewerConnections:
                _manager.SetConnections(item.Id, Math.Max(1, item.Connections / 2));
                Restart(item.Id);
                break;
            case SuggestedAction.RestartFromScratch:
                // Yalnız motorun gerçekten baştan başladığı kodlarda (yarım veri geçersiz/silindi).
                if (code is BoltFetchErrorCode.RemoteFileChanged or BoltFetchErrorCode.CorruptJournal or BoltFetchErrorCode.HashMismatch)
                {
                    Restart(item.Id);
                }
                else if (code is BoltFetchErrorCode.ResumeNotSafe)
                {
                    // Devam doğrulanamıyor: Retry aynı hatayı verir; kısmi veriyi atıp baştan başlat.
                    _manager.RestartFromScratch(item.Id);
                }
                else
                {
                    _dialogs.ShowMessage("Baştan indir", "Bu hata için otomatik baştan başlatma yok; öğeyi silip yeniden ekleyin.");
                }

                break;
            case SuggestedAction.ReenterCredentials:
                OpenCredentials(item.Id);
                break;
            case SuggestedAction.CheckSettings:
                OpenSettings();
                break;
            case SuggestedAction.ChooseOtherFolder or SuggestedAction.CheckUrl:
                AddUrlCore(item.Url.AbsoluteUri); // yeni klasör/adresle yeni öğe; eski öğe kullanıcıda kalır
                break;
            case SuggestedAction.InstallTool:
                return InstallFfmpegAndRetryAsync(item.Id);
            case SuggestedAction.InstallYtDlp:
                return InstallYtDlpAndRetryAsync(item.Id);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// "ffmpeg'i kur": onay diyaloğu ve indirme (<see cref="FfmpegSetupService"/>); onay yoksa ağ isteği yapılmaz. Kurulursa öğe yeniden denenir.
    /// </summary>
    private async Task InstallFfmpegAndRetryAsync(Guid id)
    {
        if (await _ffmpegSetup.InstallAsync(_dialogs) is not null && !IsClosing)
        {
            _settings.ApplyTo(_manager); // ayardaki yol ve kurulum klasörü sonraki başlatmada aranır
            Restart(id);
        }
    }

    /// <summary>"yt-dlp'yi kur": onay diyaloğu ve indirme (<see cref="YtDlpSetupService"/>); onay yoksa ağ isteği yapılmaz. Kurulursa öğe yeniden denenir.</summary>
    private async Task InstallYtDlpAndRetryAsync(Guid id)
    {
        if (await _youTube.YtDlpSetup.InstallAsync(_dialogs) is not null && !IsClosing)
        {
            _settings.ApplyTo(_manager);
            Restart(id);
        }
    }

    private void Restart(Guid id)
    {
        switch (_manager.Get(id)?.State)
        {
            case DownloadState.Failed:
                _manager.Retry(id);
                break;
            case DownloadState.Paused:
                _manager.Resume(id);
                break;
        }
    }

    // ---- Kapanış ----

    /// <summary>İndirme sürüyor mu (kapanışta sorulur).</summary>
    public bool HasRunningDownloads => Items.Any(static r => r.State is DownloadState.Starting or DownloadState.Downloading or DownloadState.Pausing);

    /// <summary>
    /// Yöneticiyi serbest bırakır: aktif indirmeler temiz duraklatılır (görev dönene kadar beklenir) ve kuyruk yazılır.
    /// Queued öğeler Queued kalır. 15 sn içinde bitmezse false döner (çağıran uyarıp yine de kapatır).
    /// </summary>
    public async Task<bool> ShutdownAsync()
    {
        IsClosing = true;
        _timer.Stop();
        QueueAutomation.Dispose();
        Details?.Dispose(); // bekleyen kaydırıcı/hız değişiklikleri yöneticiye iletilir (kapanıştan önce)
        _manager.ItemChanged -= OnItemChanged;
        _manager.ItemProgress -= OnItemProgress;
        _manager.ItemRemoved -= OnItemRemoved;
        var dispose = DisposeManagerAsync();
        var finished = await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(15)));
        if (finished == dispose)
        {
            await dispose; // hata varsa çağırana iletilir
            return true;
        }

        _ = dispose.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default); // gözlemlenmeyen hata süreci düşürmesin
        return false;
    }

    private async Task DisposeManagerAsync()
    {
        try
        {
            await QueueAutomation.PendingPause;
        }
        finally
        {
            await _manager.DisposeAsync();
        }
    }
}
