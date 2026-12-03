using System.Security.Cryptography;

namespace BoltFetch.Tests.TestServer;

/// <summary>
/// Seed ve konumdan türetilen deterministik içerik. Bellekte tutmadan herhangi bir aralık hesaplanabilir,
/// böylece beklenen SHA-256 önceden bilinir.
/// </summary>
public static class DeterministicContent
{
    public static byte At(int seed, long index)
    {
        unchecked
        {
            ulong x = (ulong)index + ((ulong)seed * 0x9E3779B97F4A7C15UL);
            x ^= x >> 30;
            x *= 0xBF58476D1CE4E5B9UL;
            x ^= x >> 27;
            x *= 0x94D049BB133111EBUL;
            x ^= x >> 31;
            return (byte)x;
        }
    }

    public static void Fill(int seed, long offset, Span<byte> destination)
    {
        for (var i = 0; i < destination.Length; i++)
        {
            destination[i] = At(seed, offset + i);
        }
    }

    public static byte[] Create(int seed, long size)
    {
        var data = new byte[size];
        Fill(seed, 0, data);
        return data;
    }

    public static byte[] Sha256(int seed, long size)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        for (long offset = 0; offset < size; offset += buffer.Length)
        {
            var count = (int)Math.Min(buffer.Length, size - offset);
            Fill(seed, offset, buffer.AsSpan(0, count));
            hash.AppendData(buffer, 0, count);
        }

        return hash.GetHashAndReset();
    }
}
