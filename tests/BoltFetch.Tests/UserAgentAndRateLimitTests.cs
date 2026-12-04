using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public sealed class UserAgentAndRateLimitTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public UserAgentAndRateLimitTests() => Directory.CreateDirectory(_dir);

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

    private static DownloadEngineOptions Opts(Action<RlTuning>? tune = null)
    {
        var t = new RlTuning();
        tune?.Invoke(t);
        return new DownloadEngineOptions
        {
            MinSplitBytes = 64 * 1024,
            ConnectionCostFactor = 0,
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
            ProgressInterval = TimeSpan.FromMilliseconds(50),
            SnapshotInterval = TimeSpan.FromMilliseconds(100),
            MaxReProbes = 10,
            RateLimitBaseDelay = t.BaseDelay,
            RateLimitMaxDelay = TimeSpan.FromMilliseconds(100),
            RateLimitReduceCooldown = TimeSpan.FromMilliseconds(30),
            MaxRetryAfter = t.MaxRetryAfter,
            RateLimitRecoveryInterval = t.Recovery,
            StallTimeout = t.Stall,
        };
    }

    private sealed class RlTuning
    {
        public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(20);

        public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromSeconds(60);

        public TimeSpan Recovery { get; set; } = TimeSpan.FromSeconds(30);

        public TimeSpan Stall { get; set; } = TimeSpan.FromSeconds(15);
    }

    private DownloadRequest Req(MockDownloadServer server, int connections = 4, IReadOnlyList<KeyValuePair<string, string>>? headers = null, string? ua = null) => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        OutputPath = Out(),
        HttpVersion = HttpVersionPreference.Http11,
        Headers = headers ?? [],
        UserAgent = ua,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    // ---- User-Agent ----

    [Fact]
    public void Default_user_agent_starts_with_BoltFetch_slash_version()
    {
        Assert.StartsWith("BoltFetch/", UserAgentPolicy.Default, StringComparison.Ordinal);
        Assert.True(UserAgentPolicy.Default.Length > "BoltFetch/".Length);
        Assert.DoesNotContain('+', UserAgentPolicy.Default);
    }

    [Fact]
    public async Task Probe_worker_and_reprobe_requests_all_carry_default_user_agent()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 8L * 1024 * 1024,
            RedirectStatusCode = 302,
            TokenValidRequests = 4,
            HeadStatusCode = 405, // probe: HEAD + Range GET yolu
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.True(result.ReProbeCount >= 1);
        Assert.Contains(server.Requests, r => r.Method == "HEAD");
        Assert.Contains(server.Requests, r => r.Method == "GET" && r.GetHeader("Range") == "bytes=0-0");
        Assert.All(server.Requests, r =>
        {
            var ua = r.GetHeader("User-Agent");
            Assert.NotNull(ua);
            Assert.StartsWith("BoltFetch/", ua, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("User-Agent")]
    [InlineData("user-agent")]
    public async Task User_header_user_agent_replaces_default_without_duplicates(string headerName)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2L * 1024 * 1024 });

        await new DownloadEngine(Opts()).DownloadAsync(Req(server, headers: [new(headerName, "Custom/9.9")]));

        Assert.All(server.Requests, r =>
        {
            Assert.Equal("Custom/9.9", r.GetHeader("User-Agent")); // birleşik değer olsaydı "a,b" olurdu
            Assert.Single(r.Headers["User-Agent"]);
        });
    }

    [Fact]
    public async Task UserAgent_property_wins_over_header()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 * 1024 });

        await new DownloadEngine(Opts()).DownloadAsync(Req(server, headers: [new("User-Agent", "FromHeader/1")], ua: "FromOption/2"));

        Assert.All(server.Requests, r => Assert.Equal("FromOption/2", r.GetHeader("User-Agent")));
    }

    [Fact]
    public async Task CrossHost_redirect_keeps_user_agent_but_drops_authorization()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            CrossHost = true,
        });
        var request = Req(server, headers: [new("Authorization", "Bearer secret"), new("User-Agent", "Custom/1.0")]);
        using var client = ConnectionFactory.CreateClient(request);

        await new HttpProbe(client).ProbeAsync(request);

        Assert.NotEmpty(server.SecondaryRequests);
        Assert.All(server.SecondaryRequests, r =>
        {
            Assert.False(r.HasHeader("Authorization"));
            Assert.Equal("Custom/1.0", r.GetHeader("User-Agent"));
        });
        Assert.All(server.Requests, r => Assert.Equal("Custom/1.0", r.GetHeader("User-Agent")));
    }

    [Fact]
    public async Task CrossHost_redirect_sends_default_user_agent_when_none_given()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RedirectStatusCode = 307, CrossHost = true });
        var request = Req(server);
        using var client = ConnectionFactory.CreateClient(request);

        await new HttpProbe(client).ProbeAsync(request);

        Assert.NotEmpty(server.SecondaryRequests);
        Assert.All(server.SecondaryRequests, r => Assert.StartsWith("BoltFetch/", r.GetHeader("User-Agent"), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Server_requiring_user_agent_downloads_successfully_end_to_end()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 4L * 1024 * 1024, RequireUserAgent = true });

        await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task Mock_RequireUserAgent_aborts_requests_without_user_agent()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RequireUserAgent = true });
        using var http = new HttpClient();

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(server.FileUri));
    }

    // ---- Hız/ETA (madde 6) ----

    [Fact]
    public async Task Progress_reports_positive_speed_and_eta_while_streaming()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            BytesPerSecond = 1024 * 1024, // yanıt başına
        });
        var items = new List<DownloadProgress>();
        var progress = new SyncProgress(items);

        await new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 2), progress);

        List<DownloadProgress> mid;
        lock (items)
        {
            mid = items.Where(p => p.PersistedBytes > 0 && p.PersistedBytes < 2L * 1024 * 1024).ToList();
        }

        Assert.NotEmpty(mid);
        Assert.Contains(mid, p => p.BytesPerSecond > 0);
        Assert.Contains(mid, p => p.Eta is not null);
    }

    private sealed class SyncProgress(List<DownloadProgress> items) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            lock (items)
            {
                items.Add(value);
            }
        }
    }

    // ---- 429 / Retry-After ----

    [Fact]
    public async Task Concurrency_limit_429_reduces_connections_and_download_completes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 8L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024,
            MaxConcurrentRequests = 3,
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 8));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.RateLimitCount > 0, "429 hiç alınmadı");
        Assert.True(result.ConcurrencyReductions >= 1, "bağlantı sınırı düşmedi");
    }

    [Fact]
    public async Task Retry_after_seconds_is_honored_instead_of_backoff()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0,
            TooManyRequestsCount = 1,
            RetryAfter = "1",
        });

        var sw = Stopwatch.StartNew();
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 1));
        sw.Stop();

        Assert.Equal(1, result.RateLimitCount);
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(900), $"Retry-After uygulanmadı: {sw.Elapsed}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task Retry_after_is_capped_by_MaxRetryAfter()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0,
            TooManyRequestsCount = 1,
            RetryAfter = "3600",
        });

        var sw = Stopwatch.StartNew();
        await new DownloadEngine(Opts(t => t.MaxRetryAfter = TimeSpan.FromMilliseconds(200))).DownloadAsync(Req(server, connections: 1));

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task Retry_after_http_date_is_accepted()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0,
            TooManyRequestsCount = 1,
            RetryAfter = DateTimeOffset.UtcNow.AddSeconds(2).UtcDateTime.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        });

        var result = await new DownloadEngine(Opts(t => t.MaxRetryAfter = TimeSpan.FromMilliseconds(300))).DownloadAsync(Req(server, connections: 1));

        Assert.Equal(1, result.RateLimitCount);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task Retry_after_wait_is_not_counted_as_stall()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0,
            TooManyRequestsCount = 1,
            RetryAfter = "1",
        });
        var options = new DownloadEngineOptions
        {
            StallTimeout = TimeSpan.FromMilliseconds(300),
            ProgressInterval = TimeSpan.FromMilliseconds(50),
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        };

        var result = await new DownloadEngine(options).DownloadAsync(Req(server, connections: 1));

        Assert.Equal(0, result.StallCount);
        Assert.Equal(1, result.RateLimitCount);
    }

    [Fact]
    public async Task Persistent_429_stops_with_RateLimited_and_keeps_journal()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            TooManyRequestsAfter = 0,
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 4)));

        Assert.Equal(BoltFetchErrorCode.RateLimited, ex.Code);
        Assert.True(File.Exists(Out() + ".part"));
        Assert.True(File.Exists(ResumeJournal.MetaPathFor(Out())));
        Assert.False(File.Exists(Out()));
    }

    [Fact]
    public async Task Transient_429_burst_recovers_and_completes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 16L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024,
            TooManyRequestsAfter = 2, // ilk 2 GET sonrası 3 kez 429
            TooManyRequestsCount = 3,
        });

        var result = await new DownloadEngine(Opts(t => t.Recovery = TimeSpan.FromMilliseconds(100))).DownloadAsync(Req(server, connections: 4));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.RateLimitCount >= 1);
    }

    [Fact]
    public async Task Retry_after_zero_still_waits_at_least_the_backoff()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0,
            TooManyRequestsCount = 3,
            RetryAfter = "0",
        });

        var sw = Stopwatch.StartNew();
        var result = await new DownloadEngine(Opts(t => t.BaseDelay = TimeSpan.FromMilliseconds(100))).DownloadAsync(Req(server, connections: 1));
        sw.Stop();

        Assert.True(result.RateLimitCount >= 3);
        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(250), $"Retry-After: 0 sıkı döngü yaptı: {sw.Elapsed}"); // 100 + 200 + 400 ms geri çekilme
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task Short_429_burst_with_many_connections_completes_and_capacity_comes_back()
    {
        // 8 bağlantı, ilk 10 GET 429: sınır düşer. Sonra sınır geri artınca (Recovery kısa) eşzamanlı sunum tek bağlantıdan fazla olmalı.
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 16L * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024,
            TooManyRequestsAfter = 0,
            TooManyRequestsCount = 10,
        });

        var result = await new DownloadEngine(Opts(t => t.Recovery = TimeSpan.FromMilliseconds(100))).DownloadAsync(Req(server, connections: 8));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.RateLimitCount >= 1);
        Assert.True(result.ConcurrencyReductions >= 1);
        Assert.True(server.PeakConcurrentServed >= 3, $"sınır geri artmadı: en çok {server.PeakConcurrentServed} eşzamanlı");
        // Tek bağlantıyla 16 MiB / 2 MiB/sn = 8 sn; kapasite geri geldiyse belirgin biçimde kısa.
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(7), $"kapasite kullanılmadı: {result.Elapsed}");
    }

    // ---- Sessiz eşzamanlılık sınırı (madde 11, H1) ----

    [Fact]
    public async Task Silent_concurrency_limit_is_treated_as_signal_and_download_completes_over_http11()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 24L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024,
            HoldRequestsAboveConcurrency = 3,
        });

        var result = await new DownloadEngine(Opts(t => t.Stall = TimeSpan.FromMilliseconds(700))).DownloadAsync(Req(server, connections: 8));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.StallCount >= 1, "askıda tutulan istek stall sayılmadı");
        Assert.True(result.ConcurrencyReductions >= 1, "sessiz sınır bağlantı sınırını düşürmedi");
        Assert.Equal(0, result.RateLimitCount); // 429 değil
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(12), $"çok yavaş: {result.Elapsed}");
    }
}
