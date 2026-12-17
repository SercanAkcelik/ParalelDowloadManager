using System.Globalization;
using System.IO;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Media.Tools;
using BoltFetch.Media.YtDlp;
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
    private readonly YouTubeServices _youTube;

    public SettingsViewModel(
        AppSettings current, IDialogService dialogs, BrowserIntegration? browser = null, FfmpegSetupService? ffmpegSetup = null,
        YouTubeServices? youTube = null)
    {
        _browser = browser;
        _ffmpegSetup = ffmpegSetup ?? FfmpegSetupService.Default;
        _youTube = youTube ?? YouTubeServices.Default;
        _ffmpegPath = current.FfmpegPath ?? string.Empty;
        _ytDlpPath = current.YtDlpPath ?? string.Empty;
        _browserStatus = browser?.StatusText ?? string.Empty;
        _original = current.Clone();
        _dialogs = dialogs;
        Schedule = new ScheduleSettingsViewModel(current);
        _defaultFolder = current.DefaultFolder ?? string.Empty;
        _theme = current.Theme;
        _duplicateInListAction = current.DuplicateInListAction;
        _existingFileAction = current.ExistingFileAction;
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
                _globalLimitUnit = 0; // alan varsayılanı MB/sn; KB değeri MB birimiyle gösterilip kaydedilince 1024 katına çıkıyordu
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
        _closeToTray = current.CloseToTray;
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
    private AppTheme _theme;

    [ObservableProperty]
    private DuplicateInListAction _duplicateInListAction;

    [ObservableProperty]
    private ExistingFileAction _existingFileAction;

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
    private bool _closeToTray;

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

    /// <summary>Tarayıcı entegrasyonu durumu (Kaydet/Kaldır anında uygulanır).</summary>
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

        var error = _browser.RunFromSettings(register);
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

    /// <summary>yt-dlp.exe tam yolu (isteğe bağlı; boşsa kurulum klasörü ve PATH aranır).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YtDlpStatus))]
    private string _ytDlpPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(YtDlpStatus))]
    private string? _ytDlpVersionNote;

    /// <summary>
    /// Şu an kullanılacak yt-dlp: bulunan yol ya da "bulunamadı" (+ varsa denetlenen sürüm notu). Yalnız dosya varlığına bakar;
    /// yt-dlp yalnız kullanıcı "Sürümü denetle"ye basınca çalıştırılır.
    /// </summary>
    public string YtDlpStatus => (_youTube.FindYtDlp(string.IsNullOrWhiteSpace(YtDlpPath) ? null : YtDlpPath.Trim().Trim('"')) is { } found
        ? "Bulundu: " + found
        : "Bulunamadı (YouTube indirmek için gerekli).") + (YtDlpVersionNote is null ? string.Empty : Environment.NewLine + YtDlpVersionNote);

    [RelayCommand]
    private void BrowseYtDlp()
    {
        if (_dialogs.PickFile("yt-dlp.exe dosyasını seçin", "yt-dlp|yt-dlp.exe", YtDlpPath) is { } path)
        {
            YtDlpPath = path;
        }
    }

    /// <summary>Bulunan yt-dlp'nin <c>--version</c> çıktısını okur (kullanıcı eylemi); 60 günden eskiyse uyarır.</summary>
    [RelayCommand]
    private async Task CheckYtDlpVersionAsync()
    {
        if (_youTube.FindYtDlp(string.IsNullOrWhiteSpace(YtDlpPath) ? null : YtDlpPath.Trim().Trim('"')) is not { } path)
        {
            YtDlpVersionNote = null;
            return;
        }

        string? version;
        try
        {
            version = await YtDlpLocator.GetVersionAsync(path, _youTube.VersionRunner).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            version = null;
        }

        YtDlpVersionNote = version is null
            ? "Sürüm okunamadı."
            : YtDlpLocator.IsStale(version)
                ? $"Sürüm {version} — 60 günden eski; YouTube sık değiştiği için güncellemeniz önerilir."
                : $"Sürüm {version}";
    }

    /// <summary>Onay diyaloğu → indirme (ilerleme penceresi) → kurulum klasörüne yerleştirme. Onaysız ağ isteği yok.</summary>
    [RelayCommand]
    private async Task InstallYtDlpAsync()
    {
        if (await _youTube.YtDlpSetup.InstallAsync(_dialogs) is { } installed)
        {
            AdoptInstalledYtDlp(installed);
        }
    }

    /// <summary>Yeni sürümü aynı onay akışıyla indirip değiştirir.</summary>
    [RelayCommand]
    private async Task UpdateYtDlpAsync()
    {
        if (await _youTube.YtDlpSetup.UpdateAsync(_dialogs) is { } installed)
        {
            AdoptInstalledYtDlp(installed);
            await CheckYtDlpVersionAsync().ConfigureAwait(true);
        }
    }

    private void AdoptInstalledYtDlp(string installed)
    {
        // Elle seçilmiş başka bir dosya varsa kurulan kopya yok sayılırdı: ayar kurulan dosyaya çevrilir.
        if (!string.IsNullOrWhiteSpace(YtDlpPath) && !string.Equals(YtDlpPath.Trim().Trim('"'), installed, StringComparison.OrdinalIgnoreCase))
        {
            YtDlpPath = installed;
        }

        YtDlpVersionNote = null;
        OnPropertyChanged(nameof(YtDlpStatus));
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
        draft.Theme = Theme;
        draft.DuplicateInListAction = DuplicateInListAction;
        draft.ExistingFileAction = ExistingFileAction;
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
        draft.YtDlpPath = YtDlpPath;
        draft.ComputeHash = ComputeHash;
        draft.MonitorClipboard = MonitorClipboard;
        draft.StartWithWindows = StartWithWindows;
        draft.CloseToTray = CloseToTray;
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

public enum CloseSource { Window, TrayExit, SessionEnding, QueueExit }

public enum CloseAction { Hide, ConfirmExit, Exit }

public static class CloseToTrayPolicy
{
    public static (CloseAction Action, bool ShowHint) Decide(
        CloseSource source, bool closeToTray, bool trayAvailable, bool hintShown) => source switch
    {
        CloseSource.Window when closeToTray && trayAvailable => (CloseAction.Hide, !hintShown),
        CloseSource.SessionEnding or CloseSource.QueueExit => (CloseAction.Exit, false),
        _ => (CloseAction.ConfirmExit, false),
    };
}

#if WINDOWS
// Ayar kopyaları sonraki kayıtlarda ipucunu geri almasın diye canlı ayar burada güncellenir.
public sealed partial class MainViewModel
{
    internal bool CloseToTray => _settings.CloseToTray;

    internal bool TrayHintShown => _settings.TrayHintShown;

    internal void MarkTrayHintShown()
    {
        _settings.TrayHintShown = true;
        try
        {
            _settings = _settingsStore.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("PDM: Tepsi ipucu kaydedilemedi: " + ex.Message);
        }
    }
}
#endif
