using System.Text;

namespace BoltFetch.Storage;

/// <summary>
/// Mark-of-the-Web: internetten inen dosyaya Windows'ta <c>:Zone.Identifier</c> alternatif veri akışı yazar
/// (SmartScreen/Office korumalı görünüm bunu kullanır). Yalnız Windows (NTFS); hata indirmeyi düşürmez.
/// </summary>
internal static class MarkOfTheWeb
{
    internal const string StreamSuffix = ":Zone.Identifier";

    /// <summary>İçerik: <c>ZoneId=3</c> (Internet) ve sorgu/kullanıcı bilgisi içermeyen <c>HostUrl</c>.</summary>
    internal static string BuildContent(Uri source)
    {
        var hostUrl = new UriBuilder(source) { UserName = string.Empty, Password = string.Empty, Query = string.Empty, Fragment = string.Empty }.Uri.GetLeftPart(UriPartial.Path);
        return $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={hostUrl}\r\n";
    }

    /// <summary>İşaretler. Windows değilse ya da yazılamazsa (FAT/ReFS vb., izin) kısa bir uyarı metni döner; başarıda null.</summary>
    internal static string? TryWrite(string filePath, Uri source)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            File.WriteAllText(PathHelper.ToLongPath(filePath) + StreamSuffix, BuildContent(source), new UTF8Encoding(false));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return $"Mark-of-the-Web (Zone.Identifier) yazılamadı: {ex.Message}";
        }
    }
}
