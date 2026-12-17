using System.Security;
using Pdm.Migration;

namespace Pdm.Integration;

/// <summary>"Windows ile başlat" Run değerinin saklandığı yer (Desktop'ta HKCU\...\Run; testlerde sahte).</summary>
public interface IRunValueStore
{
    /// <summary>Değer yoksa null.</summary>
    string? Get(string name);

    void Set(string name, string value);

    /// <summary>Değer yoksa sessizce döner.</summary>
    void Delete(string name);
}

/// <summary>Run değeri komut satırı ve eşitleme mantığı (saf; kayıt defterine dokunmaz).</summary>
public static class StartupRegistration
{
    public const string ValueName = "PDM";

    /// <summary>Eski ad (BoltFetch) altında yazılmış Run değeri; açılışta silinir (bkz. <see cref="Apply"/>).</summary>
    public const string LegacyValueName = LegacyNames.RunValueName;

    public const string MinimizedFlag = "--minimized";

    /// <summary><c>"C:\yol\PDM.exe" --minimized</c> (yol her zaman tırnaklı).</summary>
    public static string BuildCommand(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || exePath.Contains('"'))
        {
            throw new ArgumentException("Geçersiz çalıştırılabilir yol.", nameof(exePath));
        }

        return $"\"{exePath}\" {MinimizedFlag}";
    }

    private static void DeleteLegacy(IRunValueStore store)
    {
        if (store.Get(LegacyValueName) is not null)
        {
            store.Delete(LegacyValueName);
        }
    }

    /// <summary>
    /// Ayarı kayıt deposuyla eşitler. Kapalıyken değer yoksa hiçbir şey yazılmaz/silinmez; varsa silinir.
    /// Açıkken değer yoksa ya da farklıysa yazılır. Hata olursa kısa kullanıcı mesajı döner (istisna fırlatmaz); başarıda null.
    /// </summary>
    public static string? Apply(IRunValueStore store, bool enabled, string? exePath)
    {
        ArgumentNullException.ThrowIfNull(store);
        try
        {
            if (!enabled)
            {
                DeleteLegacy(store);
                if (store.Get(ValueName) is not null)
                {
                    store.Delete(ValueName);
                }

                return null;
            }

            if (string.IsNullOrWhiteSpace(exePath))
            {
                return "Windows ile başlat ayarlanamadı: çalıştırılabilir dosya yolu belirlenemedi.";
            }

            var command = BuildCommand(exePath);
            if (!string.Equals(store.Get(ValueName), command, StringComparison.OrdinalIgnoreCase))
            {
                store.Set(ValueName, command);
            }

            DeleteLegacy(store);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException)
        {
            return "Windows ile başlat ayarı kaydedilemedi: " + ex.Message;
        }
    }
}
