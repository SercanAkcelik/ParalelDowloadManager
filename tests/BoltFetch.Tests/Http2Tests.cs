using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Gerçek dünyanın varsayılanı olan HTTP/2 yolu (TLS + ALPN, self-signed sertifika) için motor testleri.</summary>
public sealed class Http2Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public Http2Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Out() => Path.Combine(_dir, "out.bin");

    private static DownloadEngineOptions Opts(
        TimeSpan? stall = null, long minSplit = 256 * 1024, int maxRetries = 5, TimeSpan? reduceCooldown = null, TimeSpan? rateLimitBaseDelay = null) => new()
    {
        MinSplitBytes = minSplit,
        ConnectionCostFactor = 0,
        StallTimeout = stall ?? TimeSpan.FromSeconds(15),
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        MaxRetries = maxRetries,
        ProgressInterval = TimeSpan.FromMilliseconds(50),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
        MaxReProbes = 10,
        RateLimitReduceCooldown = reduceCooldown ?? TimeSpan.FromSeconds(1),
        RateLimitBaseDelay = rateLimitBaseDelay ?? TimeSpan.FromSeconds(1),
        ConfigureHandler = static handler =>
            handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => true, // yalnız test: self-signed
    };

    private DownloadRequest Req(MockDownloadServer server, int connections = 8, long? maxSpeed = null) => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        MaxBytesPerSecond = maxSpeed,
        OutputPath = Out(),
        HttpVersion = HttpVersionPreference.Http2,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private static void AssertAllHttp2(MockDownloadServer server)
    {
        Assert.NotEmpty(server.Requests);
        Assert.All(server.Requests, r => Assert.Equal("HTTP/2", r.Protocol));
    }

    [Fact]
    public async Task SelfSignedServer_NegotiatesHttp2_ViaAlpn()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Http2 = true, Size = 100_000 });
        Assert.Equal("https", server.BaseUri.Scheme);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 2));

        Assert.Equal(100_000, result.TotalBytes);
        AssertAllHttp2(server);
    }

    [Theory]
    [InlineData(33L)]
    [InlineData(100L)]
    public async Task Normal_EightConnections_OverSingleHttp2Connection(long mib)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Http2 = true, Size = mib * 1024 * 1024 });

        var result = await new DownloadEngine(Opts(minSplit: 1024 * 1024)).DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.Equal(0, result.StallCount);
        AssertAllHttp2(server);
        var gets = server.Requests.Where(r => r.Method == "GET").ToList();
        Assert.True(gets.Count >= 8, $"beklenen >= 8 GET, gelen {gets.Count}");
        Assert.Single(server.Requests.Select(r => r.ConnectionId).Distinct()); // tüm stream'ler tek TCP bağlantısında
    }

    [Fact]
    public async Task SlowWorker_TailIsStolen_OverHttp2()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 6L * 1024 * 1024,
            SlowRangeStarts = new HashSet<long> { 0 },
            SlowBytesPerSecond = 200 * 1024,
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.True(result.StealCount > 0);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(8), $"çalma işe yaramadı: {result.Elapsed}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task ManySteals_100MiB_EightConnections_DoNotStallOnFlowControl()
    {
        // Çoğu segment yavaş akıtılır; hızlı worker'lar sürekli çalar. Kurbanlar kısaltılmış aralığı okumayı bırakıp stream'i
        // kapatır (RST_STREAM); sunucu hâlâ yazmaya çalıştığı için akış kontrol penceresi/bağlantı penceresi tıkanmamalı.
        const long size = 100L * 1024 * 1024;
        var slow = Enumerable.Range(0, 8).Where(i => i % 2 == 0).Select(i => (long)i * (size / 8)).ToHashSet();
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = size,
            SlowRangeStarts = slow,
            SlowBytesPerSecond = 1024 * 1024,
        });

        var result = await new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(5))).DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.StealCount >= 4, $"yeterli çalma olmadı: {result.StealCount}");
        Assert.Equal(0, result.StallCount);
        Assert.Equal(0, result.RetryCount);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(12), $"çok yavaş: {result.Elapsed}");
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task DropAfterBytes_StreamReset_IsRetriedAndCompletes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 8L * 1024 * 1024,
            DropAfterBytes = 300_000,
            MaxDrops = 6,
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.True(result.RetryCount >= 1);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        AssertAllHttp2(server);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(410)]
    public async Task ExpiringSignedUrl_IsRefreshedByReProbe_OverHttp2(int expiredStatus)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 8L * 1024 * 1024,
            RedirectStatusCode = 302,
            TokenValidRequests = 4,
            ExpiredStatusCode = expiredStatus,
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.ReProbeCount >= 1);
        Assert.Equal(1 + result.ReProbeCount, server.TokensIssued);
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task Resume_AfterCancellation_CompletesOverHttp2()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 16L * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024,
        });
        using var cts = new CancellationTokenSource();
        var task = new DownloadEngine(Opts()).DownloadAsync(Req(server, 2), cancellationToken: cts.Token);
        await Task.Delay(800);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(File.Exists(Out() + ".part"));

        server.Options.BytesPerSecond = null; // ikinci koşu hızlı
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.Equal(16L * 1024 * 1024, result.TotalBytes);
        var ranges = server.Requests.Where(r => r.Method == "GET" && r.HasHeader("Range")).Select(r => r.GetHeader("Range")).ToList();
        Assert.True(ranges.Count > 2);
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task MaxSpeed_Throttles_OverHttp2_WithoutStall()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Http2 = true, Size = 2_500_000 });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4, maxSpeed: 1_000_000));

        Assert.True(result.Elapsed >= TimeSpan.FromSeconds(1.0), $"çok hızlı: {result.Elapsed}");
        Assert.Equal(0, result.SlowMarkCount);
        Assert.Equal(0, result.StallCount);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task ServerStreamLimit_Below_Connections_StillCompletes()
    {
        // OVH hipotezi: sunucu SETTINGS_MAX_CONCURRENT_STREAMS'i istemci bağlantı sayısının altında tutar (8 istek, 2 stream).
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 33L * 1024 * 1024,
            MaxConcurrentStreams = 2,
        });

        var result = await new DownloadEngine(Opts(minSplit: 1024 * 1024)).DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.Equal(0, result.StallCount);
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task StreamLimit4_100MiB_EightConnections_NoStall()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 100L * 1024 * 1024,
            MaxConcurrentStreams = 4,
        });

        var result = await new DownloadEngine(Opts(minSplit: 1024 * 1024)).DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.Equal(0, result.StallCount);
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task ConcurrencyLimit429_OverHttp2_ReducesConnectionsAndCompletes()
    {
        // Hetzner/OVH benzeri: eşzamanlı istek sınırı aşılınca 429; motor bağlantı sayısını düşürüp tamamlamalı.
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 40L * 1024 * 1024,
            MaxConcurrentRequests = 4,
            RetryAfter = "0",
        });

        var result = await new DownloadEngine(Opts(minSplit: 1024 * 1024)).DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.RateLimitCount >= 1);
        Assert.Equal(0, result.StallCount);
        AssertAllHttp2(server);
    }

    [Fact]
    public async Task SilentConcurrencyLimit_OverHttp2_IsTreatedAsSignal_AndCompletes()
    {
        // OVH bulgusu: ilk N eşzamanlı isteğe yanıt, fazlasına başlık bile yok (429 yok).
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Http2 = true,
            Size = 24L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024,
            HoldRequestsAboveConcurrency = 3,
        });

        var result = await new DownloadEngine(Opts(
            stall: TimeSpan.FromMilliseconds(700), reduceCooldown: TimeSpan.FromMilliseconds(30), rateLimitBaseDelay: TimeSpan.FromMilliseconds(20)))
            .DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.StallCount >= 1);
        Assert.True(result.ConcurrencyReductions >= 1, "sessiz sınır bağlantı sınırını düşürmedi");
        Assert.Equal(0, result.RateLimitCount);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(12), $"çok yavaş: {result.Elapsed}");
        AssertAllHttp2(server);
    }
}
