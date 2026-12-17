namespace Pdm.Migration;

/// <summary>
/// Ürünün eski adı (BoltFetch) ile bıraktığı kalıcı izler. Yalnız geçiş kodu ve geriye uyumluluk içindir;
/// yeni kod bu adları yazmaz.
/// </summary>
public static class LegacyNames
{
    /// <summary>Eski veri klasörü: <c>%LOCALAPPDATA%\BoltFetch</c>.</summary>
    public const string DataDirectory = "BoltFetch";

    /// <summary>Eski native messaging host adı.</summary>
    public const string BrowserHostName = "com.boltfetch.host";

    /// <summary>Eski "Windows ile başlat" Run değeri adı.</summary>
    public const string RunValueName = "BoltFetch";

    /// <summary>Eski yt-dlp hazırlık klasörü öneki (<c>.boltfetch-&lt;kimlik&gt;</c>).</summary>
    public const string YouTubeStagingPrefix = ".boltfetch-";
}
