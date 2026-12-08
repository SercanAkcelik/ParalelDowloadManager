using System.Globalization;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Media.Tools;
using BoltFetch.Models;
using BoltFetch.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>Ayarlar penceresi: çalışma kopyası üzerinde düzenler; doğrulama/kırpma Core'dadır (<see cref="AppSettings"/>).</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _original;
    private readonly IDialogService _dialogs;
    private readonly BrowserIntegration? _browser;
    private readonly FfmpegSetupService _ffmpegSetup;

    public SettingsViewModel(
        AppSettings current, IDialogService dialogs, BrowserIntegration? browser = null, FfmpegSetupService? ffmpegSetup = null)
    {
        _browser = browser;
        _ffmpegSetup = ffmpegSetup ?? FfmpegSetupService.Default;
        _ffmpegPath = current.FfmpegPath ?? string.Empty;
        _browserStatus = browser?.StatusText ?? string.Empty;
        _original = current.Clone();
        _dialogs = dialogs;
        Schedule = new ScheduleSettingsViewModel(current);
        _defaultFolder = current.DefaultFolder ?? string.Empty;
        _defaultConnections = current.DefaultConnections;
        _maxConcurrent = current.MaxConcurrentDownloads;
        _hostBudget = current.HostConnectionBudget;
        _globalLimitEnabled = current.GlobalSpeedLimitEnabled;
        if (current.GlobalSpeedLimitBytesPerSecond is { } bps)
        {
            if (bps >= 1024 * 1024 && bps % (1024 * 1024) == 0)
            {
                _globalLimitUnit = 1;
                _globalLimitValue = (bps / (1024 * 1024)).ToString(CultureInfo.CurrentCulture);
            }
            else
            {
                _globalLimitValue = Math.Max(1, bps / 1024).ToString(CultureInfo.CurrentCulture);
            }
        }
        else
        {
            _globalLimitValue = "1";
            _globalLimitUnit = 1;
        }

        _proxyModeIndex = (int)current.ProxyMode;
        _proxyAddress = current.ProxyAddress ?? string.Empty;
        _proxyUser = current.ProxyUser ?? string.Empty;
        _proxyPassword = current.ProxyPassword ?? string.Empty;
        _httpVersionIndex = current.HttpVersion switch
        {
            HttpVersionPreference.Http11 => 0,
            HttpVersionPreference.Http3 => 2,
            _ => 1,
        };
        _userAgent = current.UserAgent ?? string.Empty;
        _computeHash = current.ComputeHash;
        _monitorClipboard = current.MonitorClipboard;
        _startWithWindows = current.StartWithWindows;
        _showCompletionDialog = current.ShowCompletionDialog;
        _categorizeDownloads = current.CategorizeDownloads;
        Categories = [.. current.Categories.Select(static category => new CategoryRow
        {
            Name = category.Name,
            Extensions = category.Extensions.IsDefaultOrEmpty ? string.Empty : string.Join(", ", category.Extensions),
        })];
        CredentialsWarning = current.ProxyCredentialsUnavailable
            ? "Proxy kimlik bilgisi kaydedilemedi ya da okunamadı; gerekiyorsa yeniden girin."
            : null;
        if (current.HttpVersion == HttpVersionPreference.Http3 && !IsHttp3Available)
        {
            _httpVersionIndex = 1; // desteklenmeyen seçenek gösterilmez
        }
    }

    public bool IsHttp3Available { get; } = ConnectionFactory.IsHttp3Supported();

    public string Http3Tooltip => IsHttp3Available ? string.Empty : "HTTP/3 bu bilgisayarda kullanılamıyor (QUIC/MsQuic yok).";

    public string DefaultUserAgent => UserAgentPolicy.Default;

    public string? CredentialsWarning { get; }

    public ScheduleSettingsViewModel Schedule { get; }

    /// <summary>Kaydedilen ayarlar (<see cref="SaveCommand"/> sonrası).</summary>
    public AppSettings? Result { get; private set; }

    public event Action<bool>? CloseRequested;

    [ObservableProperty]
    private string _defaultFolder;

    [ObservableProperty]
    private int _defaultConnections;

    [ObservableProperty]
    private int _maxConcurrent;

    [ObservableProperty]
    private int _hostBudget;

    [ObservableProperty]
    private bool _globalLimitEnabled;

    [ObservableProperty]
    private string _globalLimitValue;

    [ObservableProperty]
    private int _globalLimitUnit = 1; // 0 = KB/sn, 1 = MB/sn

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManualProxy))]
    private int _proxyModeIndex;

    [ObservableProperty]
    private string _proxyAddress;

    [ObservableProperty]
    private string _proxyUser;

    [ObservableProperty]
    private string _proxyPassword;

    [ObservableProperty]
    private int _httpVersionIndex;

    [ObservableProperty]
    private string _userAgent;

    [ObservableProperty]
    private bool _computeHash;

    [ObservableProperty]
    private bool _monitorClipboard;

    [ObservableProperty]
    private bool _startWithWindows;

    [ObservableProperty]
    private bool _showCompletionDialog;

    [ObservableProperty]
    private bool _categorizeDownloads;

    public IReadOnlyList<CategoryRow> Categories { get; }

    public sealed class CategoryRow
    {
        public required string Name { get; set; }

        public required string Extensions { get; set; }
    }

    /// <summary>Tarayıcı entegrasyonu durumu (Kaydet/Kaldır anında uygulanır; ayarlar dosyasına yazılmaz).</summary>
    [ObservableProperty]
    private string _browserStatus;

    public bool HasBrowserIntegration => _browser is not null;

    [RelayCommand]
    private void RegisterBrowser() => RunBrowser(register: true);

    [RelayCommand]
    private void UnregisterBrowser() => RunBrowser(register: false);

    private void RunBrowser(bool register)
    {
        if (_browser is null)
        {
            return;
        }

        var error = _browser.Run(register);
        BrowserStatus = _browser.StatusText;
        if (error is not null)
        {
            _dialogs.ShowMessage("Tarayıcı entegrasyonu", error);
        }
    }

    [ObservableProperty]
    private string? _errorText;

    /// <summary>ffmpeg.exe tam yolu (isteğe bağlı; boşsa kurulum klasörü ve PATH aranır).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FfmpegStatus))]
    private string _ffmpegPath;

    /// <summary>
    /// Şu an kullanılacak ffmpeg: bulunan yol ya da "bulunamadı". Yalnız dosya varlığına bakar; ffmpeg çalıştırılmaz.
    /// </summary>
    public string FfmpegStatus => FfmpegLocator.Find(string.IsNullOrWhiteSpace(FfmpegPath) ? null : FfmpegPath.Trim().Trim('"')) is { } found
        ? "Bulundu: " + found
        : "Bulunamadı (ses ve görüntü ayrı akışlardaysa birleştirilemez).";

    [RelayCommand]
    private void BrowseFfmpeg()
    {
        if (_dialogs.PickFile("ffmpeg.exe dosyasını seçin", "ffmpeg|ffmpeg.exe", FfmpegPath) is { } path)
        {
            FfmpegPath = path;
        }
    }

    /// <summary>Onay diyaloğu → indirme (ilerleme penceresi) → kurulum klasörüne yerleştirme. Onaysız ağ isteği yok.</summary>
    [RelayCommand]
    private async Task InstallFfmpegAsync()
    {
        if (await _ffmpegSetup.InstallAsync(_dialogs) is not null)
        {
            OnPropertyChanged(nameof(FfmpegStatus));
        }
    }

    public bool IsManualProxy => ProxyModeIndex == (int)ProxyMode.Manual;

    [RelayCommand]
    private void BrowseFolder()
    {
        if (_dialogs.PickFolder(DefaultFolder) is { } folder)
        {
            DefaultFolder = folder;
        }
    }

    [RelayCommand]
    private void Save()
    {
        var draft = _original.Clone();
        if (Schedule.ApplyTo(draft) is { } scheduleError)
        {
            ErrorText = scheduleError;
            return;
        }

        draft.DefaultFolder = DefaultFolder;
        draft.DefaultConnections = DefaultConnections;
        draft.MaxConcurrentDownloads = MaxConcurrent;
        draft.HostConnectionBudget = HostBudget;
        draft.GlobalSpeedLimitEnabled = GlobalLimitEnabled;
        draft.GlobalSpeedLimitBytesPerSecond = _original.GlobalSpeedLimitBytesPerSecond;
        if (double.TryParse(GlobalLimitValue, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) && number > 0 && number <= 1_000_000)
        {
            draft.GlobalSpeedLimitBytesPerSecond = (long)Math.Max(1, number * (GlobalLimitUnit == 1 ? 1024 * 1024 : 1024));
        }
        else if (GlobalLimitEnabled)
        {
            ErrorText = "Küresel hız sınırı için pozitif bir sayı girin.";
            return;
        }

        draft.ProxyMode = (ProxyMode)ProxyModeIndex;
        draft.ProxyAddress = ProxyAddress;
        draft.ProxyUser = ProxyUser;
        draft.ProxyPassword = ProxyPassword;
        draft.HttpVersion = HttpVersionIndex switch
        {
            0 => HttpVersionPreference.Http11,
            2 => HttpVersionPreference.Http3,
            _ => HttpVersionPreference.Http2,
        };
        draft.UserAgent = UserAgent;
        draft.FfmpegPath = FfmpegPath;
        draft.ComputeHash = ComputeHash;
        draft.MonitorClipboard = MonitorClipboard;
        draft.StartWithWindows = StartWithWindows;
        draft.ShowCompletionDialog = ShowCompletionDialog;
        draft.CategorizeDownloads = CategorizeDownloads;
        draft.Categories =
        [
            .. Categories.Select(static row => new DownloadCategory(row.Name,
                [.. row.Extensions.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)])),
        ];

        if (draft.Validate() is { Count: > 0 } errors)
        {
            ErrorText = string.Join(Environment.NewLine, errors);
            return;
        }

        ErrorText = null;
        Result = draft.Normalize();
        CloseRequested?.Invoke(true);
    }
}
