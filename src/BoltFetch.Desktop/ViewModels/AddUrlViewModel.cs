using System.Collections.ObjectModel;
using System.IO;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.Media.Dash;
using BoltFetch.Media.Hls;
using BoltFetch.Media.YtDlp;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Security;
using BoltFetch.Settings;
using BoltFetch.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>HLS/DASH kalite seçimi; <see cref="MaxHeight"/> null = en yüksek.</summary>
public sealed record HlsVariantChoice(string Label, int? MaxHeight);

/// <summary>"URL ekle" penceresi: URL(ler), hedef klasör, ad ve ön izleme (<see cref="DownloadEngine.ProbeAsync"/>).</summary>
public sealed partial class AddUrlViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan ProbeDebounce = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(25);

    private readonly DownloadEngine _engine;
    private readonly IDialogService _dialogs;
    private readonly AppSettings _settings;
    private readonly string _defaultTargetFolder;
    private readonly CaptureOptions? _capture;
    private readonly Uri? _captureOrigin;
    private CancellationTokenSource? _probeCts;
    private readonly YouTubeServices _youTube;
    private readonly Action? _onYouTubeNoticeShown;
    private bool _nameEditedByUser;
    private bool _settingNameFromProbe;
    private bool _staleAsked;
    private bool _ffmpegAvailable = true;

    /// <summary>Kullanım şartları notu (Ekle'ye basılınca bir kez gösterilmiş sayılır).</summary>
    public const string YouTubeNoticeText = "YouTube kullanım şartları indirmeyi kısıtlayabilir; yalnız hakkınız olan içerikleri indirin.";

    public AddUrlViewModel(DownloadEngine engine, IDialogService dialogs, AppSettings settings, string? initialUrl = null,
        CaptureOptions? capture = null, Uri? captureOrigin = null, YouTubeServices? youTube = null, Action? onYouTubeNoticeShown = null)
    {
        _youTube = youTube ?? YouTubeServices.Default;
        _onYouTubeNoticeShown = onYouTubeNoticeShown;
        _engine = engine;
        _dialogs = dialogs;
        _settings = settings;
        _capture = capture;
        _captureOrigin = captureOrigin;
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

    /// <summary>Başarılı dosya ön izlemesinin bildirdiği boyut (bilinmiyorsa/akışta/hatada null); onay penceresi kullanır.</summary>
    [ObservableProperty]
    private long? _probedBytes;

    private static readonly HlsVariantChoice HighestVariant = new("En yüksek kalite", null);

    /// <summary>Tek URL bir HLS (.m3u8) akışıysa true: ön izleme varyantları listeler, boyut bilinmez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStream))]
    [NotifyPropertyChangedFor(nameof(StreamLabel))]
    private bool _isHls;

    /// <summary>Tek URL bir DASH (.mpd) akışıysa true (HLS ile aynı ön izleme/kalite seçici).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStream))]
    [NotifyPropertyChangedFor(nameof(StreamLabel))]
    private bool _isDash;

    /// <summary>Tek URL bir YouTube video sayfasıysa true: yt-dlp ile başlık ve kalite listesi okunur (HLS/DASH ile birlikte olamaz).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStream))]
    private bool _isYouTube;

    /// <summary>HLS, DASH ya da YouTube: boyut bilinmez, kalite seçilir.</summary>
    public bool IsStream => IsHls || IsDash || IsYouTube;

    /// <summary>HLS/DASH: yükseklik seçici görünür (YouTube kendi kalite listesini kullanır).</summary>
    public bool IsHeightStream => IsHls || IsDash;

    public string StreamLabel => IsDash ? "DASH akışı" : "HLS akışı";

    private static readonly YtDlpChoice BestYouTubeChoice = new("En iyi (video+ses)", YtDlpClient.BestFormatSelector, true);

    /// <summary>yt-dlp'nin bildirdiği kalite seçenekleri (<see cref="YtDlpClient.BuildChoices"/>); video okunamadıysa tek "En iyi" seçeneği.</summary>
    public ObservableCollection<YtDlpChoice> YouTubeChoices { get; } = [BestYouTubeChoice];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FfmpegMissing))]
    private YtDlpChoice? _selectedYouTubeChoice = BestYouTubeChoice;

    /// <summary>YouTube adresi var ama yt-dlp bulunamadı: "yt-dlp'yi kur…" önerilir (onaysız ağ isteği yok).</summary>
    [ObservableProperty]
    private bool _ytDlpMissing;

    /// <summary>Seçilen kalite ses+görüntü ayrı gerektiriyor ve ffmpeg yok: "ffmpeg'i kur…" önerilir.</summary>
    public bool FfmpegMissing => !_ffmpegAvailable && (IsYouTube
        ? SelectedYouTubeChoice is { } choice && (choice.RequiresFfmpeg || YtDlpClient.SelectorNeedsFfmpeg(choice.FormatSelector)) // kuyrukla aynı kural
        : IsHeightStream && _streamSeparateAudio);

    /// <summary>HLS/DASH ön izlemesi ses ve görüntünün ayrı akışlarda olduğunu gösterdi (birleştirme için ffmpeg gerekir).</summary>
    private bool _streamSeparateAudio;

    /// <summary>Canlı yayın/DRM gibi indirilemeyecek video: Ekle kapanır.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    private bool _youTubeBlocked;

    /// <summary>Bir YouTube adresi var ve not daha önce gösterilmedi: kullanım şartları notu (aksi halde null).</summary>
    [ObservableProperty]
    private string? _youTubeNotice;

    /// <summary>HLS varyantları (ilk öğe her zaman "En yüksek"); seçim <see cref="AddDownloadRequest.MaxHeight"/> olur.</summary>
    public ObservableCollection<HlsVariantChoice> Variants { get; } = [HighestVariant];

    [ObservableProperty]
    private HlsVariantChoice? _selectedVariant = HighestVariant;

    [ObservableProperty]
    private string? _inputWarning;

    [ObservableProperty]
    private string? _categorySuggestion;

    [ObservableProperty]
    private string _basicUser = string.Empty;

    [ObservableProperty]
    private string _basicPassword = string.Empty;

    [ObservableProperty]
    private string _cookie = string.Empty;

    [ObservableProperty]
    private string _otherHeaders = string.Empty;

    [ObservableProperty]
    private string? _credentialError;

    partial void OnBasicUserChanged(string value) => RefreshCredentials();
    partial void OnBasicPasswordChanged(string value) => RefreshCredentials();
    partial void OnCookieChanged(string value) => RefreshCredentials();
    partial void OnOtherHeadersChanged(string value) => RefreshCredentials();

    private void RefreshCredentials()
    {
        _ = RefreshPreviewAsync(ParseUrls(UrlText).Valid);
        AddCommand.NotifyCanExecuteChanged();
    }

    private bool TryGetHeaders(out List<KeyValuePair<string, string>> headers)
    {
        if (!HeaderInput.TryParse(OtherHeaders, out headers, out var error))
        {
            CredentialError = error;
            return false;
        }

        try
        {
            if (BasicUser.Length > 0)
            {
                headers.Add(new("Authorization", HeaderInput.Basic(BasicUser, BasicPassword)));
            }
            else if (BasicPassword.Length > 0)
            {
                throw new ArgumentException("Parola için kullanıcı adı girin.");
            }

            if (Cookie.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0)
            {
                throw new ArgumentException("Cookie satır sonu veya NUL içeremez.");
            }
        }
        catch (ArgumentException ex)
        {
            CredentialError = ex.Message;
            return false;
        }

        CredentialError = null;
        return true;
    }

    private CaptureOptions? CaptureFor(Uri url) =>
        _captureOrigin is not null && CaptureOptions.IsSameOrigin(url, _captureOrigin) ? _capture : null;

    private (IReadOnlyList<KeyValuePair<string, string>> Headers, string? Cookie) CredentialsFor(
        Uri url, IReadOnlyList<KeyValuePair<string, string>> headers, bool forProbe = false)
    {
        var capture = CaptureFor(url);
        if (capture?.Referer is { } referer && !headers.Any(h => h.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase)))
        {
            // Kullanıcı karar vermeden giden ön izleme: çapraz kökende Referer yalnız kökene indirilir (yol/sorgu oturum bilgisi taşıyabilir).
            // Kullanıcı onayladıktan sonra asıl istek tam Referer'ı taşır.
            if (forProbe && !CaptureOptions.IsSameOrigin(url, referer))
            {
                referer = new Uri(referer.GetLeftPart(UriPartial.Authority) + "/");
            }

            headers = [.. headers, new("Referer", referer.AbsoluteUri)];
        }

        return (headers, Cookie.Length == 0 ? capture?.Cookie : Cookie);
    }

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
        IsYouTube = valid.Count == 1 && MediaDetector.IsYouTubeUrl(valid[0]);
        IsHls = valid.Count == 1 && !IsYouTube && (MediaDetector.IsHlsUrl(valid[0]) || CaptureFor(valid[0])?.Media == MediaKind.Hls);
        IsDash = valid.Count == 1 && !IsYouTube && !IsHls && (MediaDetector.IsDashUrl(valid[0]) || CaptureFor(valid[0])?.Media == MediaKind.Dash);
        YouTubeNotice = !_settings.YouTubeNoticeShown && valid.Any(MediaDetector.IsYouTubeUrl) ? YouTubeNoticeText : null;
        ResetVariants();
        ResetYouTube();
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

    /// <summary>Onay penceresi çakışma denetimi: seçilen klasöre kategori alt klasörü uygulanacak mı.</summary>
    internal bool CategoryApplies => ShouldApplyCategory();

    internal System.Collections.Immutable.ImmutableArray<DownloadCategory> Categories => _settings.Categories;

    /// <summary>Çakışma seçimi: tek URL'de aynı adresin bitmemiş öğesi varken yine de yeni (numaralı) öğe eklensin.</summary>
    internal bool AllowDuplicateNew { get; set; }

    /// <summary>Çakışma seçimi: tek dosya URL'sinde tamamlanınca yerine geçilecek mevcut dosya (üzerine yaz); null = yok.</summary>
    internal string? ReplaceTargetPath { get; set; }

    /// <summary>Onay anında hedef dosyanın (boyut, son yazma zamanı ticks) damgası; Core taşımadan önce yeniden okuyup karşılaştırır.</summary>
    internal (long? Size, long? Ticks) ReplaceTargetStamp { get; set; }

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
                : MediaDetector.IsHlsUrl(url) ? MediaDetector.SuggestHlsFileName(url)
                : MediaDetector.IsDashUrl(url) ? MediaDetector.SuggestDashFileName(url)
                : MediaDetector.IsYouTubeUrl(url) ? "video.mp4" : FilenameSanitizer.Resolve(null, url))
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
        ProbedBytes = null;
        var credentialsValid = TryGetHeaders(out var headers);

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

        if (!credentialsValid)
        {
            IsProbing = false;
            PreviewText = "Ön izleme için kimlik bilgisi alanlarını düzeltin.";
            return;
        }

        var credentials = CredentialsFor(valid[0], headers, forProbe: true);
        var cts = new CancellationTokenSource();
        _probeCts = cts;
        IsProbing = true;
        PreviewText = "Sunucu sorgulanıyor…";
        try
        {
            await Task.Delay(ProbeDebounce, cts.Token);
            cts.CancelAfter(ProbeTimeout);
            if (IsYouTube)
            {
                await ShowYouTubePreviewAsync(valid[0], cts);
                return;
            }

            if (IsHls)
            {
                await ShowHlsPreviewAsync(valid[0], credentials, cts);
                return;
            }

            if (IsDash)
            {
                await ShowDashPreviewAsync(valid[0], credentials, cts);
                return;
            }

            var preview = await _engine.ProbeAsync(
                new DownloadRequest
                {
                    Uri = valid[0],
                    HttpVersion = _settings.EffectiveHttpVersion,
                    Connections = 1,
                    Headers = credentials.Headers,
                    Cookie = credentials.Cookie,
                    Proxy = _settings.CreateProxySettings(),
                    UserAgent = _settings.UserAgent,
                }, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (MediaDetector.IsHlsContentType(preview.Probe.ContentType))
            {
                // Uzantısız ama içerik türü mpegurl: HLS olarak ele al (aynı adres tekrar listeyle okunur).
                IsHls = true;
                await ShowHlsPreviewAsync(valid[0], credentials, cts);
                return;
            }

            if (MediaDetector.IsDashContentType(preview.Probe.ContentType))
            {
                // Uzantısız ama içerik türü application/dash+xml: DASH olarak ele al.
                IsDash = true;
                await ShowDashPreviewAsync(valid[0], credentials, cts);
                return;
            }

            PreviewText = $"{preview.FileName} — {Formatting.Bytes(preview.TotalBytes)}\nDevam ettirilebilir: {(preview.CanResume ? "evet" : "hayır")}";
            ProbedBytes = preview.TotalBytes;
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

    private async Task ShowHlsPreviewAsync(
        Uri url, (IReadOnlyList<KeyValuePair<string, string>> Headers, string? Cookie) credentials, CancellationTokenSource cts)
    {
        var variants = await new HlsDownloader().ListVariantsAsync(
            new HlsDownloadRequest
            {
                PlaylistUri = url,
                HttpVersion = _settings.EffectiveHttpVersion,
                Connections = 1,
                Headers = credentials.Headers,
                Cookie = credentials.Cookie,
                Proxy = _settings.CreateProxySettings(),
                UserAgent = _settings.UserAgent,
            }, cts.Token);
        if (cts.IsCancellationRequested)
        {
            return;
        }

        SetVariants(variants);
        // Ayrı ses grubu olan varyant varsa indirme ffmpeg ister (kesin seçim indirme anında yapılır; burada ihtiyatlı).
        SetStreamFfmpegNeed(variants.Any(static v => v.AudioGroup is not null));
        PreviewText = "HLS akışı — boyut bilinmiyor (akış)\n" + (variants.Count == 0
            ? "Tek kalite; ses ve görüntü birlikte indirilir."
            : $"{Variants.Count - 1} kalite seçeneği. Seçilen kaliteye kadar en yüksek varyant indirilir.");
    }

    private async Task ShowDashPreviewAsync(
        Uri url, (IReadOnlyList<KeyValuePair<string, string>> Headers, string? Cookie) credentials, CancellationTokenSource cts)
    {
        var manifest = await new DashDownloader().ListRepresentationsAsync(
            new DashDownloadRequest
            {
                ManifestUri = url,
                HttpVersion = _settings.EffectiveHttpVersion,
                Connections = 1,
                Headers = credentials.Headers,
                Cookie = credentials.Cookie,
                Proxy = _settings.CreateProxySettings(),
                UserAgent = _settings.UserAgent,
            }, cts.Token);
        if (cts.IsCancellationRequested)
        {
            return;
        }

        var heights = manifest.VideoRepresentations.Where(static v => v.Height is > 0).Select(static v => v.Height!.Value).Distinct().OrderDescending().ToArray();
        SetHeights(heights);
        var separate = manifest.VideoRepresentations.Count > 0 && manifest.AudioRepresentations.Count > 0;
        SetStreamFfmpegNeed(separate);
        PreviewText = "DASH akışı — boyut bilinmiyor (akış)\n" + (separate
            ? "Ses ve görüntü ayrı iner ve ffmpeg ile birleştirilir (ffmpeg yoksa kurulum önerilir). "
            : "Tek iz; ffmpeg gerekmez. ")
            + (heights.Length > 0 ? $"{heights.Length} kalite seçeneği." : string.Empty);
    }

    private void SetStreamFfmpegNeed(bool separateAudio)
    {
        _streamSeparateAudio = separateAudio;
        _ffmpegAvailable = !separateAudio || _youTube.FindFfmpeg(ConfiguredPath(_settings.FfmpegPath)) is not null;
        OnPropertyChanged(nameof(FfmpegMissing));
    }

    private static string? ConfiguredPath(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.Trim().Trim('"');

    private void ResetYouTube()
    {
        YouTubeChoices.Clear();
        YouTubeChoices.Add(BestYouTubeChoice);
        SelectedYouTubeChoice = BestYouTubeChoice;
        YtDlpMissing = false;
        YouTubeBlocked = false;
        _ffmpegAvailable = true;
        _streamSeparateAudio = false;
        OnPropertyChanged(nameof(FfmpegMissing));
    }

    /// <summary>
    /// YouTube ön izlemesi: yt-dlp bulunamazsa yalnız kurulum önerilir (ağ isteği yok); bulunursa (BoltFetch'in kendi kopyası eskiyse onayla
    /// güncellenir) <c>-J</c> ile başlık ve kalite listesi okunur. Canlı yayın/DRM açık hatayla Ekle'yi kapatır.
    /// </summary>
    private async Task ShowYouTubePreviewAsync(Uri url, CancellationTokenSource cts)
    {
        var ytDlp = _youTube.FindYtDlp(ConfiguredPath(_settings.YtDlpPath));
        YtDlpMissing = ytDlp is null;
        if (ytDlp is null)
        {
            PreviewText = "YouTube videosu — indirmek için yt-dlp gerekli.\nAşağıdan onayınızla kurabilirsiniz; kurmadan eklerseniz öğe \"yt-dlp bulunamadı\" hatasıyla durur.";
            return;
        }

        var staleNote = string.Empty;
        string? version = null;
        try
        {
            version = await YtDlpLocator.GetVersionAsync(ytDlp, _youTube.VersionRunner, cts.Token);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // sürüm okunamadı: eskilik denetimi atlanır
        }

        if (YtDlpLocator.IsStale(version))
        {
            staleNote = $"\nyt-dlp sürümü ({version}) 60 günden eski; YouTube sık değiştiği için güncellenmesi önerilir.";
            if (!_staleAsked && string.Equals(ytDlp, YtDlpLocator.ManagedPath, StringComparison.OrdinalIgnoreCase))
            {
                // Yalnız BoltFetch'in kendi kopyası güncellenir (kullanıcının kendi yt-dlp'sine dokunulmaz); ret → mevcutla devam.
                _staleAsked = true;
                if (_dialogs.Confirm("yt-dlp güncel değil",
                        $"Kurulu yt-dlp sürümü ({version}) 60 günden eski. Güncellensin mi?\n\nOnaylarsanız yeni sürüm onay penceresindeki kaynaktan indirilir; reddederseniz mevcut sürümle devam edilir.")
                    && await _youTube.YtDlpSetup.UpdateAsync(_dialogs) is { } updated)
                {
                    ytDlp = updated;
                    staleNote = string.Empty;
                }

                cts.CancelAfter(ProbeTimeout); // kullanıcı beklemesi/indirme süresi zaman aşımını yemesin
            }
        }

        var ffmpeg = _youTube.FindFfmpeg(ConfiguredPath(_settings.FfmpegPath));
        _ffmpegAvailable = ffmpeg is not null;
        YtDlpVideoInfo info;
        try
        {
            info = await new YtDlpClient(ytDlp, _youTube.Runner).GetInfoAsync(url, new YtDlpOptions(ffmpeg), cts.Token);
        }
        catch (YtDlpException ex)
        {
            if (cts.IsCancellationRequested)
            {
                return;
            }

            YouTubeBlocked = ex.Code is YtDlpErrorCode.LiveNotSupported or YtDlpErrorCode.DrmProtected;
            PreviewText = YouTubeBlocked
                ? ex.Message + " Bu video eklenemez."
                : ex.Message + " Yine de ekleyebilirsiniz; indirme sırasında yeniden denenir.";
            return;
        }

        if (cts.IsCancellationRequested)
        {
            return;
        }

        var choices = YtDlpClient.BuildChoices(info);
        YouTubeChoices.Clear();
        foreach (var choice in choices.Count > 0 ? choices : [BestYouTubeChoice])
        {
            YouTubeChoices.Add(choice);
        }

        SelectedYouTubeChoice = YouTubeChoices[0];
        OnPropertyChanged(nameof(FfmpegMissing));
        if (!_nameEditedByUser && !string.IsNullOrWhiteSpace(info.Title))
        {
            _settingNameFromProbe = true;
            FileName = FilenameSanitizer.Sanitize(info.Title.Replace('/', '_').Replace('\\', '_'));
            _settingNameFromProbe = false;
        }

        var duration = info.Duration is > 0 and var seconds ? " · " + TimeSpan.FromSeconds(Math.Round(seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss") : string.Empty;
        PreviewText = $"{info.Title ?? "YouTube videosu"}{duration}\nYouTube — boyut bilinmiyor (akış). {Math.Max(1, YouTubeChoices.Count)} kalite seçeneği; ses ve görüntü ayrıysa ffmpeg ile birleştirilir."
            + staleNote;
    }

    [RelayCommand]
    private async Task InstallYtDlpAsync()
    {
        if (await _youTube.YtDlpSetup.InstallAsync(_dialogs) is not null)
        {
            _ = RefreshPreviewAsync(ParseUrls(UrlText).Valid); // kurulduktan sonra başlık ve kaliteler okunur
        }
    }

    [RelayCommand]
    private async Task InstallFfmpegAsync()
    {
        if (await _youTube.FfmpegSetup.InstallAsync(_dialogs) is not null)
        {
            _ffmpegAvailable = _youTube.FindFfmpeg(ConfiguredPath(_settings.FfmpegPath)) is not null;
            OnPropertyChanged(nameof(FfmpegMissing));
        }
    }

    private void ResetVariants()
    {
        Variants.Clear();
        Variants.Add(HighestVariant);
        SelectedVariant = HighestVariant;
    }

    private void SetVariants(IReadOnlyList<HlsVariantInfo> variants) =>
        SetHeights([.. variants.Where(static v => v.Height is > 0).Select(static v => v.Height!.Value).Distinct().OrderDescending()]);

    private void SetHeights(IReadOnlyList<int> heights)
    {
        var previous = SelectedVariant?.MaxHeight;
        Variants.Clear();
        Variants.Add(HighestVariant);
        foreach (var height in heights)
        {
            Variants.Add(new HlsVariantChoice($"{height}p", height));
        }

        SelectedVariant = Variants.FirstOrDefault(v => v.MaxHeight == previous) ?? HighestVariant;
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
        && (ExpectedHash.Trim().Length == 0 || IsBatch || IsExpectedHashValid())
        && CredentialError is null && !YouTubeBlocked;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        if (!TryGetHeaders(out var headers))
        {
            return;
        }

        var urls = ParseUrls(UrlText).Valid;
        var single = urls.Count == 1;
        var applyCategory = ShouldApplyCategory();
        string? expected = null;
        if (urls.Count == 1 && !IsStream && ExpectedHash.Trim().Length > 0 && HashVerifier.TryParse(ExpectedHash, HashKind.Sha256, out var parsed))
        {
            expected = "sha256:" + parsed.Hex;
        }

        Result =
        [
            .. urls.Select(url =>
            {
                var youtube = MediaDetector.IsYouTubeUrl(url);
                var credentials = youtube ? (Headers: (IReadOnlyList<KeyValuePair<string, string>>)[], Cookie: (string?)null) : CredentialsFor(url, headers);
                var kind = youtube ? MediaKind.YouTube
                    : MediaDetector.IsHlsUrl(url) || CaptureFor(url)?.Media == MediaKind.Hls || (single && IsHls) ? MediaKind.Hls
                    : MediaDetector.IsDashUrl(url) || CaptureFor(url)?.Media == MediaKind.Dash || (single && IsDash) ? MediaKind.Dash
                    : MediaKind.File;
                var stream = kind != MediaKind.File;
                string? fileName = null;
                if (single)
                {
                    if (_nameEditedByUser)
                    {
                        fileName = FileName.Trim();
                    }
                    else if (kind == MediaKind.YouTube && FileName.Trim().Length > 0)
                    {
                        fileName = FileName.Trim(); // yt-dlp başlığından önerilen ad
                    }
                    else if (!stream && !applyCategory && CaptureFor(url) is { } capture && (capture.Referer is not null || capture.Cookie is not null))
                    {
                        fileName = capture.FileName;
                    }
                }

                var replaceTarget = single && kind == MediaKind.File ? ReplaceTargetPath : null;
                if (replaceTarget is not null)
                {
                    fileName = Path.GetFileName(replaceTarget); // ad hedefle aynı: indirme "ad (N).uzantı" kardeşi olarak biter
                }

                return new AddDownloadRequest
                {
                    Uri = url,
                    TargetFolder = TargetFolder.Trim(),
                    ApplyCategory = applyCategory,
                    FileName = fileName,
                    StartImmediately = StartImmediately,
                    Connections = _settings.DefaultConnections,
                    Proxy = _settings.CreateProxySettings(),
                    UserAgent = _settings.UserAgent,
                    HttpVersion = _settings.EffectiveHttpVersion,
                    ComputeHash = _settings.ComputeHash,
                    ExpectedHash = expected,
                    Headers = credentials.Headers,
                    Cookie = credentials.Cookie,
                    Media = kind,
                    AllowDuplicate = single && AllowDuplicateNew,
                    ReplaceTarget = replaceTarget,
                    ReplaceTargetSize = replaceTarget is null ? null : ReplaceTargetStamp.Size,
                    ReplaceTargetWriteTicks = replaceTarget is null ? null : ReplaceTargetStamp.Ticks,
                    MaxHeight = kind is MediaKind.Hls or MediaKind.Dash && single ? SelectedVariant?.MaxHeight : null,
                    FormatSelector = kind == MediaKind.YouTube && single ? SelectedYouTubeChoice?.FormatSelector : null,
                };
            }),
        ];
        if (YouTubeNotice is not null)
        {
            _settings.YouTubeNoticeShown = true; // bu pencerede yeniden gösterilmez; kalıcı kayıt çağıranın işi
            _onYouTubeNoticeShown?.Invoke();
        }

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

// Adres düzenleme ViewModel'leri, WPF gerektirmeden aynı test kaynak bağlantısı üzerinden sınanır.
public sealed partial class ChangeUrlViewModel(
    DownloadItem item,
    string fileName,
    Func<Uri, ChangeUrlMode, ChangeUrlCredentials?, CancellationToken, Task<ChangeUrlResult>> changeUrl,
    TimeProvider? timeProvider = null) : ObservableObject
{
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromMinutes(2);
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private CancellationTokenSource? _captureWait;
    private long _captureStarted;
    private CancellationTokenSource? _operation;
    private string? _capturedUrl;
    private ChangeUrlCredentials? _credentials;

    public Guid ItemId => item.Id;
    public string FileName => fileName;
    public string CurrentUrl => item.Url.AbsoluteUri;

    [ObservableProperty]
    private string _newUrl = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    [NotifyCanExecuteChangedFor(nameof(ForceResumeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartDownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(WaitForCaptureCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand))]
    [NotifyCanExecuteChangedFor(nameof(ForceResumeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestartDownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(WaitForCaptureCommand))]
    private bool _isApplied;

    public bool CanEdit => !IsBusy && !IsApplied;

    [ObservableProperty]
    private bool _resumeImmediately = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForceResumeCommand))]
    private bool _canForceResume;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestartDownloadCommand))]
    private bool _canRestart;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private string? _captureMessage;

    partial void OnNewUrlChanged(string value)
    {
        _capturedUrl = null;
        _credentials = null;
        if (_captureWait is null)
        {
            CaptureMessage = null;
        }
        ClearResult();
    }

    public static bool CanChange(DownloadItem item) => item.State is DownloadState.Paused or DownloadState.Failed;

    public static bool MatchesCapture(string fileName, long? existingSize, Uri url, CaptureOptions? capture, bool requireName)
    {
        var segment = url.Segments[^1].Trim('/');
        var candidate = capture?.FileName ?? Uri.UnescapeDataString(segment);
        var sameName = string.Equals(fileName, candidate, StringComparison.OrdinalIgnoreCase);
        var size = capture?.TotalBytes;
        var sameSize = size is > 0 && size == existingSize;
        return requireName ? sameName && (size is null || sameSize) : sameName || sameSize;
    }

    public void SetCapture(Uri url, CaptureOptions? capture)
    {
        NewUrl = url.AbsoluteUri;
        ClearResult();
        _capturedUrl = NewUrl;
        _credentials = capture is { Cookie: not null } or { Referer: not null }
            ? new ChangeUrlCredentials(capture.Cookie, capture.Referer, Source: url)
            : null;
        CaptureMessage = capture?.TotalBytes is > 0 and var size && item.TotalBytes is > 0 and var current && size != current
            ? $"Tarayıcının bildirdiği boyut farklı. Mevcut dosya {Formatting.Bytes(current)}, yakalanan dosya {Formatting.Bytes(size)}."
            : "Adres tarayıcıdan alındı. Uygulamak için adresi kontrol edin.";
    }

    public bool TryAcceptCapture(Uri url, CaptureOptions? capture)
    {
        if (_captureWait is null || !CanEdit || _time.GetElapsedTime(_captureStarted) >= CaptureTimeout
            || (capture?.Refresh != true && !MatchesCapture(FileName, item.TotalBytes, url, capture, requireName: false)))
        {
            return false;
        }

        StopCapture();
        SetCapture(url, capture);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private async Task WaitForCaptureAsync()
    {
        using var wait = new CancellationTokenSource();
        _captureWait = wait;
        _captureStarted = _time.GetTimestamp();
        CaptureMessage = "Tarayıcıdan bağlantıyı gönderin. Yakalama 2 dakika açık kalır.";
        try
        {
            await Task.Delay(CaptureTimeout, _time, wait.Token);
            if (ReferenceEquals(_captureWait, wait))
            {
                _captureWait = null;
                CaptureMessage = "Tarayıcıdan yakalama süresi doldu.";
            }
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
        }
    }

    public void StopCapture()
    {
        var wait = _captureWait;
        _captureWait = null;
        wait?.Cancel();
    }

    public void CancelOperation() => _operation?.Cancel();

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task CheckAsync() => ApplyAsync(ChangeUrlMode.ResumeIfCompatible);

    private bool CanApplyIgnoringValidators() => CanEdit && CanForceResume;
    private bool CanApplyRestart() => CanEdit && CanRestart;

    [RelayCommand(CanExecute = nameof(CanApplyIgnoringValidators))]
    private Task ForceResumeAsync() => ApplyAsync(ChangeUrlMode.ResumeIgnoringValidators);

    [RelayCommand(CanExecute = nameof(CanApplyRestart))]
    private Task RestartDownloadAsync() => ApplyAsync(ChangeUrlMode.Restart);

    private async Task ApplyAsync(ChangeUrlMode mode)
    {
        if (!CanEdit)
        {
            return;
        }

        if (_captureWait is not null)
        {
            StopCapture();
            CaptureMessage = null;
        }

        ClearResult();
        if (!UrlValidator.TryValidate(NewUrl.Trim(), out var url, out var error))
        {
            Message = error;
            return;
        }

        var credentials = string.Equals(NewUrl, _capturedUrl, StringComparison.Ordinal) ? _credentials : null;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        IsBusy = true;
        try
        {
            var result = await Task.Run(() => changeUrl(url, mode, credentials, operation.Token), operation.Token);
            ShowResult(result);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            Message = "Adres kontrolü iptal edildi.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Message = "Adres değiştirilemedi. Öğenin durumunu ve hedef klasöre erişimi kontrol edin.";
        }
        finally
        {
            _operation = null;
            IsBusy = false;
        }
    }

    private void ClearResult()
    {
        CanForceResume = false;
        CanRestart = false;
        Message = null;
    }

    private void ShowResult(ChangeUrlResult result)
    {
        var previous = Formatting.Bytes(result.ExistingTotalBytes);
        var next = Formatting.Bytes(result.Preview?.TotalBytes);
        var progress = Formatting.Bytes(result.ExistingPersistedBytes);
        var sizes = $"Mevcut boyut {previous}, yeni boyut {next}.";
        var restart = result.ExistingPersistedBytes.HasValue
            ? $" Baştan indirirseniz {progress} ilerleme silinir."
            : " Baştan indirirseniz mevcut ilerleme silinir.";

        CanForceResume = result.Status == ChangeUrlStatus.ValidatorMismatch;
        CanRestart = CanForceResume || result.Status is ChangeUrlStatus.SizeMismatch or ChangeUrlStatus.NotResumable;
        IsApplied = result.Status is ChangeUrlStatus.Applied or ChangeUrlStatus.AppliedRestart;
        Message = result.Status switch
        {
            ChangeUrlStatus.Applied when result.ExistingTotalBytes.HasValue => $"Adres değiştirildi. {progress} / {previous} korunuyor.",
            ChangeUrlStatus.Applied => "Adres değiştirildi. Korunacak indirme ilerlemesi yok.",
            ChangeUrlStatus.AppliedRestart => $"Adres değiştirildi. {progress} ilerleme silindi ve indirme baştan başlayacak.",
            ChangeUrlStatus.ValidatorMismatch => "Boyut aynı ama sunucu dosyanın aynı olduğunu doğrulayamıyor. Dosya farklıysa devam etmek bozuk bir dosya oluşturur." + restart,
            ChangeUrlStatus.SizeMismatch => $"Yeni adresteki dosyanın boyutu farklı. {sizes}" + restart,
            ChangeUrlStatus.NotResumable => $"Yeni adres kaldığı yerden devam etmeyi desteklemiyor. {sizes}" + restart,
            ChangeUrlStatus.InvalidUrl => result.Message ?? "Yeni adres geçersiz.",
            ChangeUrlStatus.SameUrl => "Yeni adres mevcut adresle aynı.",
            ChangeUrlStatus.Conflict => "Aynı klasörde bu adresle başka bir indirme var.",
            ChangeUrlStatus.ProbeFailed => result.Message ?? "Yeni adres kontrol edilemedi.",
            ChangeUrlStatus.InvalidState => result.Message ?? "Yalnız duraklatılmış veya başarısız bir öğenin adresi değiştirilebilir.",
            ChangeUrlStatus.NotFound => "İndirme artık listede yok.",
            _ => "Adres değiştirilemedi.",
        };
    }
}
