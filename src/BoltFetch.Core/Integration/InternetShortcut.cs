using BoltFetch.Ipc;

namespace BoltFetch.Integration;

/// <summary><c>.url</c> (Internet Shortcut) dosya içeriği ayrıştırıcısı. Dosya okuma çağıranın işidir.</summary>
public static class InternetShortcut
{
    /// <summary>Bundan uzun içerik ayrıştırılmaz (çağıran dosya boyutunu ayrıca sınırlar).</summary>
    public const int MaxContentLength = 64 * 1024;

    /// <summary><c>[InternetShortcut]</c> bölümündeki ilk <c>URL=</c> satırı geçerli http/https URL ise true.</summary>
    public static bool TryParse(string? content, out Uri url)
    {
        url = null!;
        if (string.IsNullOrEmpty(content) || content.Length > MaxContentLength)
        {
            return false;
        }

        var inSection = false;
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF').Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[')
            {
                var close = line.IndexOf(']');
                var name = close > 0 ? line[1..close].Trim() : string.Empty;
                inSection = string.Equals(name, "InternetShortcut", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inSection)
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0 || !string.Equals(line[..eq].Trim(), "URL", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return UrlValidator.TryValidate(line[(eq + 1)..].Trim(), out url, out _);
        }

        return false;
    }
}
