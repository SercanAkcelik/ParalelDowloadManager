using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.BenchServer;

/// <summary>
/// Tüm senaryolar tek seed kullanır, böylece küçük boyutlar büyüğün önekidir: tek bellek tamponu üretilir,
/// her boyutun SHA-256'sı açılışta önek üzerinden hesaplanır.
/// </summary>
internal sealed class ContentStore
{
    public const int Seed = 1;

    public byte[] Buffer { get; }
    public IReadOnlyDictionary<long, string> Sha256BySize { get; }
    /// <summary>Tek iş parçacığıyla DeterministicContent.Fill hızı (MB/sn) — bellekte tutma kararının ölçüsü.</summary>
    public double SingleThreadFillMBps { get; }
    public double TotalFillSeconds { get; }

    public ContentStore(IEnumerable<long> sizes)
    {
        var distinct = sizes.Distinct().OrderBy(s => s).ToArray();
        var max = distinct[^1];

        var probe = new byte[(int)Math.Min(max, 32L * 1024 * 1024)];
        var sw = Stopwatch.StartNew();
        DeterministicContent.Fill(Seed, 0, probe);
        sw.Stop();
        SingleThreadFillMBps = probe.Length / 1e6 / Math.Max(sw.Elapsed.TotalSeconds, 1e-9);

        sw.Restart();
        var buffer = GC.AllocateUninitializedArray<byte>((int)max);
        const int Block = 4 * 1024 * 1024;
        var blocks = (int)((max + Block - 1) / Block);
        Parallel.For(0, blocks, i =>
        {
            var offset = (long)i * Block;
            var count = (int)Math.Min(Block, max - offset);
            DeterministicContent.Fill(Seed, offset, buffer.AsSpan((int)offset, count));
        });
        Buffer = buffer;

        var sha = new Dictionary<long, string>();
        var results = new string[distinct.Length];
        Parallel.For(0, distinct.Length, i =>
        {
            results[i] = Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, (int)distinct[i]))).ToLowerInvariant();
        });
        for (var i = 0; i < distinct.Length; i++)
        {
            sha[distinct[i]] = results[i];
        }

        Sha256BySize = sha;
        sw.Stop();
        TotalFillSeconds = sw.Elapsed.TotalSeconds;
    }
}
