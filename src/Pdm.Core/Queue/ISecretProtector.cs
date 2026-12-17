using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Pdm.Queue;

/// <summary>
/// Kuyruk dosyasındaki hassas verileri (başlık değerleri, cookie, proxy kimlik bilgisi, URL kullanıcı bilgisi) korur.
/// Windows'ta <see cref="DpapiSecretProtector"/> (CurrentUser kapsamı); başka platformda varsayılan koruyucu yoktur
/// ve sırlar kaydedilmez (öğe "kimlik bilgisi yeniden gerekli" olur).
/// </summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    /// <summary>Çözülemezse (başka kullanıcı/makine, bozuk veri) <see cref="CryptographicException"/> fırlatır.</summary>
    byte[] Unprotect(byte[] protectedData);
}

/// <summary>Varsayılan koruyucu seçimi.</summary>
public static class SecretProtector
{
    /// <summary>Windows'ta DPAPI (CurrentUser); aksi halde null.</summary>
    public static ISecretProtector? CreateDefault() => OperatingSystem.IsWindows() ? new DpapiSecretProtector() : null;
}

/// <summary>Windows DPAPI (<c>CryptProtectData</c>), CurrentUser kapsamı, arayüz çıkarmadan (UI_FORBIDDEN).</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    // Kalıcı biçim sabiti: ürün adı değişse de DEĞİŞMEZ; değişirse kuyruktaki mevcut şifreli kimlik bilgileri çözülemez.
    private static readonly byte[] Entropy = "BoltFetch.Queue.v1"u8.ToArray();

    public byte[] Protect(byte[] plain)
    {
        ArgumentNullException.ThrowIfNull(plain);
        return DpapiNative.Transform(plain, Entropy, protect: true);
    }

    public byte[] Unprotect(byte[] protectedData)
    {
        ArgumentNullException.ThrowIfNull(protectedData);
        return DpapiNative.Transform(protectedData, Entropy, protect: false);
    }
}

internal static unsafe partial class DpapiNative
{
    private const uint UiForbidden = 0x1; // CRYPTPROTECT_UI_FORBIDDEN (LOCAL_MACHINE bayrağı bilerek yok → CurrentUser)

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint cbData;
        public byte* pbData;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(
        ref DataBlob pDataIn, nint szDataDescr, ref DataBlob pOptionalEntropy, nint pvReserved, nint pPromptStruct, uint dwFlags, out DataBlob pDataOut);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(
        ref DataBlob pDataIn, nint ppszDataDescr, ref DataBlob pOptionalEntropy, nint pvReserved, nint pPromptStruct, uint dwFlags, out DataBlob pDataOut);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);

    internal static byte[] Transform(byte[] input, byte[] entropy, bool protect)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI yalnız Windows'ta kullanılabilir.");
        }

        fixed (byte* pIn = input)
        fixed (byte* pEntropy = entropy)
        {
            var inBlob = new DataBlob { cbData = (uint)input.Length, pbData = pIn };
            var entropyBlob = new DataBlob { cbData = (uint)entropy.Length, pbData = pEntropy };
            DataBlob outBlob;
            var ok = protect
                ? CryptProtectData(ref inBlob, 0, ref entropyBlob, 0, 0, UiForbidden, out outBlob)
                : CryptUnprotectData(ref inBlob, 0, ref entropyBlob, 0, 0, UiForbidden, out outBlob);
            if (!ok)
            {
                throw new CryptographicException(Marshal.GetLastPInvokeError());
            }

            try
            {
                return new ReadOnlySpan<byte>(outBlob.pbData, (int)outBlob.cbData).ToArray();
            }
            finally
            {
                if (outBlob.pbData != null)
                {
                    new Span<byte>(outBlob.pbData, (int)outBlob.cbData).Clear(); // düz metin LocalFree öncesi silinir
                    LocalFree((nint)outBlob.pbData);
                }
            }
        }
    }
}
