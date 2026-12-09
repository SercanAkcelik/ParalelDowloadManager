using System.Collections.Immutable;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;

namespace BoltFetch.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

public static class AppThemeExtensions
{
    public static AppTheme Resolve(this AppTheme requested, bool systemIsDark) => requested switch
    {
        AppTheme.Light => AppTheme.Light,
        AppTheme.Dark => AppTheme.Dark,
        _ => systemIsDark ? AppTheme.Dark : AppTheme.Light,
    };
}

/// <summary>
/// Uygulama ayarları (bellekteki model). Diske <see cref="SettingsStore"/> yazar; proxy kullanıcı adı/parolası dosyaya yalnız
/// korumalı blok olarak girer. <see cref="Normalize"/> değerleri sınırlara kırpar, <see cref="Validate"/> kullanıcıya gösterilecek hataları döner.
/// </summary>
public sealed class AppSettings
{
    public const int MinConnections = 1;
    public const int MaxConnections = 32;
    public const int MinConcurrentDownloads = 1;
    public const int MaxConcurrentDownloadsLimit = 20;
    public const int MinHostBudget = 1;
    public const int MaxHostBudget = 64;
    public const long MinSpeedLimit = 1024;
    public const long MaxSpeedLimit = 1L << 40;
    public const int MaxUserAgentLength = 256;

    /// <summary>Varsayılan indirme klasörü; null/boş → arayüz kullanıcının İndirilenler klasörünü kullanır.</summary>
    public string? DefaultFolder { get; set; }

    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Yeni indirmeler için bağlantı sayısı (1..32). Aynı sunucuya giden toplam bağlantı <see cref="HostConnectionBudget"/>'ı aşmaz.</summary>
    public int DefaultConnections { get; set; } = 8;

    public int MaxConcurrentDownloads { get; set; } = 3;

    public int HostConnectionBudget { get; set; } = 8;

    /// <summary>Küresel hız sınırı (bayt/sn); <see cref="GlobalSpeedLimitEnabled"/> true iken uygulanır.</summary>
    public long? GlobalSpeedLimitBytesPerSecond { get; set; }

    public bool GlobalSpeedLimitEnabled { get; set; }

    public ProxyMode ProxyMode { get; set; } = ProxyMode.System;

    /// <summary>Elle proxy adresi (http/https; kullanıcı bilgisi içermez).</summary>
    public string? ProxyAddress { get; set; }

    public string? ProxyUser { get; set; }

    /// <summary>Yalnız bellekte; dosyaya korumalı blokta yazılır.</summary>
    public string? ProxyPassword { get; set; }

    public HttpVersionPreference HttpVersion { get; set; } = HttpVersionPreference.Http2;

    /// <summary>null/boş → varsayılan <c>BoltFetch/{sürüm}</c>.</summary>
    public string? UserAgent { get; set; }

    /// <summary>
    /// ffmpeg.exe yolu (isteğe bağlı; ses ve görüntüyü birleştirmek için). null/boş → kurulum klasörü (<c>%LOCALAPPDATA%\BoltFetch\tools\ffmpeg</c>),
    /// sonra PATH aranır. Dosya adı <c>ffmpeg.exe</c> olmalı.
    /// </summary>
    public string? FfmpegPath { get; set; }

    /// <summary>
    /// yt-dlp.exe yolu (isteğe bağlı; YouTube indirmeleri için). null/boş → kurulum klasörü (<c>%LOCALAPPDATA%\BoltFetch\tools\yt-dlp</c>),
    /// sonra PATH aranır. Dosya adı <c>yt-dlp.exe</c> olmalı.
    /// </summary>
    public string? YtDlpPath { get; set; }

    /// <summary>YouTube kullanım şartları notu bir kez gösterildi (Ekle penceresi).</summary>
    public bool YouTubeNoticeShown { get; set; }

    /// <summary>Tamamlanınca SHA-256 hesapla (yeni eklenen indirmeler için).</summary>
    public bool ComputeHash { get; set; }

    /// <summary>Panoya kopyalanan tek http/https bağlantı için bildirim göster (varsayılan kapalı).</summary>
    public bool MonitorClipboard { get; set; }

    /// <summary>HKCU Run değeriyle Windows oturumu açılınca tepside başlat (varsayılan kapalı).</summary>
    public bool StartWithWindows { get; set; }

    public bool CloseToTray { get; set; } = true;

    public bool TrayHintShown { get; set; }

    /// <summary>NativeHost varsa tarayıcı kaydını açılışta tamamla veya onar.</summary>
    public bool AutoRegisterBrowser { get; set; } = true;

    internal bool? LoadedAutoRegisterBrowser { get; set; }

    /// <summary>İndirme başarıyla bitince küçük "tamamlandı" penceresi göster (varsayılan açık; dosyada alan yoksa da açık okunur).</summary>
    public bool ShowCompletionDialog { get; set; } = true;

    public bool ScheduleEnabled { get; set; }

    public TimeOnly? ScheduleStart { get; set; }

    public TimeOnly? ScheduleStop { get; set; }

    public ScheduleDays Days { get; set; } = ScheduleDays.All;

    public QueueCompletionAction OnQueueComplete { get; set; }

    public bool PreventSleepWhileDownloading { get; set; } = true;

    public bool CategorizeDownloads { get; set; } = true;

    /// <summary>Onay penceresinde "aynı indirme listede" uyarısı için hatırlanan seçim (Ask: hatırlanan yok).</summary>
    public DuplicateInListAction DuplicateInListAction { get; set; } = DuplicateInListAction.Ask;

    /// <summary>Onay penceresinde "dosya zaten var" uyarısı için hatırlanan seçim (Ask: hatırlanan yok).</summary>
    public ExistingFileAction ExistingFileAction { get; set; } = ExistingFileAction.Ask;

    public ImmutableArray<DownloadCategory> Categories { get; set; } = DownloadCategories.Defaults;

    /// <summary>
    /// Proxy kimlik bilgisi kaydedilemedi ya da geri yüklenemedi (koruyucu yok / çözülemedi): kullanıcı yeniden girmeli.
    /// Dosyaya işaret olarak yazılır, yeni kimlik bilgisi girilince temizlenir.
    /// </summary>
    public bool ProxyCredentialsUnavailable { get; set; }

    /// <summary>H3 bu makinede desteklenmiyorsa HTTP/2'ye düşer (QUIC yok → motor hata verirdi).</summary>
    public HttpVersionPreference EffectiveHttpVersion =>
        HttpVersion == HttpVersionPreference.Http3 && !ConnectionFactory.IsHttp3Supported() ? HttpVersionPreference.Http2 : HttpVersion;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    /// <summary>Değerleri geçerli sınırlara kırpar; geçersiz elle proxy → Sistem. Kendisini döndürür.</summary>
    public AppSettings Normalize()
    {
        DefaultFolder = string.IsNullOrWhiteSpace(DefaultFolder) ? null : DefaultFolder.Trim();
        DefaultConnections = Math.Clamp(DefaultConnections, MinConnections, MaxConnections);
        MaxConcurrentDownloads = Math.Clamp(MaxConcurrentDownloads, MinConcurrentDownloads, MaxConcurrentDownloadsLimit);
        HostConnectionBudget = Math.Clamp(HostConnectionBudget, MinHostBudget, MaxHostBudget);
        GlobalSpeedLimitBytesPerSecond = GlobalSpeedLimitBytesPerSecond is { } limit && limit > 0
            ? Math.Clamp(limit, MinSpeedLimit, MaxSpeedLimit)
            : null;
        if (GlobalSpeedLimitBytesPerSecond is null)
        {
            GlobalSpeedLimitEnabled = false;
        }

        if (!Enum.IsDefined(ProxyMode))
        {
            ProxyMode = ProxyMode.System;
        }

        if (!Enum.IsDefined(HttpVersion))
        {
            HttpVersion = HttpVersionPreference.Http2;
        }

        if ((Days & ~ScheduleDays.All) != 0)
        {
            Days = ScheduleDays.All;
        }

        if (!Enum.IsDefined(DuplicateInListAction))
        {
            DuplicateInListAction = DuplicateInListAction.Ask;
        }

        if (!Enum.IsDefined(ExistingFileAction))
        {
            ExistingFileAction = ExistingFileAction.Ask;
        }

        if (!Enum.IsDefined(OnQueueComplete))
        {
            OnQueueComplete = QueueCompletionAction.None;
        }

        ProxyAddress = string.IsNullOrWhiteSpace(ProxyAddress) ? null : ProxyAddress.Trim();
        if (ProxyAddress is not null
            && Uri.TryCreate(ProxyAddress, UriKind.Absolute, out var withUserInfo)
            && withUserInfo.UserInfo.Length > 0)
        {
            // "http://user:pass@host" biçimi: kimlik bilgisi adresten ayrılır (adres dosyaya düz yazılır; kimlik bilgisi yalnız korumalı blokta).
            // Açıkça girilmiş kullanıcı adı/parola önceliklidir (ProxySettings.Manual ile aynı kural).
            if (string.IsNullOrEmpty(ProxyUser))
            {
                var parts = withUserInfo.UserInfo.Split(':', 2);
                ProxyUser = Uri.UnescapeDataString(parts[0]);
                ProxyPassword ??= parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : null;
            }

            ProxyAddress = new UriBuilder(withUserInfo) { UserName = string.Empty, Password = string.Empty }.Uri.AbsoluteUri;
        }

        if (ProxyAddress is not null && ProxyAddress.Contains('@'))
        {
            ProxyAddress = null; // ayrıştırılamayan "user:pass@host" biçimi: kimlik bilgisi düz metin yazılmasın
        }

        ProxyUser = string.IsNullOrEmpty(ProxyUser) ? null : ProxyUser;
        ProxyPassword = string.IsNullOrEmpty(ProxyPassword) ? null : ProxyPassword;
        if (ProxyMode == ProxyMode.Manual)
        {
            if (!TryCreateProxy(out _, out _))
            {
                ProxyMode = ProxyMode.System;
            }
        }
        else
        {
            ProxyUser = null;
            ProxyPassword = null;
            ProxyCredentialsUnavailable = false;
        }

        if (ProxyMode != ProxyMode.Manual && ProxyAddress is not null
            && !(Uri.TryCreate(ProxyAddress, UriKind.Absolute, out var shown) && shown.Scheme is "http" or "https"))
        {
            ProxyAddress = null; // kullanılmayan, geçersiz adres dosyaya yazılmaz
        }

        if (ProxyUser is not null || ProxyPassword is not null)
        {
            ProxyCredentialsUnavailable = false; // yeni değer girildi
        }

        if (Categories.IsDefaultOrEmpty)
        {
            Categories = DownloadCategories.Defaults;
        }
        else if (Categories.Any(static c => c.Extensions.IsDefault))
        {
            Categories = [.. Categories.Select(static c => c.Extensions.IsDefault ? c with { Extensions = [] } : c)];
        }

        UserAgent = SanitizeUserAgent(UserAgent);
        FfmpegPath = string.IsNullOrWhiteSpace(FfmpegPath) ? null : FfmpegPath.Trim().Trim('"');
        YtDlpPath = string.IsNullOrWhiteSpace(YtDlpPath) ? null : YtDlpPath.Trim().Trim('"');
        return this;
    }

    /// <summary>Kullanıcıya gösterilecek doğrulama hataları (boşsa geçerli). <see cref="Normalize"/>'dan ÖNCE çağrılmalıdır.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (ProxyMode == ProxyMode.Manual && !TryCreateProxy(out _, out var proxyError))
        {
            errors.Add(proxyError!);
        }

        if (GlobalSpeedLimitEnabled && GlobalSpeedLimitBytesPerSecond is not > 0)
        {
            errors.Add("Küresel hız sınırı açıkken pozitif bir değer girin.");
        }

        if (ScheduleEnabled && ScheduleStart is null && ScheduleStop is null)
        {
            errors.Add("Başlama veya durma saati girin.");
        }

        if (ScheduleEnabled && Days == ScheduleDays.None)
        {
            errors.Add("En az bir gün seçin");
        }

        if (!string.IsNullOrWhiteSpace(DefaultFolder) && !Path.IsPathFullyQualified(DefaultFolder.Trim()))
        {
            errors.Add("Varsayılan klasör tam bir yol olmalı (ör. C:\\Users\\...\\Downloads).");
        }

        if (!string.IsNullOrWhiteSpace(FfmpegPath))
        {
            if (!IsValidFfmpegPath(FfmpegPath))
            {
                errors.Add("ffmpeg yolu, ffmpeg.exe dosyasının tam yolu olmalı (ör. C:\\Tools\\ffmpeg\\bin\\ffmpeg.exe); boş bırakılabilir.");
            }
        }

        if (!string.IsNullOrWhiteSpace(YtDlpPath) && !IsValidYtDlpPath(YtDlpPath))
        {
            errors.Add("yt-dlp yolu, yt-dlp.exe dosyasının tam yolu olmalı (ör. C:\\Tools\\yt-dlp\\yt-dlp.exe); boş bırakılabilir.");
        }

        if (Categories.IsDefaultOrEmpty)
        {
            errors.Add("En az bir indirme kategorisi olmalı.");
        }
        else
        {
            for (var i = 0; i < Categories.Length; i++)
            {
                if (!DownloadCategories.IsValidName(Categories[i].Name))
                {
                    errors.Add($"{i + 1}. kategori adı geçerli bir klasör adı olmalı.");
                }
            }
        }

        return errors;
    }

    /// <summary>ffmpeg yolu kuralı: tam yol ve dosya adı <c>ffmpeg.exe</c> (Validate ve diskten yükleme aynı kuralı kullanır).</summary>
    public static bool IsValidFfmpegPath(string? path)
    {
        var trimmed = path?.Trim().Trim('"');
        return !string.IsNullOrEmpty(trimmed) && Path.IsPathFullyQualified(trimmed)
            && string.Equals(Path.GetFileName(trimmed), "ffmpeg.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>yt-dlp yolu kuralı: tam yol ve dosya adı <c>yt-dlp.exe</c> (Validate ve diskten yükleme aynı kuralı kullanır).</summary>
    public static bool IsValidYtDlpPath(string? path)
    {
        var trimmed = path?.Trim().Trim('"');
        return !string.IsNullOrEmpty(trimmed) && Path.IsPathFullyQualified(trimmed)
            && string.Equals(Path.GetFileName(trimmed), "yt-dlp.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Yeni indirmelere verilecek proxy ayarı (geçersizse Sistem'e düşer).</summary>
    public ProxySettings CreateProxySettings() => TryCreateProxy(out var proxy, out _) ? proxy : ProxySettings.System;

    /// <summary>Proxy ayarını üretir; elle moddaki geçersiz adres için hata metni döner.</summary>
    public bool TryCreateProxy(out ProxySettings proxy, out string? error)
    {
        error = null;
        switch (ProxyMode)
        {
            case ProxyMode.None:
                proxy = ProxySettings.None;
                return true;
            case ProxyMode.Manual:
                if (string.IsNullOrWhiteSpace(ProxyAddress)
                    || !Uri.TryCreate(ProxyAddress.Trim(), UriKind.Absolute, out var address)
                    || address.Scheme is not ("http" or "https")
                    || string.IsNullOrEmpty(address.Host))
                {
                    proxy = ProxySettings.System;
                    error = "Proxy adresi http:// veya https:// ile başlayan geçerli bir adres olmalı (ör. http://127.0.0.1:8080).";
                    return false;
                }

                proxy = ProxySettings.Manual(address, string.IsNullOrEmpty(ProxyUser) ? null : ProxyUser, ProxyPassword);
                return true;
            default:
                proxy = ProxySettings.System;
                return true;
        }
    }

    /// <summary>Çalışırken uygulanabilen ayarları yöneticiye verir: eşzamanlı indirme, host bütçesi, küresel hız sınırı, kategoriler ve ffmpeg yolu.</summary>
    public void ApplyTo(DownloadManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        manager.SetDownloadCategories(CategorizeDownloads ? Categories : []);
        manager.SetMaxConcurrentDownloads(MaxConcurrentDownloads);
        manager.SetHostConnectionBudget(HostConnectionBudget);
        manager.SetGlobalSpeedLimit(GlobalSpeedLimitEnabled ? GlobalSpeedLimitBytesPerSecond : null);
        manager.SetFfmpegPath(FfmpegPath);
        manager.SetYtDlpPath(YtDlpPath);
    }

    private static string? SanitizeUserAgent(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Başlık enjeksiyonu (CR/LF) ve denetim karakterleri atılır.
        var cleaned = string.Concat(value.Where(static c => !char.IsControl(c))).Trim();
        if (cleaned.Length > MaxUserAgentLength)
        {
            cleaned = cleaned[..MaxUserAgentLength];
        }

        return cleaned.Length == 0 ? null : cleaned;
    }
}
