using System.Security.Cryptography;

namespace BoltFetch.NativeMessaging;

/// <summary>
/// Tarayıcı uzantısının sabit kimliği. <see cref="PublicKeyBase64"/> uzantı <c>manifest.json</c>'daki <c>key</c> alanıdır
/// (SubjectPublicKeyInfo DER, base64; yalnız açık anahtar — özel anahtar saklanmaz). Kimlik bu anahtardan türetilir.
/// </summary>
public static class BrowserExtension
{
    public const string PublicKeyBase64 =
        "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAvZ6AqQKI3i1gyfwpJiUT95JQtavpDgw1P0a37k2hdZZIJINYI0do4ZH7g1B/uIOGMyKA4+MFNrLZ78pzrWn/LNn4/Ioq57hH/hbEvhmM++Z/x9kPo54yU5i3VMueBD71ZlAWRV6JX50fhk4BeCQ+sDyOkAOQ6FzpFcnJqQ3Q9O7nRGVvSq5puX1yxRnZyIF6wShyupp3UcEaNMJdzbYjIhIu8anrU2V3yfqgmbCUvkTU34A9rLpnvtsG2Rfgj60aQbN8vaprpdXueIqOVpAulDEd0aFQA4rJ4ddEGGmz5sfFxU2KhpAhRJSGwL9qX/R85MOXSXU7LPTsFek/PjCytQIDAQAB";

    /// <summary>Chrome/Edge uzantı kimliği (32 karakter, a–p).</summary>
    public const string Id = "ifbafkhbhlfifffhpiihnnfaocgadlfc";

    /// <summary>Native messaging ana makine adı.</summary>
    public const string HostName = "com.boltfetch.host";

    /// <summary>Sondaki <c>/</c> şart: hem manifest <c>allowed_origins</c> hem host'un ilk argümanı bu biçimdedir.</summary>
    public static string Origin => $"chrome-extension://{Id}/";

    /// <summary>Kimlik = SHA-256(DER) ilk 16 baytı; her yarım bayt (0–15) 'a'–'p' harfine çevrilir.</summary>
    public static string ComputeId(ReadOnlySpan<byte> publicKeyDer)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(publicKeyDer, hash);
        var chars = new char[32];
        for (var i = 0; i < 16; i++)
        {
            chars[2 * i] = (char)('a' + (hash[i] >> 4));
            chars[(2 * i) + 1] = (char)('a' + (hash[i] & 0xF));
        }

        return new string(chars);
    }

    /// <summary><see cref="PublicKeyBase64"/>'ten hesaplanan kimlik (testte <see cref="Id"/> ile eşleşmeli).</summary>
    public static string ComputeIdFromPublicKey() => ComputeId(Convert.FromBase64String(PublicKeyBase64));
}
