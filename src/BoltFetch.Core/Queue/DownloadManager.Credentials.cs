using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace BoltFetch.Queue;

public sealed partial class DownloadManager
{
    public CredentialSummary? GetCredentials(Guid id)
    {
        lock (_lock)
        {
            if (Find(id) is not { } entry)
            {
                return null;
            }

            var secrets = entry.Secrets;
            var authorization = secrets?.Headers.FirstOrDefault(h => HeaderInput.IsAuthorization(h.Name));
            return new CredentialSummary(
                ReadBasicUser(authorization?.Value),
                authorization is not null,
                !string.IsNullOrEmpty(secrets?.Cookie) || secrets?.Headers.Any(h => HeaderInput.IsCookie(h.Name)) == true,
                secrets is null ? [] : [.. secrets.Headers
                    .Where(h => !HeaderInput.IsAuthorization(h.Name) && !HeaderInput.IsCookie(h.Name))
                    .Select(h => new KeyValuePair<string, string>(h.Name, h.Value))]);
        }
    }

    public bool UpdateCredentials(Guid id, CredentialUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var other = update.OtherHeaders?.ToArray();
        if (other is not null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in other)
            {
                if (HeaderInput.ValidateHeader(name, value, seen) is { } error)
                {
                    throw new ArgumentException(error, nameof(update));
                }
            }
        }

        if (update.Cookie is not null && HeaderInput.HasInvalidValue(update.Cookie))
        {
            throw new ArgumentException("Cookie satır sonu veya NUL içeremez.", nameof(update));
        }

        if (!update.ClearAuthorization)
        {
            if (update.BasicUser is { } user)
            {
                HeaderInput.ValidateBasicUser(user);
            }
            else if (update.BasicPassword is not null)
            {
                throw new ArgumentException("Parola için kullanıcı adı girin.", nameof(update));
            }
        }

        var replacement = !update.ClearAuthorization && update.BasicUser is { } newUser && update.BasicPassword is { } password
            ? HeaderInput.Basic(newUser, password)
            : null;
        var pending = new Pending();
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (Find(id) is not { Run: null, ChangingUrl: false } entry)
            {
                return false;
            }

            var current = entry.Secrets;
            var replaceAuthorization = update.ClearAuthorization || update.BasicUser is not null;
            if (!update.ClearAuthorization && replacement is null && update.BasicUser is { } renamedUser)
            {
                var existing = current?.Headers.FirstOrDefault(h => HeaderInput.IsAuthorization(h.Name));
                replacement = RenameBasic(existing?.Value, renamedUser);
            }

            var headers = current?.Headers.Where(h => HeaderInput.IsAuthorization(h.Name)
                ? !replaceAuthorization
                : HeaderInput.IsCookie(h.Name) ? update.Cookie is null : other is null).ToList() ?? [];
            if (replacement is not null)
            {
                headers.Add(new SecretHeader { Name = "Authorization", Value = replacement });
            }

            if (other is not null)
            {
                headers.AddRange(other.Select(h => new SecretHeader { Name = h.Key, Value = h.Value }));
            }

            ApplySecrets(entry, new SecretPayload
            {
                Headers = headers,
                Cookie = update.Cookie is null ? current?.Cookie : update.Cookie.Length == 0 ? null : update.Cookie,
                ProxyUser = current?.ProxyUser,
                ProxyPassword = current?.ProxyPassword,
            });
            SetItem(entry, entry.Item with { CredentialsRequired = false }, pending);
        }

        Complete(pending);
        return true;
    }

    private static string? ReadBasicUser(string? value)
    {
        if (DecodeBasic(value) is not { } basic)
        {
            return null;
        }

        var user = basic.Bytes.AsSpan(0, basic.Colon);
        try
        {
            return HeaderInput.BasicEncoding.GetString(user);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(user);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(basic.Bytes);
        }
    }

    private static string RenameBasic(string? value, string user)
    {
        var basic = DecodeBasic(value) ?? throw new ArgumentException("Yeni Basic kimlik bilgisi için parola girin.");
        try
        {
            // Ayıracı ve mevcut parola baytlarını yeniden kodlamadan koru.
            var suffix = basic.Bytes.AsSpan(basic.Colon);
            var userLength = HeaderInput.BasicEncoding.GetByteCount(user);
            var bytes = new byte[userLength + suffix.Length];
            try
            {
                HeaderInput.BasicEncoding.GetBytes(user, bytes.AsSpan(0, userLength));
                suffix.CopyTo(bytes.AsSpan(userLength));
                return "Basic " + Convert.ToBase64String(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(basic.Bytes);
        }
    }

    private static (byte[] Bytes, int Colon)? DecodeBasic(string? value)
    {
        if (!AuthenticationHeaderValue.TryParse(value, out var auth)
            || !auth.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)
            || auth.Parameter is not { } parameter)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(parameter);
        }
        catch (FormatException)
        {
            return null;
        }

        var colon = Array.IndexOf(bytes, (byte)':');
        if (colon >= 0)
        {
            return (bytes, colon);
        }

        CryptographicOperations.ZeroMemory(bytes);
        return null;
    }
}
