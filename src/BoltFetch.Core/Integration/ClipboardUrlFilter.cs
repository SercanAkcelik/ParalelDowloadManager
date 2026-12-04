using BoltFetch.Ipc;

namespace BoltFetch.Integration;

/// <summary>Panodaki metnin "tek bir indirilebilir URL" olup olmadığını söyleyen saf süzgeç (doğrulama <see cref="UrlValidator"/>'dadır).</summary>
public static class ClipboardUrlFilter
{
    /// <summary>Kırpılmış metin bu uzunluğu aşarsa URL sayılmaz (<see cref="UrlValidator.MaxUrlLength"/>).</summary>
    public const int MaxTextLength = UrlValidator.MaxUrlLength;

    /// <summary>Kırpılmış metin tek bir http/https URL ise true (boşluk/yeni satır içeren metin, cümle içindeki URL, ftp vb. reddedilir).</summary>
    public static bool TryGetUrl(string? text, out Uri url)
    {
        url = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Length > MaxTextLength)
        {
            return false;
        }

        return UrlValidator.TryValidate(trimmed, out url, out _);
    }
}

/// <summary>Bırakılan/yapıştırılan çok satırlı metinden geçerli URL'leri ayıklar (her satır ayrı denenir).</summary>
public static class UrlTextExtractor
{
    public const int DefaultMaxUrls = 100;

    /// <summary>Metinden okunacak en çok karakter (çok büyük bırakmalar işlenmez).</summary>
    public const int MaxTextLength = 1_000_000;

    public static IReadOnlyList<Uri> Extract(string? text, int maxUrls = DefaultMaxUrls)
    {
        var result = new List<Uri>();
        if (string.IsNullOrWhiteSpace(text) || maxUrls <= 0)
        {
            return result;
        }

        if (text.Length > MaxTextLength)
        {
            text = text[..MaxTextLength];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (ClipboardUrlFilter.TryGetUrl(line, out var url) && seen.Add(url.AbsoluteUri))
            {
                result.Add(url);
                if (result.Count >= maxUrls)
                {
                    break;
                }
            }
        }

        return result;
    }
}
