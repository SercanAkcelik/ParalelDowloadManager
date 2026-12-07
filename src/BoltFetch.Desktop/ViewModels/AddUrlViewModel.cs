using System.IO;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Security;
using BoltFetch.Settings;
using BoltFetch.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>"URL ekle" penceresi: URL(ler), hedef klasör, ad ve ön izleme (<see cref="DownloadEngine.ProbeAsync"/>).</summary>
public sealed partial class AddUrlViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan ProbeDebounce = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(25);

    private readonly DownloadEngine _engine;
    private readonly IDialogService _dialogs;
    private readonly AppSettings _settings;
    private readonly string _defaultTargetFolder;
    private CancellationTokenSource? _probeCts;
    private bool _nameEditedByUser;
    private bool _settingNameFromProbe;

    public AddUrlViewModel(DownloadEngine engine, IDialogService dialogs, AppSettings settings, string? initialUrl = null)
    {
        _engine = engine;
        _dialogs = dialogs;
        _settings = settings;
        _defaultTargetFolder = string.IsNullOrWhiteSpace(settings.DefaultFolder) ? DefaultFolder() : settings.DefaultFolder.Trim();
        _targetFolder = _defaultTargetFolder;
        if (!string.IsNullOrWhiteSpace(initialUrl))
        {
            UrlText = initialUrl; // OnUrlTextChanged ön izlemeyi başlatır
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _urlText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _targetFolder;

    [ObservableProperty]
    private string _fileName = string.Empty;

    [ObservableProperty]
    private bool _startImmediately = true;

    [ObservableProperty]
    private string _previewText = "Önizleme için bir URL girin.";

    [ObservableProperty]
    private bool _isProbing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HashWarning))]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private string _expectedHash = string.Empty;

    [ObservableProperty]
    private string? _resumeWarning;

    [ObservableProperty]
    private string? _inputWarning;

    [ObservableProperty]
    private string? _categorySuggestion;

    /// <summary>Pencereyi kapatma isteği (true: ekle).</summary>
    public event Action<bool>? CloseRequested;

    public IReadOnlyList<AddDownloadRequest> Result { get; private set; } = [];

    /// <summary>Birden çok geçerli URL varsa toplu ekleme: ad düzenlenemez.</summary>
    public bool IsBatch => ParseUrls(UrlText).Valid.Count > 1;

    public bool CanEditName => !IsBatch;

    /// <summary>Beklenen SHA-256 yalnız tek URL'de anlamlıdır.</summary>
    public bool CanEditHash => !IsBatch;

    /// <summary>Girilen özet geçersizse uyarı (Core doğrulaması); boşsa ya da geçerliyse null.</summary>
    public string? HashWarning => ExpectedHash.Trim().Length > 0 && !IsExpectedHashValid()
        ? "Geçersiz SHA-256: 64 onaltılık karakter (isteğe bağlı \"sha256:\" öneki) girin."
        : null;

    private bool IsExpectedHashValid() => HashVerifier.TryParse(ExpectedHash, HashKind.Sha256, out _);

    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    partial void OnUrlTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsBatch));
        OnPropertyChanged(nameof(CanEditName));
        OnPropertyChanged(nameof(CanEditHash));
        OnPropertyChanged(nameof(HashWarning));
        AddCommand.NotifyCanExecuteChanged();
        var (valid, _) = ParseUrls(value);
        UpdateWarnings();
        if (!_nameEditedByUser && FileName.Length > 0)
        {
            // Önceki URL'nin probe adı yeni URL'ye taşınmasın.
            _settingNameFromProbe = true;
            FileName = string.Empty;
            _settingNameFromProbe = false;
        }

        UpdateCategorySuggestion();
        _ = RefreshPreviewAsync(valid);
    }

    partial void OnTargetFolderChanged(string value)
    {
        UpdateWarnings();
        UpdateCategorySuggestion();
    }

    private bool ShouldApplyCategory()
    {
        var folder = TargetFolder.Trim();
        if (!_settings.CategorizeDownloads || !Path.IsPathFullyQualified(folder))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(_defaultTargetFolder)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private void UpdateCategorySuggestion()
    {
        CategorySuggestion = null;
        if (!ShouldApplyCategory() || _settings.Categories.IsDefaultOrEmpty)
        {
            return;
        }

        var urls = ParseUrls(UrlText).Valid;
        var folders = urls
            .Select(url => urls.Count == 1 && _nameEditedByUser
                ? FilenameSanitizer.Sanitize(FileName)
                : FilenameSanitizer.Resolve(null, url))
            .Select(name => DownloadCategories.Match(name, _settings.Categories))
            .Where(DownloadCategories.IsValidName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(category => Path.Combine(_defaultTargetFolder, category));
        var suggestion = string.Join(Environment.NewLine, folders.Select(static folder => $"→ {folder}"));
        CategorySuggestion = suggestion.Length == 0 ? null : suggestion;
    }

    private void UpdateWarnings()
    {
        var invalid = ParseUrls(UrlText).Invalid;
        var parts = new List<string>();
        if (invalid > 0)
        {
            parts.Add($"{invalid} geçersiz satır (yalnız http/https) yok sayılacak.");
        }

        if (!string.IsNullOrWhiteSpace(TargetFolder) && !Path.IsPathFullyQualified(TargetFolder.Trim()))
        {
            parts.Add("Tam klasör yolu girin (ör. C:\\Users\\...\\Downloads).");
        }

        InputWarning = parts.Count == 0 ? null : string.Join(' ', parts);
    }

    partial void OnFileNameChanged(string value)
    {
        if (!_settingNameFromProbe)
        {
            _nameEditedByUser = !string.IsNullOrWhiteSpace(value);
            UpdateCategorySuggestion();
        }
    }

    /// <summary>Satırları ayrıştırır: boş satırlar atlanır, geçerli http/https mutlak URL'ler (tekrarsız) ve geçersiz sayısı döner.</summary>
    internal static (List<Uri> Valid, int Invalid) ParseUrls(string? text)
    {
        var valid = new List<Uri>();
        var invalid = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (Uri.TryCreate(line, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && seen.Add(uri.AbsoluteUri))
            {
                valid.Add(uri);
            }
            else if (uri is null || uri.Scheme is not ("http" or "https"))
            {
                invalid++;
            }
        }

        return (valid, invalid);
    }

    private async Task RefreshPreviewAsync(List<Uri> valid)
    {
        CancelProbe(); // eski görev kendi CTS'sini finally'de dispose eder
        _probeCts = null;
        ResumeWarning = null;

        if (valid.Count == 0)
        {
            IsProbing = false;
            PreviewText = "Önizleme için bir URL girin.";
            return;
        }

        if (valid.Count > 1)
        {
            IsProbing = false;
            PreviewText = $"{valid.Count} URL eklenecek; adlar sunucudan alınır.";
            return;
        }

        var cts = new CancellationTokenSource();
        _probeCts = cts;
        IsProbing = true;
        PreviewText = "Sunucu sorgulanıyor…";
        try
        {
            await Task.Delay(ProbeDebounce, cts.Token);
            cts.CancelAfter(ProbeTimeout);
            var preview = await _engine.ProbeAsync(
                new DownloadRequest
                {
                    Uri = valid[0],
                    HttpVersion = _settings.EffectiveHttpVersion,
                    Connections = 1,
                    Proxy = _settings.CreateProxySettings(),
                    UserAgent = _settings.UserAgent,
                }, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            PreviewText = $"{preview.FileName} — {Formatting.Bytes(preview.TotalBytes)}\nDevam ettirilebilir: {(preview.CanResume ? "evet" : "hayır")}";
            ResumeWarning = preview.CanResume
                ? null
                : "Bu sunucu devam etmeyi (resume) desteklemiyor: duraklatılan ya da kesilen indirme baştan başlar.";
            if (!_nameEditedByUser)
            {
                _settingNameFromProbe = true;
                FileName = preview.FileName;
                _settingNameFromProbe = false;
            }
        }
        catch (OperationCanceledException) when (_probeCts != cts)
        {
            // yeni URL için iptal edildi; yeni görev durumu kendisi yönetir
        }
        catch (OperationCanceledException)
        {
            if (_probeCts == cts)
            {
                PreviewText = "Sunucu zaman aşımına uğradı; yine de ekleyebilirsiniz.";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_probeCts == cts)
            {
                PreviewText = "Önizleme alınamadı: " + ex.Message;
            }
        }
        finally
        {
            if (_probeCts == cts)
            {
                IsProbing = false;
                _probeCts = null; // atılmış CTS'ye işaret etmesin (sonraki Cancel/Dispose güvenli)
            }

            cts.Dispose();
        }
    }

    [RelayCommand]
    private void BrowseFolder()
    {
        if (_dialogs.PickFolder(TargetFolder) is { } folder)
        {
            TargetFolder = folder;
        }
    }

    private bool CanAdd() =>
        !string.IsNullOrWhiteSpace(TargetFolder) && Path.IsPathFullyQualified(TargetFolder.Trim()) && ParseUrls(UrlText).Valid.Count > 0
        && (ExpectedHash.Trim().Length == 0 || IsBatch || IsExpectedHashValid());

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var urls = ParseUrls(UrlText).Valid;
        var single = urls.Count == 1 && _nameEditedByUser;
        var applyCategory = ShouldApplyCategory();
        string? expected = null;
        if (urls.Count == 1 && ExpectedHash.Trim().Length > 0 && HashVerifier.TryParse(ExpectedHash, HashKind.Sha256, out var parsed))
        {
            expected = "sha256:" + parsed.Hex;
        }

        Result =
        [
            .. urls.Select(u => new AddDownloadRequest
            {
                Uri = u,
                TargetFolder = TargetFolder.Trim(),
                ApplyCategory = applyCategory,
                FileName = single ? FileName.Trim() : null,
                StartImmediately = StartImmediately,
                Connections = _settings.DefaultConnections,
                Proxy = _settings.CreateProxySettings(),
                UserAgent = _settings.UserAgent,
                HttpVersion = _settings.EffectiveHttpVersion,
                ComputeHash = _settings.ComputeHash,
                ExpectedHash = expected,
            }),
        ];
        CloseRequested?.Invoke(true);
    }

    private void CancelProbe()
    {
        try
        {
            _probeCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // sahibi görev bu arada bitirip atmış olabilir
        }
    }

    public void Dispose()
    {
        CancelProbe(); // sahibi görev dispose eder
        _probeCts = null;
    }
}
