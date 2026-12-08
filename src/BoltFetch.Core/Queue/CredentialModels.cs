using System.Security.Cryptography;
using System.Text;

namespace BoltFetch.Queue;

/// <summary>Parola ve Cookie değeri olmadan düzenlenebilir kimlik bilgisi özeti.</summary>
public sealed record CredentialSummary(
    string? BasicUser, bool HasAuthorization, bool HasCookie, IReadOnlyList<KeyValuePair<string, string>> OtherHeaders);

public sealed class CredentialUpdate
{
    /// <summary>Kullanıcı adı ve parola null ise Authorization korunur.</summary>
    public string? BasicUser { get; init; }

    /// <summary>Bir kullanıcı adıyla birlikte null ise mevcut Basic parolası korunur.</summary>
    public string? BasicPassword { get; init; }

    /// <summary>Authorization başlığını kaldırır ve Basic alanlarına önceliklidir.</summary>
    public bool ClearAuthorization { get; init; }

    /// <summary>Null mevcut Cookie'yi korur. Boş dize Cookie'yi kaldırır.</summary>
    public string? Cookie { get; init; }

    /// <summary>Null mevcut ek başlıkları korur. Liste ek başlıkların tamamının yerini alır.</summary>
    public IReadOnlyList<KeyValuePair<string, string>>? OtherHeaders { get; init; }
}

public static class HeaderInput
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Transfer-Encoding", "Connection", "Range", "If-Range", "Expect",
        "Upgrade", "TE", "Trailer", "Proxy-Authorization", "Proxy-Connection", "Keep-Alive",
    };

    internal static readonly UTF8Encoding BasicEncoding = new(false, true);

    public static bool TryParse(string text, out List<KeyValuePair<string, string>> headers, out string? error)
    {
        headers = [];
        var parsed = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.AsSpan().Trim(" \t").IsEmpty)
            {
                continue;
            }

            var colon = line.IndexOf(':');
            var issue = colon < 0
                ? "Başlığı Ad: Değer biçiminde girin."
                : ValidateHeader(line[..colon], line[(colon + 1)..], seen);
            if (issue is not null)
            {
                error = $"{i + 1}. satır: {issue}";
                return false;
            }

            parsed.Add(new(line[..colon], line[(colon + 1)..].Trim(' ', '\t')));
        }

        headers = parsed;
        error = null;
        return true;
    }

    public static string Basic(string user, string password)
    {
        ValidateBasicUser(user);
        var bytes = BasicEncoding.GetBytes(user + ":" + password);
        try
        {
            return "Basic " + Convert.ToBase64String(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    internal static void ValidateBasicUser(string user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Contains(':'))
        {
            throw new ArgumentException("Kullanıcı adı iki nokta üst üste (:) içeremez.");
        }
    }

    internal static bool IsAuthorization(string name) => name.Equals("Authorization", StringComparison.OrdinalIgnoreCase);
    internal static bool IsCookie(string name) => name.Equals("Cookie", StringComparison.OrdinalIgnoreCase);

    internal static bool HasInvalidValue(string? value) => value is null || value.AsSpan().IndexOfAny('\r', '\n', '\0') >= 0;

    internal static string? ValidateHeader(string name, string value, HashSet<string> seen)
    {
        const string punctuation = "!#$%&'*+-.^\u0060_|~";
        if (string.IsNullOrEmpty(name) || !name.All(c => char.IsAsciiLetterOrDigit(c) || punctuation.Contains(c)))
        {
            return "Başlık adı geçerli bir HTTP alan adı olmalıdır.";
        }

        if (IsAuthorization(name) || IsCookie(name))
        {
            return $"{name} için ayrı kimlik bilgisi alanını kullanın.";
        }

        if (Reserved.Contains(name))
        {
            return $"{name} başlığı uygulama tarafından yönetilir.";
        }

        if (HasInvalidValue(value))
        {
            return "Başlık değeri satır sonu veya NUL içeremez.";
        }

        return seen.Add(name) ? null : $"{name} başlığı birden fazla girilemez.";
    }
}
