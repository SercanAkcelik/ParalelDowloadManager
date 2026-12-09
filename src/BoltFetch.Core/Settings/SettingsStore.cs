using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BoltFetch.Models;
using BoltFetch.Queue;

namespace BoltFetch.Settings;

/// <summary><see cref="SettingsStore.Load"/> sonucu.</summary>
/// <param name="Settings">Normalize edilmiş ayarlar (sorun varsa varsayılanlar).</param>
/// <param name="Warning">Kullanıcıya gösterilebilecek uyarı (bozuk dosya yedeklendi, okunamadı vb.); sorun yoksa null.</param>
public sealed record SettingsLoadResult(AppSettings Settings, string? Warning);

/// <summary>
/// <c>settings.json</c> deposu: Source Generator JSON, temp + <c>File.Move</c> atomik yazım. Proxy kullanıcı adı ve parolası dosyaya
/// yalnız <see cref="ISecretProtector"/> ile korunmuş tek blok olarak yazılır; koruyucu yoksa kaydedilmez ve
/// <see cref="AppSettings.ProxyCredentialsUnavailable"/> işaretlenir.
/// </summary>
public sealed class SettingsStore
{
    private readonly ISecretProtector? _protector;
    private readonly TimeProvider _time;
    private static readonly Lock SettingsLock = new();

    /// <param name="path">Dosya yolu; null → <see cref="DefaultPath"/>.</param>
    /// <param name="protector">Sır koruyucu; null → <see cref="SecretProtector.CreateDefault"/> (Windows'ta DPAPI).</param>
    /// <param name="disableDefaultProtector">true ise <paramref name="protector"/> null olsa bile varsayılan seçilmez (testler).</param>
    public SettingsStore(string? path = null, ISecretProtector? protector = null, bool disableDefaultProtector = false, TimeProvider? time = null)
    {
        Path = path ?? DefaultPath();
        _protector = protector ?? (disableDefaultProtector ? null : SecretProtector.CreateDefault());
        _time = time ?? TimeProvider.System;
    }

    public string Path { get; }

    /// <summary><c>%LOCALAPPDATA%\BoltFetch\settings.json</c></summary>
    public static string DefaultPath() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoltFetch", "settings.json");

    /// <summary>
    /// Ayarları okur. Dosya yoksa varsayılanlar; bozuk ya da desteklenmeyen sürümlüyse <c>.bad-…</c> olarak yedeklenir ve varsayılanlar
    /// döner; okunamıyorsa (kilit vb.) varsayılanlar + uyarı (dosya ezilmez, çağıran kaydetmedikçe). Hiçbir durumda istisna fırlatmaz.
    /// </summary>
    public SettingsLoadResult Load()
    {
        lock (SettingsLock)
        {
            if (!File.Exists(Path))
            {
                return new SettingsLoadResult(new AppSettings { LoadedAutoRegisterBrowser = true }, null);
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new SettingsLoadResult(new AppSettings { LoadedAutoRegisterBrowser = true },
                    "Ayar dosyası okunamadı (varsayılanlar kullanılıyor): " + ex.Message);
            }

            try
            {
                if (ParseFile(bytes) is { } file)
                {
                    if (file is { FormatVersion: 1, DefaultConnections: 4 })
                    {
                        file.DefaultConnections = 8;
                        file.FormatVersion = SettingsFile.CurrentFormatVersion;
                        try
                        {
                            WriteFile(file);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            return new SettingsLoadResult(FromFile(file), "Ayar dosyası yeni biçime yazılamadı: " + ex.Message);
                        }
                    }

                    return new SettingsLoadResult(FromFile(file), null);
                }
            }
            catch (JsonException)
            {
            }
            catch (InvalidOperationException)
            {
            }

            var backup = BackupBadFile();
            return new SettingsLoadResult(
                new AppSettings { LoadedAutoRegisterBrowser = true },
                backup is null
                    ? "Ayar dosyası bozuk ya da desteklenmeyen sürümde; varsayılanlar kullanılıyor."
                    : $"Ayar dosyası bozuk ya da desteklenmeyen sürümde; yedeği alındı ({System.IO.Path.GetFileName(backup)}), varsayılanlar kullanılıyor.");
        }
    }

    /// <summary>Normalize edilmiş kopyayı atomik yazar (kaydedilen değerleri döndürür; parametre değiştirilmez). G/Ç hatasında istisna fırlatır.</summary>
    public AppSettings Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.Clone().Normalize();
        lock (SettingsLock)
        {
            // Tarayıcı düğmeleri kendi tercihini hemen kaydeder. Daha önce açılmış bir ayar kopyası bunu ezmesin.
            if (normalized.LoadedAutoRegisterBrowser == normalized.AutoRegisterBrowser && ReadCurrentFile() is { } current)
            {
                normalized.AutoRegisterBrowser = current.AutoRegisterBrowser;
            }

            var file = ToFile(normalized, out var credentialsUnavailable);
            normalized.ProxyCredentialsUnavailable = credentialsUnavailable;
            WriteFile(file);
            normalized.LoadedAutoRegisterBrowser = normalized.AutoRegisterBrowser;
        }

        return normalized;
    }

    /// <summary>Tarayıcı düğmesinin tercihini diğer ayarlara dokunmadan hemen kaydeder.</summary>
    public void SaveBrowserAutoRegistration(bool enabled)
    {
        lock (SettingsLock)
        {
            var file = ReadCurrentFile() ?? new SettingsFile();
            file.AutoRegisterBrowser = enabled;
            WriteFile(file);
        }
    }

    private SettingsFile? ReadCurrentFile()
    {
        try
        {
            return ParseFile(File.ReadAllBytes(Path));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return null;
        }
    }

    private static SettingsFile? ParseFile(ReadOnlySpan<byte> json)
    {
        var bom = Encoding.UTF8.Preamble;
        var file = JsonSerializer.Deserialize(
            json.StartsWith(bom) ? json[bom.Length..] : json, SettingsJsonContext.Default.SettingsFile);
        return file is { FormatVersion: 1 or SettingsFile.CurrentFormatVersion } ? file : null;
    }

    private void WriteFile(SettingsFile file)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(file, SettingsJsonContext.Default.SettingsFile);
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = Path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tmp, Path, overwrite: true);
                break;
            }
            catch (Exception ex) when (attempt < 8 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(10 * attempt);
            }
        }
    }

    private SettingsFile ToFile(AppSettings s, out bool credentialsUnavailable)
    {
        var file = new SettingsFile
        {
            DefaultFolder = s.DefaultFolder,
            DefaultConnections = s.DefaultConnections,
            MaxConcurrentDownloads = s.MaxConcurrentDownloads,
            HostConnectionBudget = s.HostConnectionBudget,
            GlobalSpeedLimitBytesPerSecond = s.GlobalSpeedLimitBytesPerSecond,
            GlobalSpeedLimitEnabled = s.GlobalSpeedLimitEnabled,
            ProxyMode = s.ProxyMode,
            ProxyAddress = s.ProxyAddress,
            HttpVersion = s.HttpVersion,
            UserAgent = s.UserAgent,
            FfmpegPath = s.FfmpegPath,
            YtDlpPath = s.YtDlpPath,
            YouTubeNoticeShown = s.YouTubeNoticeShown,
            ComputeHash = s.ComputeHash,
            MonitorClipboard = s.MonitorClipboard,
            StartWithWindows = s.StartWithWindows,
            AutoRegisterBrowser = s.AutoRegisterBrowser,
            ShowCompletionDialog = s.ShowCompletionDialog,
            CloseToTray = s.CloseToTray,
            TrayHintShown = s.TrayHintShown,
            ScheduleEnabled = s.ScheduleEnabled,
            ScheduleStart = s.ScheduleStart,
            ScheduleStop = s.ScheduleStop,
            Days = s.Days,
            OnQueueComplete = s.OnQueueComplete,
            PreventSleepWhileDownloading = s.PreventSleepWhileDownloading,
            CategorizeDownloads = s.CategorizeDownloads,
            DuplicateInListAction = s.DuplicateInListAction,
            ExistingFileAction = s.ExistingFileAction,
            Categories = s.Categories,
        };
        credentialsUnavailable = s.ProxyCredentialsUnavailable;
        if (s.ProxyUser is not null || s.ProxyPassword is not null)
        {
            credentialsUnavailable = true; // başarıyla korunursa aşağıda false olur
            if (_protector is not null)
            {
                var payload = new ProxyCredentialPayload { User = s.ProxyUser, Password = s.ProxyPassword };
                var json = JsonSerializer.SerializeToUtf8Bytes(payload, SettingsJsonContext.Default.ProxyCredentialPayload);
                try
                {
                    file.ProtectedProxyCredentials = Convert.ToBase64String(_protector.Protect(json));
                    credentialsUnavailable = false;
                }
                catch (CryptographicException)
                {
                    file.ProtectedProxyCredentials = null;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(json);
                }
            }
        }

        file.ProxyCredentialsUnavailable = credentialsUnavailable;
        return file;
    }

    private AppSettings FromFile(SettingsFile f)
    {
        var s = new AppSettings
        {
            DefaultFolder = f.DefaultFolder,
            DefaultConnections = f.DefaultConnections,
            MaxConcurrentDownloads = f.MaxConcurrentDownloads,
            HostConnectionBudget = f.HostConnectionBudget,
            GlobalSpeedLimitBytesPerSecond = f.GlobalSpeedLimitBytesPerSecond,
            GlobalSpeedLimitEnabled = f.GlobalSpeedLimitEnabled,
            ProxyMode = f.ProxyMode,
            ProxyAddress = f.ProxyAddress,
            HttpVersion = f.HttpVersion,
            UserAgent = f.UserAgent,
            FfmpegPath = AppSettings.IsValidFfmpegPath(f.FfmpegPath) ? f.FfmpegPath : null, // bozuk/elle düzenlenmiş dosya: yok sayılır
            YtDlpPath = AppSettings.IsValidYtDlpPath(f.YtDlpPath) ? f.YtDlpPath : null,
            YouTubeNoticeShown = f.YouTubeNoticeShown,
            ComputeHash = f.ComputeHash,
            MonitorClipboard = f.MonitorClipboard,
            StartWithWindows = f.StartWithWindows,
            AutoRegisterBrowser = f.AutoRegisterBrowser,
            LoadedAutoRegisterBrowser = f.AutoRegisterBrowser,
            ShowCompletionDialog = f.ShowCompletionDialog,
            CloseToTray = f.CloseToTray,
            TrayHintShown = f.TrayHintShown,
            ScheduleEnabled = f.ScheduleEnabled,
            ScheduleStart = f.ScheduleStart,
            ScheduleStop = f.ScheduleStop,
            Days = f.Days,
            OnQueueComplete = f.OnQueueComplete,
            PreventSleepWhileDownloading = f.PreventSleepWhileDownloading,
            CategorizeDownloads = f.CategorizeDownloads,
            DuplicateInListAction = f.DuplicateInListAction,
            ExistingFileAction = f.ExistingFileAction,
            Categories = f.Categories ?? DownloadCategories.Defaults,
            ProxyCredentialsUnavailable = f.ProxyCredentialsUnavailable,
        };

        var lost = false;
        if (f.ProtectedProxyCredentials is { } blob)
        {
            try
            {
                if (_protector is null)
                {
                    throw new CryptographicException("Sır koruyucu yok.");
                }

                var json = _protector.Unprotect(Convert.FromBase64String(blob));
                try
                {
                    var payload = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.ProxyCredentialPayload)
                        ?? throw new JsonException("Boş kimlik bilgisi bloğu.");
                    s.ProxyUser = payload.User;
                    s.ProxyPassword = payload.Password;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(json);
                }
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
            {
                lost = true; // başka kullanıcı/makine ya da bozuk veri: parola boş + işaret
            }
        }

        // Normalize, kimlik bilgisi yoksa işareti korur; çözülemediyse işaret kesin true.
        s.Normalize();
        if (lost)
        {
            s.ProxyCredentialsUnavailable = true;
        }

        return s;
    }

    private string? BackupBadFile()
    {
        var stamp = _time.GetUtcNow().ToString("yyyyMMdd'T'HHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
        for (var n = 0; n < 100; n++)
        {
            var target = $"{Path}.bad-{stamp}" + (n == 0 ? string.Empty : $"-{n}");
            if (File.Exists(target))
            {
                continue;
            }

            try
            {
                File.Move(Path, target);
                return target;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null; // yedeklenemiyorsa açılış yine çökmesin; sonraki kayıt dosyayı ezer
            }
        }

        return null;
    }
}

/// <summary>Diske yazılan biçim. Proxy kimlik bilgisi yalnız <see cref="ProtectedProxyCredentials"/> içindedir.</summary>
internal sealed class SettingsFile
{
    public const int CurrentFormatVersion = 2;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public string? DefaultFolder { get; set; }

    public int DefaultConnections { get; set; } = 8;

    public int MaxConcurrentDownloads { get; set; } = 3;

    public int HostConnectionBudget { get; set; } = 8;

    public long? GlobalSpeedLimitBytesPerSecond { get; set; }

    public bool GlobalSpeedLimitEnabled { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<ProxyMode>))]
    public ProxyMode ProxyMode { get; set; }

    public string? ProxyAddress { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<HttpVersionPreference>))]
    public HttpVersionPreference HttpVersion { get; set; } = HttpVersionPreference.Http2;

    public string? UserAgent { get; set; }

    /// <summary>Biçim sürümü artırılmadan eklendi: eski dosyada yoksa null (ffmpeg kurulum klasörü ve PATH aranır).</summary>
    public string? FfmpegPath { get; set; }

    /// <summary>Biçim sürümü artırılmadan eklendi: eski dosyada yoksa null/false.</summary>
    public string? YtDlpPath { get; set; }

    public bool YouTubeNoticeShown { get; set; }

    public bool ComputeHash { get; set; }

    public bool MonitorClipboard { get; set; }

    public bool StartWithWindows { get; set; }

    public bool AutoRegisterBrowser { get; set; } = true;

    /// <summary>Biçim sürümü artırılmadan eklendi: eski dosyada yoksa varsayılan true okunur.</summary>
    public bool ShowCompletionDialog { get; set; } = true;

    public bool CloseToTray { get; set; } = true;

    public bool TrayHintShown { get; set; }

    public bool ScheduleEnabled { get; set; }

    public TimeOnly? ScheduleStart { get; set; }

    public TimeOnly? ScheduleStop { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<ScheduleDays>))]
    public ScheduleDays Days { get; set; } = ScheduleDays.All;

    [JsonConverter(typeof(JsonStringEnumConverter<QueueCompletionAction>))]
    public QueueCompletionAction OnQueueComplete { get; set; }

    public bool PreventSleepWhileDownloading { get; set; } = true;

    public bool CategorizeDownloads { get; set; } = true;

    /// <summary>Biçim sürümü artırılmadan eklendi: eski dosyada yoksa Ask.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<DuplicateInListAction>))]
    public DuplicateInListAction DuplicateInListAction { get; set; }

    /// <summary>Biçim sürümü artırılmadan eklendi: eski dosyada yoksa Ask.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<ExistingFileAction>))]
    public ExistingFileAction ExistingFileAction { get; set; }

    public ImmutableArray<DownloadCategory>? Categories { get; set; }

    /// <summary>Korumalı (DPAPI) <see cref="ProxyCredentialPayload"/> (base64); yoksa null.</summary>
    public string? ProtectedProxyCredentials { get; set; }

    /// <summary>Kimlik bilgisi vardı ama kaydedilemedi (koruyucu yok) ya da çözülemedi.</summary>
    public bool ProxyCredentialsUnavailable { get; set; }
}

/// <summary>Şifrelenen kısım.</summary>
internal sealed class ProxyCredentialPayload
{
    public string? User { get; set; }

    public string? Password { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SettingsFile))]
[JsonSerializable(typeof(ProxyCredentialPayload))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
