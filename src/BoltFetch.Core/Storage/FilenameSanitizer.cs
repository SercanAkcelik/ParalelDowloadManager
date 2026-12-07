using System.Text;

namespace BoltFetch.Storage;

/// <summary>Sunucu/URL kaynaklı dosya adını güvenli, Windows ile uyumlu bir ada çevirir.</summary>
public static class FilenameSanitizer
{
    public const string DefaultName = "download";
    private const int MaxLength = 255;
    private const int MaxExtensionLength = 32;

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Content-Disposition <c>filename*</c> (RFC 5987) ve <c>filename</c> önceliklidir.
    /// Özgün URL'deki ad uzantısızsa ve nihai URL'deki ad uzantılıysa nihai ad kullanılır.
    /// Diğer durumlarda sırasıyla özgün URL'deki ad, nihai URL'deki ad ve <c>download</c> denenir.
    /// Sonuç her zaman <see cref="Sanitize"/>'dan geçmiştir.
    /// </summary>
    public static string Resolve(string? contentDisposition, Uri uri, Uri? originalUri = null)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var (star, plain) = ParseContentDisposition(contentDisposition);

        foreach (var candidate in new[] { star, plain })
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                var cleaned = Sanitize(candidate);
                if (cleaned != DefaultName || string.Equals(candidate.Trim(), DefaultName, StringComparison.Ordinal))
                {
                    return cleaned;
                }
            }
        }

        var original = LastSegmentName(originalUri);
        if (original is not null && Path.HasExtension(original))
        {
            return original;
        }

        var final = LastSegmentName(uri);
        return final is not null && Path.HasExtension(final) ? final : original ?? final ?? DefaultName;
    }

    private static string? LastSegmentName(Uri? uri)
    {
        if (uri is null)
        {
            return null;
        }

        var segment = uri.AbsolutePath.Split('/').LastOrDefault(static s => s.Length > 0);
        if (segment is null)
        {
            return null;
        }

        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            decoded = segment;
        }

        var cleaned = Sanitize(decoded);
        return cleaned == DefaultName && decoded.Trim() != DefaultName ? null : cleaned;
    }

    /// <summary>Tek bir adı güvenli hâle getirir (dizin bileşeni içermez, boş dönmez, ≤255 karakter).</summary>
    public static string Sanitize(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return DefaultName;
        }

        // Dizin ayırıcılar: yalnız son bileşen kalır ("../../x", "C:\Windows\x", "\\server\share" → x / x / share).
        var lastSep = name.AsSpan().LastIndexOfAny('/', '\\');
        var work = lastSep >= 0 ? name[(lastSep + 1)..] : name;

        var sb = new StringBuilder(work.Length);
        foreach (var c in work)
        {
            sb.Append(char.IsControl(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? '_' : c);
        }

        var result = sb.ToString().Trim().TrimEnd('.', ' ');
        if (result.Length == 0)
        {
            return DefaultName;
        }

        var dot = result.IndexOf('.');
        var stem = (dot >= 0 ? result[..dot] : result).TrimEnd(' ');
        if (Reserved.Contains(stem))
        {
            result = "_" + result;
        }

        if (result.Length > MaxLength)
        {
            result = Truncate(result);
        }

        return result;
    }

    private static string Truncate(string name)
    {
        var ext = Path.GetExtension(name);
        if (ext.Length > MaxExtensionLength || ext.Length == name.Length)
        {
            ext = string.Empty;
        }

        var keep = MaxLength - ext.Length;
        if (keep > 0 && char.IsHighSurrogate(name[keep - 1]))
        {
            keep--;
        }

        var stem = name[..keep].TrimEnd('.', ' ');
        return stem.Length == 0 ? DefaultName : stem + ext;
    }

    /// <summary>Content-Disposition parametrelerinden (filename*, filename) çözülmüş değerleri döndürür.</summary>
    internal static (string? FilenameStar, string? Filename) ParseContentDisposition(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return (null, null);
        }

        string? star = null;
        string? plain = null;
        var first = true;
        foreach (var part in SplitParameters(header))
        {
            if (first)
            {
                first = false; // disposition-type (attachment/inline)
                continue;
            }

            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = part[..eq].Trim();
            var value = Unquote(part[(eq + 1)..].Trim());
            if (key.Equals("filename*", StringComparison.OrdinalIgnoreCase))
            {
                star ??= DecodeExtValue(value);
            }
            else if (key.Equals("filename", StringComparison.OrdinalIgnoreCase))
            {
                plain ??= value;
            }
        }

        return (star, plain);
    }

    private static List<string> SplitParameters(string header)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < header.Length; i++)
        {
            var c = header[i];
            if (inQuotes && c == '\\' && i + 1 < header.Length)
            {
                sb.Append(c).Append(header[++i]);
                continue;
            }

            if (c == '"')
            {
                inQuotes = !inQuotes;
            }

            if (c == ';' && !inQuotes)
            {
                parts.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        parts.Add(sb.ToString());
        return parts;
    }

    private static string Unquote(string value)
    {
        if (value.Length == 0 || value[0] != '"')
        {
            return value;
        }

        var sb = new StringBuilder();
        for (var i = 1; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                sb.Append(value[++i]);
            }
            else if (c == '"')
            {
                break;
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>RFC 5987: charset'lang'percent-encoded. UTF-8 ve ISO-8859-1 desteklenir; diğerleri null.</summary>
    private static string? DecodeExtValue(string value)
    {
        var first = value.IndexOf('\'');
        var second = first < 0 ? -1 : value.IndexOf('\'', first + 1);
        if (second < 0)
        {
            return null;
        }

        var charset = value[..first].Trim();
        Encoding encoding;
        if (charset.Equals("UTF-8", StringComparison.OrdinalIgnoreCase))
        {
            encoding = Encoding.UTF8;
        }
        else if (charset.Equals("ISO-8859-1", StringComparison.OrdinalIgnoreCase))
        {
            encoding = Encoding.Latin1;
        }
        else
        {
            return null;
        }

        var encoded = value[(second + 1)..];
        var bytes = new List<byte>(encoded.Length);
        for (var i = 0; i < encoded.Length; i++)
        {
            var c = encoded[i];
            if (c == '%' && i + 2 < encoded.Length && TryHex(encoded[i + 1], out var hi) && TryHex(encoded[i + 2], out var lo))
            {
                bytes.Add((byte)((hi << 4) | lo));
                i += 2;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
            }
        }

        return encoding.GetString(bytes.ToArray());
    }

    private static bool TryHex(char c, out int value)
    {
        value = c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };
        return value >= 0;
    }
}
