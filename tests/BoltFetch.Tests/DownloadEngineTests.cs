using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;
using Microsoft.Extensions.Time.Testing;

namespace BoltFetch.Tests;

public sealed class DownloadEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public DownloadEngineTests() => Directory.CreateDirectory(_dir);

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

    private string Out(string name = "out.bin") => Path.Combine(_dir, name);

    private static DownloadEngineOptions Opts(
        TimeSpan? stall = null, double k = 0, long minSplit = 64 * 1024, int maxReProbes = 10, IDownloadStateSink? sink = null, TimeSpan? probeTimeout = null) =>
        new()
        {
            MinSplitBytes = minSplit,
            ConnectionCostFactor = k,
            StallTimeout = stall ?? TimeSpan.FromSeconds(15),
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
            ProgressInterval = TimeSpan.FromMilliseconds(50),
            SnapshotInterval = TimeSpan.FromMilliseconds(100),
            MaxReProbes = maxReProbes,
            ProbeTimeout = probeTimeout ?? TimeSpan.FromSeconds(30),
            ProbeRetryDelays = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)], // ilk probe yeniden denemesi testte hızlı
            StateSink = sink ?? NullDownloadStateSink.Instance,
        };

    private DownloadRequest Req(MockDownloadServer server, int connections = 8, long? maxSpeed = null, string? output = null) =>
        new()
        {
            Uri = server.FileUri,
            Connections = connections,
            MaxBytesPerSecond = maxSpeed,
            OutputPath = output ?? Out(),
            HttpVersion = HttpVersionPreference.Http11,
        };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private sealed class SyncProgress : IProgress<DownloadProgress>
    {
        public List<DownloadProgress> Items { get; } = [];

        public void Report(DownloadProgress value)
        {
            lock (Items)
            {
                Items.Add(value);
            }
        }
    }

    private sealed class RecordingSink : IDownloadStateSink
    {
        public List<(IReadOnlyList<SegmentRecord> Segments, DownloadOutcome Outcome, BoltFetchErrorCode? Code)> Snapshots { get; } = [];

        public ValueTask SnapshotAsync(
            IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken)
        {
            lock (Snapshots)
            {
                Snapshots.Add((segments, outcome, errorCode));
            }

            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(1024L * 1024 - 1)]
    [InlineData(10L * 1024 * 1024)]
    [InlineData(33L * 1024 * 1024)]
    public async Task Normal_DownloadsCorrectFile_WithEightConnections(long size)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = size });
        var engine = new DownloadEngine(Opts(minSplit: 1024 * 1024));

        var result = await engine.DownloadAsync(Req(server));

        Assert.Equal(Out(), result.FilePath);
        Assert.Equal(size, result.TotalBytes);
        Assert.Equal(size, new FileInfo(Out()).Length);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.False(File.Exists(Out() + ".part"));
        if (size > 0)
        {
            Assert.True(result.ConnectionsUsed >= 1);
        }
    }

    [Fact]
    public async Task Normal_LargeFile_UsesManyConnections()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 20L * 1024 * 1024 });
        var result = await new DownloadEngine(Opts(minSplit: 1024 * 1024)).DownloadAsync(Req(server));
        Assert.True(result.ConnectionsUsed > 1);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task RangeUnsupported_FallsBackToSequentialSingleConnection()
    {
        await using var server = await MockDownloadServer.StartAsync(
            new MockServerOptions { Size = 3 * 1024 * 1024, AcceptRanges = false });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.Equal(1, result.ConnectionsUsed);
        Assert.Equal(0, result.StealCount);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.DoesNotContain(server.Requests.Skip(1), r => r.Method == "GET" && r.HasHeader("Range") && r.GetHeader("Range") != "bytes=0-0");
    }

    [Fact]
    public async Task UnknownLength_WritesSequentially()
    {
        await using var server = await MockDownloadServer.StartAsync(
            new MockServerOptions { Size = 2 * 1024 * 1024 + 123, AcceptRanges = false, OmitContentLength = true });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.Equal(2 * 1024 * 1024 + 123, result.TotalBytes);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task ServerIgnoresRangeDespiteAdvertising_FailsWithRangeNotHonored()
    {
        await using var server = await MockDownloadServer.StartAsync(
            new MockServerOptions { Size = 2 * 1024 * 1024, IgnoreRange = true });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));

        Assert.Equal(BoltFetchErrorCode.RangeNotHonored, ex.Code);
        Assert.False(File.Exists(Out()));
    }

    [Fact]
    public async Task Gzip_FailsWithContentEncodingError()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100_000, Gzip = true });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));

        Assert.Equal(BoltFetchErrorCode.ContentEncodingNotIdentity, ex.Code);
        Assert.False(File.Exists(Out()));
    }

    [Theory]
    [InlineData(5L * 1024 * 1024)] // büyür: Content-Range toplamı farklı
    [InlineData(300L * 1024)] // küçülür: 416
    public async Task SizeChangesMidDownload_StopsWithRemoteFileChanged_AndNoFinalFile(long changedSize)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            SizeChangesAfterRequests = 1, // yalnız probe HEAD'i eski boyutu görür
            ChangedSize = changedSize,
        });

        var sink = new RecordingSink();
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts(sink: sink)).DownloadAsync(Req(server, 4)));

        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, ex.Code);
        Assert.False(File.Exists(Out()));
        var (_, outcome, code) = sink.Snapshots[^1];
        Assert.Equal(DownloadOutcome.Failed, outcome); // Faz 5: journal bu durumda geçersiz kılınır (K4)
        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, code);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(410)]
    public async Task ExpiringSignedUrl_IsRefreshedByReProbe_AndCompletes(int expiredStatus)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 8L * 1024 * 1024,
            RedirectStatusCode = 302,
            TokenValidRequests = 4, // HEAD + 3 istek: dördüncü worker 403 alır
            ExpiredStatusCode = expiredStatus,
        });

        var result = await new DownloadEngine(Opts(minSplit: 256 * 1024)).DownloadAsync(Req(server, 4));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.True(result.ReProbeCount >= 1, "re-probe hiç çalışmadı");
        // Her re-probe tam bir /file isteği (yeni token) demektir; eşzamanlı 403'ler tek probe'a inmeli.
        Assert.Equal(1 + result.ReProbeCount, server.TokensIssued);
        Assert.True(result.ReProbeCount <= 20, $"çok fazla re-probe: {result.ReProbeCount}");
    }

    [Fact]
    public async Task ReProbe_ToHangingServer_TimesOutInsteadOfHangingForever()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            RedirectStatusCode = 302,
            TokenValidRequests = 3, // probe HEAD + 2 istek; sonrası 403 -> re-probe
            HangFileRequestsAfter = 1, // ilk /file (probe) normal, re-probe'lar başlık göndermez
        });

        var task = new DownloadEngine(Opts(probeTimeout: TimeSpan.FromMilliseconds(100))).DownloadAsync(Req(server, 4));

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => task.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(BoltFetchErrorCode.RetriesExhausted, ex.Code);
        Assert.False(File.Exists(Out()));
    }

    [Fact]
    public async Task InitialProbe_ToHangingServer_FailsWithProbeTimeout()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { HangFileRequestsAfter = 0 });

        var task = new DownloadEngine(Opts(probeTimeout: TimeSpan.FromMilliseconds(300))).DownloadAsync(Req(server, 2));

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => task.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(BoltFetchErrorCode.ProbeTimeout, ex.Code);
        Assert.False(File.Exists(Out()));
        Assert.False(File.Exists(Out() + ".part"));
    }

    [Fact]
    public async Task InitialProbe_UserCancellation_IsNotReportedAsTimeout()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { HangFileRequestsAfter = 0 });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var task = new DownloadEngine(Opts(probeTimeout: TimeSpan.FromSeconds(30))).DownloadAsync(Req(server, 2), cancellationToken: cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task LowMaxSpeed_WithManyWorkers_IsNotMistakenForStall()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 80_000 });

        var result = await new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(1), minSplit: 10_000))
            .DownloadAsync(Req(server, 8, maxSpeed: 20_000));

        Assert.Equal(0, result.StallCount);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task UnknownLength_ShortBodyAfterRetry_TruncatesStaleBytes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            AcceptRanges = false,
            OmitContentLength = true,
            DropAfterBytes = 300_000,
            MaxDrops = 2, // probe GET + ilk worker denemesi kopar
            SizeChangesAfterRequests = 3, // HEAD, probe GET, worker#1 eski boyut; worker#2 kısa gövde
            ChangedSize = 100_000,
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 1));

        Assert.Equal(100_000, result.TotalBytes);
        Assert.Equal(100_000, new FileInfo(Out()).Length);
        Assert.Equal(server.GetExpectedBytes(0, 100_000), await File.ReadAllBytesAsync(Out()));
    }

    [Fact]
    public async Task PersistentForbidden_FailsInsteadOfLooping()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            RedirectStatusCode = 302,
            TokenValidRequests = 1, // yalnız probe HEAD'i geçer; sonrası hep 403
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(
            () => new DownloadEngine(Opts(maxReProbes: 2)).DownloadAsync(Req(server, 2)));

        Assert.Equal(BoltFetchErrorCode.HttpStatus, ex.Code);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, ex.StatusCode);
    }

    [Fact]
    public async Task DroppedConnections_AreRetried_FromPersistedOffset()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            DropAfterBytes = 300_000,
            MaxDrops = 6,
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.True(result.RetryCount >= 1);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task AlwaysDropping_ExhaustsRetries()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            DropAfterBytes = 0,
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server, 2)));

        Assert.Equal(BoltFetchErrorCode.RetriesExhausted, ex.Code);
    }

    [Fact]
    public async Task Sequential_DroppingServer_DoesNotRetryForever()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            AcceptRanges = false,
            DropAfterBytes = 300_000, // her denemede aynı yerde kopar; baştan başlandığı için ilerleme yok
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server, 4)));

        Assert.Equal(BoltFetchErrorCode.RetriesExhausted, ex.Code);
        Assert.False(File.Exists(Out()));
    }

    [Fact]
    public async Task Sequential_TransientDrops_RestartAndComplete()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            AcceptRanges = false,
            DropAfterBytes = 300_000,
            MaxDrops = 3, // probe'un Range'siz GET'i de bir kopma tüketir; worker'a 2 kopma kalır
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.True(result.RetryCount >= 1);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrossHostRedirect_WorkerRequests_RespectHeaderPolicy(bool keepOnRedirect)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            RedirectStatusCode = 302,
            CrossHost = true,
        });
        var request = new DownloadRequest
        {
            Uri = server.FileUri,
            Connections = 4,
            OutputPath = Out(),
            HttpVersion = HttpVersionPreference.Http11,
            Headers = [new("Authorization", "Bearer secret"), new("X-Api-Key", "k")],
            Cookie = "sid=1",
            KeepHeadersOnRedirect = keepOnRedirect,
        };

        await new DownloadEngine(Opts()).DownloadAsync(request);

        var secondary = server.SecondaryRequests;
        Assert.True(secondary.Count(r => r.Method == "GET") > 2, "worker GET'leri ikinci sunucuya gitmedi");
        foreach (var r in secondary)
        {
            Assert.Equal(keepOnRedirect, r.HasHeader("Authorization"));
            Assert.Equal(keepOnRedirect, r.HasHeader("X-Api-Key"));
            Assert.Equal(keepOnRedirect, r.HasHeader("Cookie"));
        }

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task SlowWorker_TailIsStolenByIdleWorkers()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 6L * 1024 * 1024,
            SlowRangeStarts = new HashSet<long> { 0 },
            SlowBytesPerSecond = 200 * 1024, // bölünmeseydi segment 0 (1.5 MB) ~7.5 sn sürerdi
        });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4));

        Assert.True(result.StealCount > 0);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(5), $"çalma işe yaramadı: {result.Elapsed}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task MaxSpeed_ThrottlesTotalRate_AndSlownessRuleStaysOff()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2_500_000 });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 4, maxSpeed: 1_000_000));

        // Kova 1 MB burst ile başlar: (2.5 - 1.0) MB / (1 MB/s) = 1.5 sn alt sınır (geniş tolerans).
        Assert.True(result.Elapsed >= TimeSpan.FromSeconds(1.0), $"çok hızlı: {result.Elapsed}");
        Assert.Equal(0, result.SlowMarkCount);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task StalledConnection_IsCancelledAndRetried()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            StallRangeStart = 0,
            StallFor = TimeSpan.FromSeconds(60),
        });

        var result = await new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(1))).DownloadAsync(Req(server, 4));

        Assert.True(result.StallCount >= 1);
        Assert.True(result.RetryCount >= 1);
        Assert.True(result.Elapsed < TimeSpan.FromSeconds(15));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task StalledConnection_WithMaxSpeed_StillRecovers_AndNoSlowMarks()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 3L * 1024 * 1024,
            StallRangeStart = 0,
            StallFor = TimeSpan.FromSeconds(60),
        });

        var result = await new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(1)))
            .DownloadAsync(Req(server, 4, maxSpeed: 4_000_000));

        Assert.True(result.StallCount >= 1);
        Assert.True(result.RetryCount >= 1);
        Assert.Equal(0, result.SlowMarkCount);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task Cancellation_LeavesPartFile_AndNoFinalFile()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 16L * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024,
        });
        using var cts = new CancellationTokenSource();
        var sink = new RecordingSink();
        var task = new DownloadEngine(Opts(sink: sink)).DownloadAsync(Req(server, 2), cancellationToken: cts.Token);

        await Task.Delay(500);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(File.Exists(Out() + ".part"));
        Assert.False(File.Exists(Out()));

        // Son anlık görüntü: kısmi ilerleme, kapsama bütün.
        var (segments, outcome, _) = sink.Snapshots[^1];
        Assert.Equal(DownloadOutcome.Cancelled, outcome);
        Assert.Equal(16L * 1024 * 1024, segments[^1].End);
        Assert.True(segments.Sum(s => s.PersistedOffset - s.Start) > 0);
        Assert.True(segments.Sum(s => s.PersistedOffset - s.Start) < 16L * 1024 * 1024);
    }

    [Fact]
    public async Task ExistingTarget_IsNotOverwritten_ByDefault()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100_000 });
        await File.WriteAllTextAsync(Out(), "eski");

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 2));

        Assert.Equal(Out("out (1).bin"), result.FilePath);
        Assert.Equal("eski", await File.ReadAllTextAsync(Out()));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out("out (1).bin")));
    }

    [Fact]
    public async Task ExistingTarget_IsReplaced_WhenOverwriteRequested()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100_000 });
        await File.WriteAllTextAsync(Out(), "eski");
        var request = new DownloadRequest
        {
            Uri = server.FileUri,
            OutputPath = Out(),
            OverwriteExisting = true,
            HttpVersion = HttpVersionPreference.Http11,
        };

        var result = await new DownloadEngine(Opts()).DownloadAsync(request);

        Assert.Equal(Out(), result.FilePath);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    [Fact]
    public async Task OutputDirectory_UsesProbedFileName()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 50_000,
            ContentDisposition = "attachment; filename=\"hello.dat\"",
        });
        var request = Req(server, 2, output: _dir);

        var result = await new DownloadEngine(Opts()).DownloadAsync(request);

        Assert.Equal(Path.Combine(_dir, "hello.dat"), result.FilePath);
    }

    [Fact]
    public async Task Progress_IsReported_AndStateSinkGetsSnapshots()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 6L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024,
        });
        var progress = new SyncProgress();
        var sink = new RecordingSink();

        var result = await new DownloadEngine(Opts(sink: sink)).DownloadAsync(Req(server, 4), progress);

        Assert.Equal(6L * 1024 * 1024, result.TotalBytes);
        lock (progress.Items)
        {
            Assert.True(progress.Items.Count >= 2);
            var last = progress.Items[^1];
            Assert.Equal(6L * 1024 * 1024, last.PersistedBytes);
            Assert.Equal(6L * 1024 * 1024, last.TotalBytes);
            Assert.All(progress.Items, p => Assert.True(p.PersistedBytes <= p.ReceivedBytes));
            for (var i = 1; i < progress.Items.Count; i++)
            {
                Assert.True(progress.Items[i].PersistedBytes >= progress.Items[i - 1].PersistedBytes);
            }
        }

        lock (sink.Snapshots)
        {
            Assert.True(sink.Snapshots.Count >= 2);
            var (segments, outcome, code) = sink.Snapshots[^1];
            Assert.Equal(DownloadOutcome.Completed, outcome);
            Assert.Null(code);
            Assert.Equal(6L * 1024 * 1024, segments.Sum(s => s.PersistedOffset - s.Start));
        }
    }

    // --- saf mantık testleri ---

    [Fact]
    public async Task UrlRefresher_ConcurrentRefreshes_ProbeOnlyOnce()
    {
        var baseline = Probe(new Uri("http://h/a"), 1000, "\"e\"");
        var calls = 0;
        var refresher = new UrlRefresher(baseline, async ct =>
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(100, ct);
            return Probe(new Uri("http://h/b"), 1000, "\"e\"");
        });

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => refresher.RefreshAsync(0, CancellationToken.None)));

        Assert.Equal(1, calls);
        Assert.Equal(1, refresher.ProbeCount);
        Assert.Equal(new Uri("http://h/b"), refresher.Current.Uri);
        Assert.Equal(1, refresher.Current.Generation);
    }

    [Fact]
    public async Task UrlRefresher_DetectsChangedFile()
    {
        var baseline = Probe(new Uri("http://h/a"), 1000, "\"e\"");
        var sizeChanged = new UrlRefresher(baseline, _ => Task.FromResult(Probe(new Uri("http://h/b"), 1001, "\"e\"")));
        var etagChanged = new UrlRefresher(baseline, _ => Task.FromResult(Probe(new Uri("http://h/b"), 1000, "\"other\"")));

        var a = await Assert.ThrowsAsync<BoltFetchException>(() => sizeChanged.RefreshAsync(0, CancellationToken.None));
        var b = await Assert.ThrowsAsync<BoltFetchException>(() => etagChanged.RefreshAsync(0, CancellationToken.None));

        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, a.Code);
        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, b.Code);
    }

    private static ProbeResult Probe(Uri uri, long total, string etag) =>
        new(uri, total, true, etag, false, null, null, "f.bin", null, new Version(1, 1));

    [Fact]
    public void Watchdog_StallIsDetected_EvenWithMaxSpeed()
    {
        var options = new DownloadEngineOptions { StallTimeout = TimeSpan.FromSeconds(15) };
        TimeSpan? slowSince = null;

        foreach (var maxSpeed in new[] { true, false })
        {
            var wd = new WorkerWatchdog(options, maxSpeed);
            Assert.Equal(WatchdogVerdict.Ok, wd.Evaluate(TimeSpan.FromSeconds(14), 100, 100, 4, TimeSpan.Zero, ref slowSince));
            Assert.Equal(WatchdogVerdict.Stalled, wd.Evaluate(TimeSpan.FromSeconds(15), 0, 100, 4, TimeSpan.Zero, ref slowSince));
        }
    }

    [Fact]
    public void Watchdog_SlownessRule_FiresAfterDuration_ButNotWithMaxSpeed()
    {
        var options = new DownloadEngineOptions { SlowRatio = 0.1, SlowDuration = TimeSpan.FromSeconds(5), SlowRuleMinWorkers = 3 };
        var wd = new WorkerWatchdog(options, maxSpeedActive: false);
        var wdMax = new WorkerWatchdog(options, maxSpeedActive: true);
        TimeSpan? slow = null, slowMax = null;

        Assert.Equal(WatchdogVerdict.Ok, wd.Evaluate(TimeSpan.Zero, 5, 100, 4, TimeSpan.FromSeconds(1), ref slow));
        Assert.Equal(WatchdogVerdict.Ok, wd.Evaluate(TimeSpan.Zero, 5, 100, 4, TimeSpan.FromSeconds(5), ref slow));
        Assert.Equal(WatchdogVerdict.Slow, wd.Evaluate(TimeSpan.Zero, 5, 100, 4, TimeSpan.FromSeconds(6.1), ref slow));

        Assert.Equal(WatchdogVerdict.Ok, wdMax.Evaluate(TimeSpan.Zero, 5, 100, 4, TimeSpan.FromSeconds(1), ref slowMax));
        Assert.Equal(WatchdogVerdict.Ok, wdMax.Evaluate(TimeSpan.Zero, 5, 100, 4, TimeSpan.FromSeconds(60), ref slowMax));
    }

    [Fact]
    public void Watchdog_RecoveringWorker_ResetsSlowTimer_AndFewPeersDisableRule()
    {
        var options = new DownloadEngineOptions { SlowDuration = TimeSpan.FromSeconds(5), SlowRuleMinWorkers = 3 };
        var wd = new WorkerWatchdog(options, maxSpeedActive: false);
        TimeSpan? slow = null;

        wd.Evaluate(TimeSpan.Zero, 5, 100, 4, TimeSpan.FromSeconds(1), ref slow);
        Assert.NotNull(slow);
        wd.Evaluate(TimeSpan.Zero, 50, 100, 4, TimeSpan.FromSeconds(2), ref slow); // toparlandı
        Assert.Null(slow);
        Assert.Equal(WatchdogVerdict.Ok, wd.Evaluate(TimeSpan.Zero, 1, 100, 2, TimeSpan.FromSeconds(100), ref slow)); // 2 eş < 3
    }

    [Fact]
    public void SpeedTracker_ComputesSlidingWindowRates_AndMedian()
    {
        var time = new FakeTimeProvider();
        time.Advance(TimeSpan.FromSeconds(10));
        var tracker = new SpeedTracker(TimeSpan.FromSeconds(5), time);

        for (var i = 0; i < 20; i++)
        {
            tracker.Record(1, 100_000); // 1 MB/s
            tracker.Record(2, 50_000); // 0.5 MB/s
            tracker.Record(3, 10_000); // 0.1 MB/s
            time.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.InRange(tracker.GetWorkerBytesPerSecond(1), 900_000, 1_100_000);
        Assert.InRange(tracker.GetWorkerBytesPerSecond(3), 90_000, 110_000);
        Assert.InRange(tracker.TotalBytesPerSecond, 1_450_000, 1_750_000);
        Assert.InRange(tracker.MedianWorkerBytesPerSecond([1, 2, 3]), 450_000, 550_000);

        time.Advance(TimeSpan.FromSeconds(6)); // pencere boşalır
        Assert.Equal(0, tracker.TotalBytesPerSecond);
        Assert.Equal(TimeSpan.FromSeconds(10), SpeedTracker.EstimateEta(1_000_000, 100_000));
        Assert.Null(SpeedTracker.EstimateEta(1000, 0));
    }
}
