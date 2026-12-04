using System.IO;
using System.Windows;
using BoltFetch.Integration;

namespace BoltFetch.Desktop.Services;

/// <summary>Sürükle-bırak verisinden URL çıkarır (biçim ayrıştırma Core'dadır; burada yalnız veri/dosya okuma).</summary>
public static class DropData
{
    /// <summary>Bırakılan <c>.url</c> dosyası için okuma sınırı; büyük dosya atlanır.</summary>
    public const long MaxShortcutFileBytes = 64 * 1024;

    private const int MaxShortcutFiles = 100;

    /// <summary>Sürükleme sırasında ucuz denetim: işlenebilecek bir biçim var mı (içerik okunmaz).</summary>
    public static bool HasSupportedData(IDataObject data)
    {
        if (data.GetDataPresent("UniformResourceLocatorW") || data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text))
        {
            return true;
        }

        return data.GetDataPresent(DataFormats.FileDrop) && TryGetFiles(data)?.Any(IsShortcutFile) == true;
    }

    /// <summary>Geçerli, tekrarsız URL'ler (en çok <paramref name="maxUrls"/>); yoksa boş liste.</summary>
    public static IReadOnlyList<Uri> ExtractUrls(IDataObject data, int maxUrls = UrlTextExtractor.DefaultMaxUrls)
    {
        var result = new List<Uri>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(IEnumerable<Uri> urls)
        {
            foreach (var url in urls)
            {
                if (result.Count < maxUrls && seen.Add(url.AbsoluteUri))
                {
                    result.Add(url);
                }
            }
        }

        try
        {
            if (data.GetDataPresent("UniformResourceLocatorW") && data.GetData("UniformResourceLocatorW") is MemoryStream stream)
            {
                Add(UrlTextExtractor.Extract(System.Text.Encoding.Unicode.GetString(stream.ToArray()).TrimEnd('\0'), maxUrls));
            }

            if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string unicode)
            {
                Add(UrlTextExtractor.Extract(unicode, maxUrls));
            }
            else if (data.GetDataPresent(DataFormats.Text) && data.GetData(DataFormats.Text) is string text)
            {
                Add(UrlTextExtractor.Extract(text, maxUrls));
            }

            if (TryGetFiles(data) is { } files)
            {
                foreach (var file in files.Where(IsShortcutFile).Take(MaxShortcutFiles))
                {
                    if (TryReadShortcut(file) is { } url)
                    {
                        Add([url]);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Kaynak uygulama veriyi vermedi: o ana kadar toplananlarla devam.
        }

        return result;
    }

    private static string[]? TryGetFiles(IDataObject data)
    {
        try
        {
            return data.GetData(DataFormats.FileDrop) as string[];
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static bool IsShortcutFile(string path) => path.EndsWith(".url", StringComparison.OrdinalIgnoreCase);

    private static Uri? TryReadShortcut(string path)
    {
        try
        {
            // En çok sınır + 1 bayt okunur (boyut denetimi ile okuma arasında dosya büyüyebilir; TOCTOU yok).
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buffer = new byte[MaxShortcutFileBytes + 1];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = stream.Read(buffer, read, buffer.Length - read);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }

            if (read > MaxShortcutFileBytes)
            {
                return null;
            }

            // Kod sayfası: UTF-8 (BOM'lu/BOM'suz). Geçerli UTF-8 değilse (ANSI .url) ASCII dışı URL yok sayılır; saf ASCII URL'ler yine okunur.
            string content;
            try
            {
                content = new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(buffer, 0, read);
            }
            catch (System.Text.DecoderFallbackException)
            {
                content = System.Text.Encoding.ASCII.GetString(buffer, 0, read);
            }

            return InternetShortcut.TryParse(content, out var url) ? url : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
