using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using BoltFetch.Desktop.Services;
using BoltFetch.Media;
using BoltFetch.Queue;
using BoltFetch.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>
/// Seçili tek öğenin ayrıntı paneli. Salt okunur bilgiler satırın (<see cref="DownloadItemViewModel"/>) olaylarından yenilenir;
/// bağlantı kaydırıcısı ve hız sınırı kullanıcı düzenlemesini debounce ederek <see cref="DownloadManager"/>'a iletir.
/// Hiçbir iş kuralı içermez: eşleme <see cref="ErrorCatalog"/>, kalıcılık/uygulama yöneticidedir.
/// </summary>
public sealed partial class ItemDetailsViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan ConnectionsDebounce = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SpeedDebounce = TimeSpan.FromMilliseconds(500);

    private readonly DownloadManager _manager;
    private readonly DownloadItemViewModel _row;
    private readonly Func<DownloadItemViewModel, Task> _runAction;
    private readonly Func<bool> _isInteractive;
    private readonly DispatcherTimer _connectionsTimer;
    private readonly DispatcherTimer _speedTimer;
    private bool _syncing;
    private bool _disposed;

    private int _requestedConnections;
    private bool _speedEnabled;
    private string _speedValue = string.Empty;
    private int _speedUnit; // 0 = KB/sn, 1 = MB/sn

    public ItemDetailsViewModel(
        DownloadManager manager, DownloadItemViewModel row, Func<DownloadItemViewModel, Task> runAction, Func<bool> isInteractive)
    {
        _manager = manager;
        _row = row;
        _runAction = runAction;
        _isInteractive = isInteractive;
        _connectionsTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = ConnectionsDebounce };
        _connectionsTimer.Tick += (_, _) => ApplyConnections();
        _speedTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = SpeedDebounce };
        _speedTimer.Tick += (_, _) => ApplySpeed();
        SyncEditableFromItem();
        _row.PropertyChanged += OnRowChanged;
        ErrorActionCommand = new AsyncRelayCommand(RunErrorActionAsync, CanRunErrorAction);
    }

    public DownloadItem Item => _row.Item;

    public string Name => _row.Name;

    public ICommand ErrorActionCommand { get; }

    // ---- akış rozeti (satırdan; medya türü öğe oluşturulunca sabittir) ----

    public bool IsStream => _row.IsStream;

    public string StreamBadge => _row.StreamBadge;

    public string StreamBadgeTooltip => _row.StreamBadgeTooltip;

    // ---- kaynak / nihai URL, doğrulayıcı ----

    public string SourceUrl => Item.Url.AbsoluteUri; // kopyalanabilir: kaçışlar çözülmez

    public string FinalUrlText => Item.FinalUrl?.AbsoluteUri ?? "— (indirme başlayınca belirlenir)";

    public string ValidatorText => Formatting.Validator(Item.ValidatorKind);

    public string CanResumeText => Formatting.YesNo(Item.CanResume);

    // ---- bağlantılar ----

    public bool CanEditLimits => Item.State is not (DownloadState.Completed or DownloadState.Cancelled);

    public int RequestedConnections
    {
        get => _requestedConnections;
        set
        {
            value = Math.Clamp(value, 1, 32);
            if (_requestedConnections == value)
            {
                return;
            }

            _requestedConnections = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ConnectionsSummary));
            if (!_syncing)
            {
                _connectionsTimer.Stop();
                _connectionsTimer.Start();
            }
        }
    }

    public string ConnectionsSummary
    {
        get
        {
            var granted = Item.GrantedConnections is { } g ? g.ToString(CultureInfo.CurrentCulture) : "—";
            var active = Item.IsActive ? (_row.Progress?.ActiveConnections ?? 0).ToString(CultureInfo.CurrentCulture) : "—";
            return $"İstenen: {_requestedConnections} · Verilen: {granted} · Aktif: {active}";
        }
    }

    /// <summary>Aktif bağlantı verilenden fazla: düşürme sürmekte olan istekleri kesmez.</summary>
    public bool ShowExcessConnectionsHint =>
        Item.IsActive && Item.GrantedConnections is { } granted && (_row.Progress?.ActiveConnections ?? 0) > granted;

    public string ConnectionsHint =>
        "İstenen: kaydırıcıdaki değer. Verilen: host bütçesi nedeniyle düşük olabilir (aynı sunucuya giden indirmelerin toplam bağlantısı bütçeyi aşmaz). " +
        "Aktif: şu an veri çeken bağlantı sayısı.";

    // ---- hız sınırı ----

    public bool SpeedLimitEnabled
    {
        get => _speedEnabled;
        set
        {
            if (_speedEnabled == value)
            {
                return;
            }

            _speedEnabled = value;
            OnPropertyChanged();
            QueueSpeedApply();
        }
    }

    public string SpeedLimitValue
    {
        get => _speedValue;
        set
        {
            if (_speedValue == value)
            {
                return;
            }

            _speedValue = value;
            OnPropertyChanged();
            QueueSpeedApply();
        }
    }

    public int SpeedLimitUnit
    {
        get => _speedUnit;
        set
        {
            if (_speedUnit == value)
            {
                return;
            }

            _speedUnit = value;
            OnPropertyChanged();
            QueueSpeedApply();
        }
    }

    [ObservableProperty]
    private string? _speedError;

    private void QueueSpeedApply()
    {
        if (_syncing)
        {
            return;
        }

        _speedTimer.Stop();
        _speedTimer.Start();
    }

    // ---- sayaçlar ----

    public IReadOnlyList<SegmentSnapshot> SegmentMap
    {
        get
        {
            if (_row.Progress is { SegmentMap.Count: > 0 } progress)
            {
                return progress.SegmentMap;
            }

            // Canlı harita yok (tamamlandı/duraklatıldı/yeniden açıldı): bilinen boyuttan tek şerit.
            if (Item.TotalBytes is > 0 and var total)
            {
                var done = Item.State == DownloadState.Completed ? total : Math.Min(Item.PersistedBytes, total);
                var state = Item.State switch
                {
                    DownloadState.Completed => SegmentSnapshotState.Completed,
                    DownloadState.Failed => SegmentSnapshotState.Failed,
                    _ => SegmentSnapshotState.Pending,
                };
                return [new SegmentSnapshot(0, total, done, state)];
            }

            return [];
        }
    }

    public string SegmentCaption => _row.Item.Media == MediaKind.YouTube
        ? "YouTube videosu (yt-dlp): parça bilgisi yok; ilerleme yt-dlp çıktısından alınır."
        : _row.Item.Media != MediaKind.File && _row.Progress is { } hls
        ? $"{(_row.Item.Media == MediaKind.Dash ? "DASH" : "HLS")} akışı: {hls.Segments.Total} parça, {hls.Segments.Completed} tamamlandı, {hls.Segments.Pending} bekliyor."
        : _row.Progress is { SegmentMap.Count: > 0 } p
        ? $"{p.Segments.Total} segment: {p.Segments.Completed} tamamlandı, {p.Segments.Active} aktif, {p.Segments.Pending} bekliyor" +
          (p.Segments.Failed > 0 ? $", {p.Segments.Failed} başarısız" : string.Empty) +
          (p.Segments.Total > p.SegmentMap.Count ? $" (şerit {p.SegmentMap.Count} gruba birleştirildi)" : string.Empty)
        : "Canlı segment bilgisi yok (indirme sürerken görünür); şerit toplam ilerlemeyi gösterir.";

    public string CountersText => _row.Progress is { } p
        ? $"Yeniden deneme: {p.Retries} · Durma (stall): {p.Stalls} · 429: {p.RateLimits}"
        : "Yeniden deneme / durma / 429: — (indirme sürerken görünür)";

    // ---- hash ----

    public string ExpectedHashText => Item.ExpectedHash is { Length: > 0 } h ? h : "— (girilmedi)";

    public string ResultHashText => Item.Hash is { Length: > 0 } h ? h : "—";

    public string HashStatusText
    {
        get
        {
            if (Item.ExpectedHash is null)
            {
                return Item.Hash is null ? "Hesaplanmadı" : "Hesaplandı (karşılaştırılacak beklenen değer yok)";
            }

            if (Item.State == DownloadState.Completed && Item.Hash is not null)
            {
                return "Eşleşti";
            }

            if (Item.ErrorCode == BoltFetchErrorCode.HashMismatch)
            {
                return "Eşleşmedi";
            }

            return "Tamamlanınca doğrulanır";
        }
    }

    // ---- hata ----

    public bool HasError => Item.ErrorCode is not null && Item.State is DownloadState.Failed or DownloadState.Paused;

    private ErrorInfo? Info => Item.ErrorCode is { } code ? ErrorCatalog.Get(code, Item.HttpStatus) : null;

    public string ErrorMessage => Info?.Message ?? string.Empty;

    public string? ErrorDetail => Info?.Detail;

    public string RawErrorText => Item.ErrorMessage ?? string.Empty;

    public string ActionLabel => Info is { Action: not SuggestedAction.None } info ? info.ActionLabel : string.Empty;

    public bool HasAction => HasError && Info is { Action: not SuggestedAction.None } info && MainViewModel.IsActionSupported(info.Action);

    private bool CanRunErrorAction() => _isInteractive() && HasAction;

    private Task RunErrorActionAsync() => _runAction(_row);

    // ---- yenileme ----

    private static readonly string[] LiveNames =
    [
        nameof(Item), nameof(Name), nameof(FinalUrlText), nameof(ValidatorText), nameof(CanResumeText), nameof(CanEditLimits),
        nameof(ConnectionsSummary), nameof(ShowExcessConnectionsHint), nameof(SegmentMap), nameof(SegmentCaption), nameof(CountersText), nameof(ExpectedHashText),
        nameof(ResultHashText), nameof(HashStatusText), nameof(HasError), nameof(ErrorMessage), nameof(ErrorDetail), nameof(RawErrorText),
        nameof(ActionLabel), nameof(HasAction), nameof(SourceUrl),
    ];

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.PropertyName == nameof(DownloadItemViewModel.Progress))
        {
            OnPropertyChanged(nameof(SegmentMap));
            OnPropertyChanged(nameof(SegmentCaption));
            OnPropertyChanged(nameof(CountersText));
            OnPropertyChanged(nameof(ConnectionsSummary));
            OnPropertyChanged(nameof(ShowExcessConnectionsHint));
            return;
        }

        if (!string.IsNullOrEmpty(e.PropertyName))
        {
            return; // satırın diğer hız/yüzde değişimleri panelle ilgisiz
        }

        // Durum değişimi (ItemChanged): kullanıcı düzenlemesi sürmüyorsa düzenlenebilir alanlar öğeyle eşitlenir.
        if (!_connectionsTimer.IsEnabled && !_speedTimer.IsEnabled)
        {
            SyncEditableFromItem();
        }

        foreach (var name in LiveNames)
        {
            OnPropertyChanged(name);
        }

        (ErrorActionCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
    }

    /// <summary>Bağlantı/hız alanlarını öğenin değerlerine çeker (kullanıcı düzenlemesi tetiklenmez).</summary>
    private void SyncEditableFromItem()
    {
        _syncing = true;
        try
        {
            RequestedConnections = Math.Clamp(Item.Connections, 1, 32);
            if (Item.MaxBytesPerSecond is { } bps)
            {
                SpeedLimitEnabled = true;
                if (bps >= 1024 * 1024 && bps % (1024 * 1024) == 0)
                {
                    SpeedLimitUnit = 1;
                    SpeedLimitValue = (bps / (1024 * 1024)).ToString(CultureInfo.CurrentCulture);
                }
                else
                {
                    SpeedLimitUnit = 0;
                    SpeedLimitValue = Math.Max(1, bps / 1024).ToString(CultureInfo.CurrentCulture);
                }
            }
            else
            {
                SpeedLimitEnabled = false;
                if (_speedValue.Length == 0)
                {
                    SpeedLimitValue = "1024";
                    SpeedLimitUnit = 0;
                }
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ApplyConnections()
    {
        _connectionsTimer.Stop();
        try
        {
            _manager.SetConnections(_row.Id, _requestedConnections);
        }
        catch (ObjectDisposedException)
        {
            // kapanış sürüyor
        }
    }

    private void ApplySpeed()
    {
        _speedTimer.Stop();
        long? limit = null;
        if (_speedEnabled)
        {
            if (!double.TryParse(_speedValue, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) || number <= 0 || number > 1_000_000)
            {
                SpeedError = "Pozitif bir sayı girin.";
                return;
            }

            limit = (long)Math.Max(1, number * (_speedUnit == 1 ? 1024 * 1024 : 1024));
        }

        SpeedError = null;
        try
        {
            _manager.SetMaxSpeed(_row.Id, limit);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or ArgumentOutOfRangeException)
        {
            SpeedError = "Uygulanamadı: " + ex.Message;
        }
    }

    /// <summary>Bekleyen düzenlemeler hemen uygulanır (seçim değişirken/kapanırken kaybolmasın).</summary>
    public void FlushPending()
    {
        if (_connectionsTimer.IsEnabled)
        {
            ApplyConnections();
        }

        if (_speedTimer.IsEnabled)
        {
            ApplySpeed();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushPending();
        _disposed = true;
        _connectionsTimer.Stop();
        _speedTimer.Stop();
        _row.PropertyChanged -= OnRowChanged;
    }
}
