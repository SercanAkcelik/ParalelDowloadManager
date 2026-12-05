using System.Security;
using System.Text.Json;
using BoltFetch.NativeMessaging;

namespace BoltFetch.Integration;

/// <summary>
/// Tarayıcı native messaging kayıt defteri soyutlaması (üretimde HKCU; testlerde sahte).
/// Anahtar yolları HKCU'ya göredir, ör. <c>Software\Google\Chrome\NativeMessagingHosts\com.boltfetch.host</c>.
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

    /// <summary>Chrome ve Edge anahtarları + manifest geçerli.</summary>
    Registered,

    /// <summary>Kısmi/eski (yanlış yol, eksik anahtar ya da manifest).</summary>
    NeedsRepair,
}

/// <summary>
/// Tarayıcı entegrasyonu kaydı: manifest <c>%LOCALAPPDATA%\BoltFetch\native-host\com.boltfetch.host.json</c> ve HKCU altında
/// Chrome + Edge <c>NativeMessagingHosts</c> anahtarları (yönetici gerekmez). Kaldırma idempotenttir.
/// </summary>
public sealed class BrowserRegistration(IBrowserRegistryStore store, string manifestDirectory, string hostExePath)
{
    public const string ManifestFileName = BrowserExtension.HostName + ".json";

    public static readonly string[] RegistryKeyPaths =
    [
        @"Software\Google\Chrome\NativeMessagingHosts\" + BrowserExtension.HostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + BrowserExtension.HostName,
    ];

    /// <summary>Varsayılan manifest klasörü: <c>%LOCALAPPDATA%\BoltFetch\native-host</c>.</summary>
    public static string DefaultManifestDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoltFetch", "native-host");

    public string ManifestPath => Path.Combine(manifestDirectory, ManifestFileName);

    /// <summary>Manifest JSON'u (BOM'suz UTF-8): name, description, path, type=stdio, allowed_origins.</summary>
    public static byte[] BuildManifest(string hostExePath)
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
            writer.WriteString("description", "BoltFetch tarayıcı entegrasyonu");
            writer.WriteString("path", hostExePath);
            writer.WriteString("type", "stdio");
            writer.WriteStartArray("allowed_origins");
            writer.WriteStringValue(BrowserExtension.Origin);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Manifesti yazar ve iki tarayıcı anahtarını ona yönlendirir. Hata olursa kısa kullanıcı mesajı, başarıda null.</summary>
    public string? Register()
    {
        try
        {
            if (!File.Exists(hostExePath))
            {
                return "BoltFetch.NativeHost.exe bulunamadı: " + hostExePath;
            }

            var manifest = BuildManifest(hostExePath);
            Directory.CreateDirectory(manifestDirectory);
            File.WriteAllBytes(ManifestPath, manifest);
            foreach (var key in RegistryKeyPaths)
            {
                store.SetDefaultValue(key, ManifestPath);
            }

            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            return "Tarayıcı kaydı yapılamadı: " + ex.Message;
        }
    }

    /// <summary>İki anahtarı ve manifesti siler (yoksa sessiz). Hata olursa mesaj, başarıda null.</summary>
    public string? Unregister()
    {
        try
        {
            foreach (var key in RegistryKeyPaths)
            {
                store.DeleteSubKeyTree(key);
            }

            if (File.Exists(ManifestPath))
            {
                File.Delete(ManifestPath);
            }

            if (Directory.Exists(manifestDirectory) && !Directory.EnumerateFileSystemEntries(manifestDirectory).Any())
            {
                Directory.Delete(manifestDirectory);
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
            var manifestExists = File.Exists(ManifestPath);
            if (keys.All(k => k is null) && !manifestExists)
            {
                return BrowserRegistrationState.NotRegistered;
            }

            var good = manifestExists
                && keys.All(k => string.Equals(k, ManifestPath, StringComparison.OrdinalIgnoreCase))
                && File.ReadAllBytes(ManifestPath).AsSpan().SequenceEqual(BuildManifest(hostExePath));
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
