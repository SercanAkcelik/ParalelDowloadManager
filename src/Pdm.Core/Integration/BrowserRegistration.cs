using System.Security;
using System.Text.Json;
using Pdm.Migration;
using Pdm.NativeMessaging;

namespace Pdm.Integration;

/// <summary>
/// Tarayıcı native messaging kayıt defteri soyutlaması (üretimde HKCU; testlerde sahte).
/// Anahtar yolları HKCU'ya göredir, ör. <c>Software\Google\Chrome\NativeMessagingHosts\com.pdm.host</c>.
/// </summary>
public interface IBrowserRegistryStore
{
    /// <summary>Anahtarın varsayılan (adsız) değeri; anahtar/değer yoksa null.</summary>
    string? GetDefaultValue(string subKeyPath);

    void SetDefaultValue(string subKeyPath, string value);

    /// <summary>Anahtarı (altıyla) siler; yoksa sessizce döner.</summary>
    void DeleteSubKeyTree(string subKeyPath);
}

public enum BrowserRegistrationState
{
    /// <summary>Hiçbir kayıt yok.</summary>
    NotRegistered,

    /// <summary>Chrome, Edge ve Firefox anahtarları ve manifestleri geçerli.</summary>
    Registered,

    /// <summary>Kısmi/eski (yanlış yol, eksik anahtar ya da manifest).</summary>
    NeedsRepair,
}

/// <summary>
/// Tarayıcı entegrasyonu kaydı: <c>%LOCALAPPDATA%\PDM\native-host</c> altında manifestler ve HKCU altında
/// Chrome, Edge ve Firefox <c>NativeMessagingHosts</c> anahtarları (yönetici gerekmez). Kaldırma idempotenttir.
/// </summary>
public sealed class BrowserRegistration(IBrowserRegistryStore store, string manifestDirectory, string hostExePath)
{
    public const string ManifestFileName = BrowserExtension.HostName + ".json";
    public const string FirefoxManifestFileName = BrowserExtension.HostName + ".firefox.json";
    public const string FirefoxRegistryKeyPath = @"Software\Mozilla\NativeMessagingHosts\" + BrowserExtension.HostName;

    /// <summary>Chrome ve Edge'in ortak manifestini kullanan anahtarlar.</summary>
    public static readonly string[] RegistryKeyPaths =
    [
        @"Software\Google\Chrome\NativeMessagingHosts\" + BrowserExtension.HostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + BrowserExtension.HostName,
    ];

    /// <summary>Varsayılan manifest klasörü: <c>%LOCALAPPDATA%\PDM\native-host</c>.</summary>
    public static string DefaultManifestDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PDM", "native-host");

    /// <summary>Eski ada (<c>com.boltfetch.host</c>) ait HKCU anahtarları: Chrome, Edge, Firefox. Yalnız geçiş için.</summary>
    public static readonly string[] LegacyRegistryKeyPaths =
    [
        @"Software\Google\Chrome\NativeMessagingHosts\" + LegacyNames.BrowserHostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + LegacyNames.BrowserHostName,
        @"Software\Mozilla\NativeMessagingHosts\" + LegacyNames.BrowserHostName,
    ];

    public string ManifestPath => Path.Combine(manifestDirectory, ManifestFileName);

    public string FirefoxManifestPath => Path.Combine(manifestDirectory, FirefoxManifestFileName);

    /// <summary>Manifest JSON'u (BOM'suz UTF-8): name, description, path, type=stdio, allowed_origins.</summary>
    public static byte[] BuildManifest(string hostExePath) =>
        BuildManifest(hostExePath, "allowed_origins", BrowserExtension.Origin);

    private static byte[] BuildFirefoxManifest(string hostExePath) =>
        BuildManifest(hostExePath, "allowed_extensions", BrowserExtension.FirefoxId);

    private static byte[] BuildManifest(string hostExePath, string allowListProperty, string extension)
    {
        if (string.IsNullOrWhiteSpace(hostExePath) || !Path.IsPathFullyQualified(hostExePath))
        {
            throw new ArgumentException("Host yolu mutlak olmalı.", nameof(hostExePath));
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("name", BrowserExtension.HostName);
            writer.WriteString("description", "PDM tarayıcı entegrasyonu");
            writer.WriteString("path", hostExePath);
            writer.WriteString("type", "stdio");
            writer.WriteStartArray(allowListProperty);
            writer.WriteStringValue(extension);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Manifestleri yazar ve tarayıcı anahtarlarını ilgili manifestlere yönlendirir.</summary>
    public string? Register()
    {
        try
        {
            if (!File.Exists(hostExePath))
            {
                return "PDM.NativeHost.exe bulunamadı: " + hostExePath;
            }

            var manifest = BuildManifest(hostExePath);
            Directory.CreateDirectory(manifestDirectory);
            File.WriteAllBytes(ManifestPath, manifest);
            File.WriteAllBytes(FirefoxManifestPath, BuildFirefoxManifest(hostExePath));
            foreach (var key in RegistryKeyPaths)
            {
                store.SetDefaultValue(key, ManifestPath);
            }
            store.SetDefaultValue(FirefoxRegistryKeyPath, FirefoxManifestPath);

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            return "Tarayıcı kaydı yapılamadı: " + ex.Message;
        }
    }

    private static readonly string[] LegacyManifestFileNames =
        [LegacyNames.BrowserHostName + ".json", LegacyNames.BrowserHostName + ".firefox.json"];

    private void DeleteLegacyKeys()
    {
        foreach (var key in LegacyRegistryKeyPaths)
        {
            store.DeleteSubKeyTree(key);
        }
    }

    /// <summary>
    /// Eski ad geçişi: eski <c>com.boltfetch.host</c> anahtarlarından biri varsa yeni kaydı yazar (gerekirse) ve eski anahtarları siler.
    /// Yeni kayıt yapılamazsa (ör. host exe yok) eski anahtarlar yerinde kalır ve hata döner; sonraki açılışta yeniden denenir.
    /// Eski manifest dosyaları eski veri klasöründe bırakılır. Eski kayıt yoksa hiçbir şey yapmaz (idempotent).
    /// </summary>
    public string? MigrateLegacyRegistration()
    {
        try
        {
            if (!LegacyRegistryKeyPaths.Any(k => store.GetDefaultValue(k) is not null))
            {
                return null;
            }

            // Her zaman (idempotent) yeniden kaydedilir: Register host exe'nin varlığını doğrular, yazma başarısızsa eski anahtarlar kalır.
            if (Register() is { } error)
            {
                return error;
            }

            DeleteLegacyKeys();
            foreach (var name in LegacyManifestFileNames)
            {
                var path = Path.Combine(manifestDirectory, name);
                if (File.Exists(path))
                {
                    File.Delete(path); // eski veri klasöründen kopyalanmış artık manifest
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            return "Eski tarayıcı kaydı taşınamadı: " + ex.Message;
        }
    }

    /// <summary>Tarayıcı anahtarlarını ve manifestleri siler (yoksa sessiz).</summary>
    public string? Unregister()
    {
        try
        {
            foreach (var key in RegistryKeyPaths)
            {
                store.DeleteSubKeyTree(key);
            }

            store.DeleteSubKeyTree(FirefoxRegistryKeyPath);

            DeleteLegacyKeys();

            if (Directory.Exists(manifestDirectory))
            {
                File.Delete(ManifestPath);
                File.Delete(FirefoxManifestPath);
                if (!Directory.EnumerateFileSystemEntries(manifestDirectory).Any())
                {
                    Directory.Delete(manifestDirectory);
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            return "Tarayıcı kaydı kaldırılamadı: " + ex.Message;
        }
    }

    public BrowserRegistrationState GetState()
    {
        try
        {
            var keys = RegistryKeyPaths.Select(store.GetDefaultValue).ToArray();
            var firefoxKey = store.GetDefaultValue(FirefoxRegistryKeyPath);
            var manifestExists = File.Exists(ManifestPath);
            var firefoxManifestExists = File.Exists(FirefoxManifestPath);
            if (keys.All(k => k is null) && firefoxKey is null && !manifestExists && !firefoxManifestExists)
            {
                return BrowserRegistrationState.NotRegistered;
            }

            var good = manifestExists
                && firefoxManifestExists
                && keys.All(k => string.Equals(k, ManifestPath, StringComparison.OrdinalIgnoreCase))
                && string.Equals(firefoxKey, FirefoxManifestPath, StringComparison.OrdinalIgnoreCase)
                && File.ReadAllBytes(ManifestPath).AsSpan().SequenceEqual(BuildManifest(hostExePath))
                && File.ReadAllBytes(FirefoxManifestPath).AsSpan().SequenceEqual(BuildFirefoxManifest(hostExePath));
            return good ? BrowserRegistrationState.Registered : BrowserRegistrationState.NeedsRepair;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            return BrowserRegistrationState.NeedsRepair;
        }
    }

    /// <summary>
    /// <c>--register-browser</c> / <c>--unregister-browser</c> (tek başına; isteğe bağlı <c>--silent</c> = sonuç kutusu gösterme).
    /// Başka her şey için false.
    /// </summary>
    public static bool TryParseCommand(string[] args, out bool register, out bool silent)
    {
        register = false;
        silent = false;
        if (args.Length is < 1 or > 2)
        {
            return false;
        }

        if (args.Length == 2)
        {
            if (args[1] != "--silent")
            {
                return false;
            }

            silent = true;
        }

        switch (args[0])
        {
            case "--register-browser":
                register = true;
                return true;
            case "--unregister-browser":
                return true;
            default:
                silent = false;
                return false;
        }
    }
}
