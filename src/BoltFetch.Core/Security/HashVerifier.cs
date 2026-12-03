using System.Buffers;
using System.Security.Cryptography;
using BoltFetch.Storage;

namespace BoltFetch.Security;

public enum HashKind
{
    Sha256,
    Sha512,
}

/// <summary>Ayrıştırılmış beklenen özet.</summary>
public readonly record struct ExpectedHash(HashKind Kind, string Hex)
{
    public string AlgorithmName => Kind == HashKind.Sha256 ? "sha256" : "sha512";
}

/// <summary>SHA-256/SHA-512 ile büyük dosyaları akışla (sabit bellek) doğrular.</summary>
public static class HashVerifier
{
    private const int BufferSize = 1024 * 1024;

    /// <summary>
    /// "sha256:HEX", "sha512:HEX" ya da yalın hex (64 hane = SHA-256, 128 hane = SHA-512) kabul eder; büyük/küçük harf duyarsız.
    /// </summary>
    /// <param name="forced">Verilirse yalın hex'in algoritması buna sabitlenir ve uzunluk buna göre denetlenir.</param>
    public static bool TryParse(string? text, HashKind? forced, out ExpectedHash expected)
    {
        expected = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        HashKind? prefixKind = null;
        var colon = value.IndexOf(':');
        if (colon >= 0)
        {
            var prefix = value[..colon].Trim();
            if (prefix.Equals("sha256", StringComparison.OrdinalIgnoreCase) || prefix.Equals("sha-256", StringComparison.OrdinalIgnoreCase))
            {
                prefixKind = HashKind.Sha256;
            }
            else if (prefix.Equals("sha512", StringComparison.OrdinalIgnoreCase) || prefix.Equals("sha-512", StringComparison.OrdinalIgnoreCase))
            {
                prefixKind = HashKind.Sha512;
            }
            else
            {
                return false;
            }

            value = value[(colon + 1)..].Trim();
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        HashKind kind;
        if (prefixKind is { } p)
        {
            if (forced is { } f && f != p)
            {
                return false;
            }

            kind = p;
        }
        else if (forced is { } f2)
        {
            kind = f2;
        }
        else
        {
            kind = value.Length switch
            {
                64 => HashKind.Sha256,
                128 => HashKind.Sha512,
                _ => (HashKind)(-1),
            };
        }

        var expectedLength = kind switch
        {
            HashKind.Sha256 => 64,
            HashKind.Sha512 => 128,
            _ => -1,
        };

        if (value.Length != expectedLength)
        {
            return false;
        }

        expected = new ExpectedHash(kind, value.ToLowerInvariant());
        return true;
    }

    public static ExpectedHash Parse(string? text, HashKind? forced = null) =>
        TryParse(text, forced, out var e)
            ? e
            : throw new BoltFetchException(
                BoltFetchErrorCode.InvalidHash,
                "Beklenen özet geçersiz: 64 haneli (SHA-256) ya da 128 haneli (SHA-512) hex, isteğe bağlı 'sha256:'/'sha512:' öneki ile verilmelidir.");

    /// <summary>Dosyanın özetini küçük harf hex olarak hesaplar (akışla, 1 MiB tampon).</summary>
    public static async Task<string> ComputeHexAsync(
        string path, HashKind kind, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        using var handle = File.OpenHandle(
            PathHelper.ToLongPath(Path.GetFullPath(path)), FileMode.Open, FileAccess.Read, FileShare.Read,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        using var hash = IncrementalHash.CreateHash(kind == HashKind.Sha256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512);
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            long offset = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await RandomAccess.ReadAsync(handle, buffer.AsMemory(0, BufferSize), offset, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                hash.AppendData(buffer, 0, read);
                offset += read;
                progress?.Report(offset);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>Dosyanın özeti beklenenle eşleşiyor mu; gerçek özeti de döndürür.</summary>
    public static async Task<(bool Matches, string ActualHex)> VerifyAsync(
        string path, ExpectedHash expected, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        var actual = await ComputeHexAsync(path, expected.Kind, progress, cancellationToken).ConfigureAwait(false);
        return (CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual), System.Text.Encoding.ASCII.GetBytes(expected.Hex)), actual);
    }
}
