using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;
using BoltFetch.Throttling;
using Microsoft.Extensions.Time.Testing;

namespace BoltFetch.Tests;

/// <summary>Faz 7: canlı denetim (bağlantı/hız), dış kova, erken hedef yolu, ön izleme, AllStalled, artık dosya uyarısı.</summary>
public sealed class Phase7ControlTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public Phase7ControlTests() => Directory.CreateDirectory(_dir);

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

    private static DownloadEngineOptions Opts(Action<TuneBag>? tune = null, DownloadEngineOptions? shared = null)
    {
        var t = new TuneBag();
        tune?.Invoke(t);
        return new DownloadEngineOptions
        {
            MinSplitBytes = 64 * 1024,
            ConnectionCostFactor = 0,
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
            ProgressInterval = TimeSpan.FromMilliseconds(40),
            SnapshotInterval = TimeSpan.FromMilliseconds(100),
            StallTimeout = t.Stall,
            MaxRetries = t.MaxRetries,
            RateLimitBaseDelay = TimeSpan.FromMilliseconds(20),
            RateLimitMaxDelay = TimeSpan.FromMilliseconds(100),
            RateLimitReduceCooldown = TimeSpan.FromMilliseconds(30),
            RateLimitRecoveryInterval = t.Recovery,
            MaxRateLimitRetries = 50,
            SharedBucket = t.SharedBucket,
        };
    }

    private sealed class TuneBag
    {
        public TimeSpan Stall { get; set; } = TimeSpan.FromSeconds(15);

        public int MaxRetries { get; set; } = 5;

        public TimeSpan Recovery { get; set; } = TimeSpan.FromSeconds(30);

        public SharedTokenBucket? SharedBucket { get; set; }
    }

    private DownloadRequest Req(MockDownloadServer server, int connections = 4, string? output = null, long? maxSpeed = null) => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        OutputPath = output ?? Out(),
        HttpVersion = HttpVersionPreference.Http11,
        MaxBytesPerSecond = maxSpeed,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private sealed class Recorder : IProgress<DownloadProgress>
    {
        private readonly Lock _gate = new();
        private readonly List<DownloadProgress> _samples = [];

        public DownloadProgress? Latest
        {
            get { lock (_gate) { return _samples.Count > 0 ? _samples[^1] : null; } }
        }

        public List<DownloadProgress> Snapshot()
        {
            lock (_gate) { return [.. _samples]; }
        }

        public void Report(DownloadProgress value)
        {
            lock (_gate) { _samples.Add(value); }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null, string what = "koşul")
    {
        var deadline = Stopwatch.StartNew();
        var limit = timeout ?? TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (deadline.Elapsed > limit)
            {
                throw new TimeoutException($"Zaman aşımı: {what}");
            }

            await Task.Delay(20);
        }
    }

    // ---- SetConnections ----

    [Fact]
    public async Task SetConnections_2_to_8_to_3_changes_parallelism_and_keeps_hash()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 64L * 1024 * 1024,
            LargeChunks = true,
            // 3 hızlı + 1 yavaş bağlantı döngüsü: segmentler farklı zamanda biter, sınır düşünce gerçekten boşalır.
            BytesPerSecondPattern = [8 * 1024 * 1024, 8 * 1024 * 1024, 8 * 1024 * 1024, 1024 * 1024],
        });
        var control = new DownloadControl();
        var progress = new Recorder();
        var engine = new DownloadEngine(Opts());
        var task = engine.DownloadAsync(Req(server, connections: 2), progress, control: control);

        await WaitUntilAsync(() => progress.Latest is { PersistedBytes: > 2 * 1024 * 1024 }, what: "ilk ilerleme");
        Assert.True(server.PeakConcurrentServed <= 2);

        control.SetConnections(8);
        await WaitUntilAsync(() => progress.Latest is { ActiveConnections: >= 6 }, what: "paralelliğin artması");
        Assert.True(server.PeakConcurrentServed >= 6, $"sunucu tepesi {server.PeakConcurrentServed}");
        Assert.Equal(8, control.CurrentConnectionLimit);

        control.SetConnections(3);
        var loweredAt = progress.Snapshot().Count;
        await WaitUntilAsync(
            () => progress.Snapshot().Skip(loweredAt).Any(p => p.ActiveConnections is > 0 and <= 3),
            TimeSpan.FromSeconds(30), "sürmekte olan isteklerin boşalması");
        Assert.Equal(3, control.CurrentConnectionLimit);
        var drainedAt = loweredAt + progress.Snapshot().Skip(loweredAt).ToList().FindIndex(p => p.ActiveConnections is > 0 and <= 3);
        var getsAtDrain = server.Requests.Count(r => r.Method == "GET");

        var result = await task.WaitAsync(TimeSpan.FromMinutes(2));

        var after = progress.Snapshot().Skip(drainedAt).Where(p => p.ActiveConnections > 0).ToList();
        Assert.NotEmpty(after);
        Assert.All(after, p => Assert.True(p.ActiveConnections <= 3, $"sınır aşıldı: {p.ActiveConnections}"));
        Assert.True(server.Requests.Count(r => r.Method == "GET") > getsAtDrain, "düşürme sonrası yeni istek görülmedi (test anlamsız)");
        Assert.Equal(64L * 1024 * 1024, result.TotalBytes);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    [Fact]
    public async Task SetConnections_before_start_is_the_initial_limit()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 8L * 1024 * 1024, BytesPerSecond = 4 * 1024 * 1024 });
        var control = new DownloadControl();
        control.SetConnections(2);
        var progress = new Recorder();
        var limitSeen = new List<int?>();
        var sampler = new SamplingProgress(progress, () => limitSeen.Add(control.CurrentConnectionLimit));

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 8), sampler, control: control);

        Assert.All(progress.Snapshot(), p => Assert.True(p.ActiveConnections <= 2, $"aktif bağlantı {p.ActiveConnections}"));
        Assert.Contains(2, limitSeen);
        Assert.All(limitSeen.Where(l => l is not null), l => Assert.Equal(2, l));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    private sealed class SamplingProgress(IProgress<DownloadProgress> inner, Action sample) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            sample();
            inner.Report(value);
        }
    }

    [Fact]
    public async Task Recovery_after_429_never_exceeds_user_connection_value()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 24L * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024,
            TooManyRequestsAfter = 2,
            TooManyRequestsCount = 2,
        });
        var control = new DownloadControl();
        control.SetConnections(3); // istek 4 bağlantı ister; kullanıcı 3'e indirdi
        var maxLimit = 0;
        var reducedSeen = false;
        var progress = new Recorder();
        using var stopMonitor = new CancellationTokenSource();
        var monitor = Task.Run(async () =>
        {
            while (!stopMonitor.IsCancellationRequested)
            {
                if (control.CurrentConnectionLimit is { } limit)
                {
                    maxLimit = Math.Max(maxLimit, limit);
                    reducedSeen |= limit < 3;
                }

                await Task.Delay(5);
            }
        });

        var engine = new DownloadEngine(Opts(t => t.Recovery = TimeSpan.FromMilliseconds(150)));
        var result = await engine.DownloadAsync(Req(server, connections: 4), progress, control: control);
        await stopMonitor.CancelAsync();
        await monitor;

        Assert.True(result.ConcurrencyReductions >= 1);
        Assert.True(reducedSeen, "limit 429 sonrası düşmedi");
        Assert.True(maxLimit <= 3, $"geri artırma kullanıcı değerini aştı: {maxLimit}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    [Fact]
    public void Gate_recovery_is_capped_by_user_limit_not_ceiling()
    {
        var gate = new ConcurrencyGate(max: 32, initialLimit: 4);
        Assert.Equal(4, gate.Limit);
        Assert.Equal(32, gate.Max);

        gate.SetUserLimit(6);
        Assert.Equal(6, gate.Limit);
        Assert.True(gate.TryReduce()); // 429: 3
        Assert.Equal(3, gate.Limit);
        Assert.True(gate.TryIncrease());
        Assert.True(gate.TryIncrease());
        Assert.True(gate.TryIncrease());
        Assert.False(gate.TryIncrease()); // 6'da durur
        Assert.Equal(6, gate.Limit);

        gate.SetUserLimit(100); // tavana kırpılır
        Assert.Equal(32, gate.Limit);
        gate.SetUserLimit(0);
        Assert.Equal(1, gate.Limit);
    }

    [Fact]
    public void Gate_lowering_user_limit_never_raises_a_429_reduced_limit_and_repeat_is_noop()
    {
        var gate = new ConcurrencyGate(max: 32, initialLimit: 8);
        Assert.True(gate.TryReduce());
        Assert.True(gate.TryReduce()); // 429: 8 -> 4 -> 2
        Assert.Equal(2, gate.Limit);

        Assert.False(gate.SetUserLimit(6)); // 8 -> 6 düşürme: etkin 2 kalır
        Assert.Equal(2, gate.Limit);
        Assert.Equal(6, gate.UserLimit);

        Assert.False(gate.SetUserLimit(6)); // aynı değer: hiçbir şey değişmez
        Assert.Equal(2, gate.Limit);

        Assert.False(gate.SetUserLimit(4)); // yine düşürme: etkin 2 kalır
        Assert.Equal(2, gate.Limit);
        Assert.True(gate.SetUserLimit(10)); // artış: açık istek, etkin sınır yükselir
        Assert.Equal(10, gate.Limit);

        Assert.True(gate.SetUserLimit(3)); // etkin sınırın altına düşürme etkin sınırı da indirir
        Assert.Equal(3, gate.Limit);
    }

    [Fact]
    public async Task Same_control_for_a_second_concurrent_download_is_rejected_before_any_disk_work()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 16L * 1024 * 1024, BytesPerSecond = 1024 * 1024 });
        var control = new DownloadControl();
        var progress = new Recorder();
        using var cts = new CancellationTokenSource();
        var engine = new DownloadEngine(Opts());
        var first = engine.DownloadAsync(Req(server, 2), progress, cts.Token, control);
        await WaitUntilAsync(() => progress.Latest is not null, what: "ilk indirme");
        var before = Directory.GetFileSystemEntries(_dir).Order().ToArray();

        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.DownloadAsync(Req(server, 2, Out("second.bin")), control: control));

        Assert.Equal(before, Directory.GetFileSystemEntries(_dir).Order().ToArray());
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // Bırakıldı: aynı control yeniden kullanılabilir.
        await using var small = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100_000 });
        var again = await engine.DownloadAsync(Req(small, 2, Out("third.bin")), control: control);
        Assert.Equal(small.ExpectedSha256Hex, await HashFileAsync(again.FilePath));
    }

    [Fact]
    public async Task Lowering_gate_limit_does_not_interrupt_holders_and_blocks_new_entries()
    {
        var gate = new ConcurrencyGate(max: 8, initialLimit: 4);
        for (var i = 0; i < 4; i++)
        {
            await gate.EnterAsync(CancellationToken.None);
        }

        gate.SetUserLimit(2); // 4 yuva kullanımda: kesilmez
        var waiting = gate.EnterAsync(CancellationToken.None);
        gate.Leave();
        gate.Leave(); // 2 kullanımda: sınırda, yeni giriş hâlâ yok
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        gate.Leave(); // 1 kullanımda → giriş serbest
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Control_validates_arguments()
    {
        var control = new DownloadControl();
        Assert.Throws<ArgumentOutOfRangeException>(() => control.SetConnections(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => control.SetMaxSpeed(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => control.SetMaxSpeed(-5));
        control.SetMaxSpeed(1000);
        Assert.Equal(1000, control.MaxBytesPerSecond);
        control.SetMaxSpeed(null);
        Assert.Null(control.MaxBytesPerSecond);
    }

    // ---- SetMaxSpeed ----

    [Fact]
    public async Task SetMaxSpeed_limits_an_unlimited_download_and_null_frees_it_again()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 96L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024, // yanıt başına; 2 bağlantı ≈ 8 MB/sn
            LargeChunks = true,
        });
        var control = new DownloadControl();
        var progress = new Recorder();
        using var cts = new CancellationTokenSource();
        var task = new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 2), progress, cts.Token, control);

        await WaitUntilAsync(() => progress.Latest is { ReceivedBytes: > 3 * 1024 * 1024 }, what: "başlangıç");
        const long limit = 1024 * 1024;
        control.SetMaxSpeed(limit);
        await Task.Delay(500); // sınırdan önce okunmuş/uçuştaki baytlar bitsin

        var r0 = progress.Latest!.ReceivedBytes;
        var sw = Stopwatch.StartNew();
        await Task.Delay(2500);
        var r1 = progress.Latest!.ReceivedBytes;
        var elapsed = sw.Elapsed.TotalSeconds;
        var limitedBytes = r1 - r0;
        // Üst sınır: hız × süre + küçük okuma payı (patlama verilmez). Alt sınır: durmamış olmalı.
        Assert.True(limitedBytes <= limit * elapsed + 768 * 1024, $"sınırlı hızda {limitedBytes} bayt / {elapsed:0.0}s");
        Assert.True(limitedBytes >= limit * elapsed * 0.3, $"sınırlı hız çok düşük: {limitedBytes}");

        control.SetMaxSpeed(null);
        await Task.Delay(600);
        var r2 = progress.Latest!.ReceivedBytes;
        await Task.Delay(1000);
        var r3 = progress.Latest!.ReceivedBytes;
        Assert.True(r3 - r2 >= 3 * 1024 * 1024, $"serbest bırakılınca hız yükselmedi: {r3 - r2}");

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task Request_max_speed_still_applies_and_control_can_override_it_before_start()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 3L * 1024 * 1024 });
        var control = new DownloadControl();

        var sw = Stopwatch.StartNew();
        var limited = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 2, maxSpeed: 1024 * 1024), control: control);
        var limitedTime = sw.Elapsed;
        Assert.True(limitedTime >= TimeSpan.FromSeconds(1.5), $"istek hız sınırı uygulanmadı: {limitedTime}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(limited.FilePath));

        var control2 = new DownloadControl();
        control2.SetMaxSpeed(null); // kontrol, istekteki sınırı ezer: sınırsız
        sw.Restart();
        var free = await new DownloadEngine(Opts()).DownloadAsync(Req(server, 2, output: Out("b.bin"), maxSpeed: 64 * 1024), control: control2);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"sınırsız indirme yavaş: {sw.Elapsed}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(free.FilePath));
    }

    [Fact]
    public async Task Unlimited_bucket_slow_rule_stays_active_and_limited_bucket_disables_it()
    {
        var options = new DownloadEngineOptions { StallTimeout = TimeSpan.FromSeconds(15), SlowDuration = TimeSpan.FromSeconds(1) };
        var bucket = SharedTokenBucket.CreateUnlimited();
        var wd = new WorkerWatchdog(options, () => bucket.IsLimited);
        TimeSpan? slowSince = null;

        // Yavaş worker (medyanın %1'i): sınırsızken Slow; sınır konunca K6 gereği kapalı.
        Assert.Equal(WatchdogVerdict.Ok, wd.Evaluate(TimeSpan.Zero, 1, 100, 4, TimeSpan.Zero, ref slowSince));
        Assert.Equal(WatchdogVerdict.Slow, wd.Evaluate(TimeSpan.Zero, 1, 100, 4, TimeSpan.FromSeconds(1), ref slowSince));
        bucket.SetRate(1_000_000);
        Assert.Equal(WatchdogVerdict.Ok, wd.Evaluate(TimeSpan.Zero, 1, 100, 4, TimeSpan.FromSeconds(2), ref slowSince));
        await Task.CompletedTask;
    }

    // ---- Dış (küresel) kova ----

    [Fact]
    public async Task Two_downloads_sharing_one_outer_bucket_stay_under_the_total_limit()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 3L * 1024 * 1024 });
        var global = SharedTokenBucket.CreateUnlimited();
        global.SetRate(2L * 1024 * 1024); // toplam 2 MB/sn; kova kapasitesi (patlama) 2 MB
        var engine = new DownloadEngine(Opts(t => t.SharedBucket = global));

        var sw = Stopwatch.StartNew();
        var a = engine.DownloadAsync(Req(server, 2, Out("a.bin")));
        var b = engine.DownloadAsync(Req(server, 2, Out("b.bin")));
        var results = await Task.WhenAll(a, b);
        var elapsed = sw.Elapsed.TotalSeconds;

        // 6 MB toplam, 2 MB patlama + 2 MB/sn → en az (6-2)/2 = 2 sn. Alt sınır sabittir (zamanlayıcı yalnız geciktirir).
        Assert.True(elapsed >= 1.7, $"toplam hız sınırı aşıldı: 6 MB {elapsed:0.00} sn'de indi");
        foreach (var r in results)
        {
            Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(r.FilePath));
        }
    }

    [Fact]
    public async Task Outer_bucket_and_per_download_bucket_both_apply()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 3L * 1024 * 1024 });
        var global = SharedTokenBucket.CreateUnlimited();
        global.SetRate(64L * 1024 * 1024); // küresel gevşek; indirme başı 1 MB/sn sıkı
        var engine = new DownloadEngine(Opts(t => t.SharedBucket = global));

        var sw = Stopwatch.StartNew();
        var result = await engine.DownloadAsync(Req(server, 2, maxSpeed: 1024 * 1024));

        Assert.True(sw.Elapsed.TotalSeconds >= 1.5, $"indirme başı sınır uygulanmadı: {sw.Elapsed}");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    // ---- SharedTokenBucket birim ----

    [Fact]
    public async Task Bucket_unlimited_never_waits_and_can_be_limited_later()
    {
        var time = new FakeTimeProvider();
        var bucket = SharedTokenBucket.CreateUnlimited(time);
        Assert.False(bucket.IsLimited);
        Assert.Equal(0, bucket.BytesPerSecond);
        await bucket.ConsumeAsync(100_000_000).AsTask().WaitAsync(TimeSpan.FromSeconds(5)); // beklemez

        bucket.SetRate(1000);
        Assert.True(bucket.IsLimited);
        Assert.Equal(1000, bucket.BytesPerSecond);
        var wait = bucket.ConsumeAsync(1000).AsTask(); // patlama yok: 1 sn beklemeli
        await Task.Delay(50);
        Assert.False(wait.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1.01));
        await wait.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Bucket_waiter_wakes_when_rate_is_removed()
    {
        var time = new FakeTimeProvider();
        var bucket = new SharedTokenBucket(1000, time); // kapasite 4096
        await bucket.ConsumeAsync(4096);
        var wait = bucket.ConsumeAsync(8192).AsTask(); // ~8 sn borç
        await Task.Delay(50);
        Assert.False(wait.IsCompleted);

        bucket.SetRate(null); // zaman ilerlemeden serbest kalmalı

        await wait.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(bucket.IsLimited);
    }

    [Fact]
    public async Task Bucket_waiter_recomputes_when_rate_is_raised()
    {
        var time = new FakeTimeProvider();
        var bucket = new SharedTokenBucket(1000, time);
        await bucket.ConsumeAsync(4096);
        var wait = bucket.ConsumeAsync(8000).AsTask(); // 8 sn borç
        await Task.Delay(50);

        bucket.SetRate(1_000_000); // 8000 bayt artık 8 ms
        await Task.Delay(50);
        time.Advance(TimeSpan.FromSeconds(1));

        await wait.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Bucket_rejects_non_positive_rate_on_set()
    {
        var bucket = SharedTokenBucket.CreateUnlimited();
        Assert.Throws<ArgumentOutOfRangeException>(() => bucket.SetRate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => bucket.SetRate(-1));
    }

    // ---- TargetSelected / ProbeAsync ----

    [Fact]
    public async Task TargetSelected_fires_before_first_byte_and_matches_result_path()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2L * 1024 * 1024 });
        File.WriteAllText(Out(), "var olan dosya"); // hedef dolu → "out (1).bin"
        var control = new DownloadControl();
        TargetSelectedInfo? info = null;
        var partExistedAtNotification = true;
        var anyDataFile = true;
        control.TargetSelected += i =>
        {
            info = i;
            partExistedAtNotification = File.Exists(ResumeJournalPart(i.FinalPath));
            anyDataFile = Directory.GetFiles(_dir).Any(f => f.EndsWith(".part", StringComparison.Ordinal) || f.EndsWith(".idm.meta", StringComparison.Ordinal));
        };

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server), control: control);

        Assert.NotNull(info);
        Assert.False(partExistedAtNotification);
        Assert.False(anyDataFile);
        Assert.Equal(result.FilePath, info.FinalPath);
        Assert.Equal(Out("out (1).bin"), info.FinalPath);
        Assert.Equal("file", info.Preview.FileName);
        Assert.Equal(2L * 1024 * 1024, info.Preview.TotalBytes);
        Assert.True(info.Preview.SupportsRanges);
        Assert.Equal(ResumeValidatorKind.StrongETag, info.Preview.ValidatorKind);
        Assert.True(info.CanResume);
        Assert.False(info.Resuming);
        Assert.Equal("var olan dosya", File.ReadAllText(Out()));
    }

    private static string ResumeJournalPart(string finalPath) => finalPath + ".part";

    [Fact]
    public async Task Pause_then_resume_with_reported_path_continues_same_part_without_suffix_shift()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 16L * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024,
        });
        File.WriteAllText(Out(), "var olan dosya");
        var control = new DownloadControl();
        string? reported = null;
        control.TargetSelected += i => reported = i.FinalPath;
        var progress = new Recorder();
        using var cts = new CancellationTokenSource();
        var engine = new DownloadEngine(Opts());

        var first = engine.DownloadAsync(Req(server, 4), progress, cts.Token, control);
        await WaitUntilAsync(() => progress.Latest is { PersistedBytes: > 2 * 1024 * 1024 }, what: "ilk ilerleme");
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.NotNull(reported);
        Assert.True(File.Exists(reported + ".part"));

        var resumeControl = new DownloadControl();
        string? reportedAgain = null;
        bool? resumingAgain = null;
        resumeControl.TargetSelected += i =>
        {
            reportedAgain = i.FinalPath;
            resumingAgain = i.Resuming;
        };
        var resumed = await engine.DownloadAsync(Req(server, 4, output: reported), control: resumeControl);

        Assert.True(resumed.Resumed);
        Assert.Equal(reported, resumed.FilePath);
        Assert.Equal(reported, reportedAgain);
        Assert.True(resumingAgain);
        Assert.Equal(Out("out (1).bin"), resumed.FilePath);
        Assert.False(File.Exists(Out("out (2).bin")));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(resumed.FilePath));
    }

    [Fact]
    public async Task Server_without_range_support_reports_not_resumable()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 512 * 1024, AcceptRanges = false });
        var control = new DownloadControl();
        TargetSelectedInfo? info = null;
        control.TargetSelected += i => info = i;
        var engine = new DownloadEngine(Opts());

        var preview = await engine.ProbeAsync(Req(server));
        var result = await engine.DownloadAsync(Req(server), control: control);

        Assert.False(preview.CanResume);
        Assert.False(preview.SupportsRanges);
        Assert.NotNull(info);
        Assert.False(info.CanResume);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    [Fact]
    public async Task Weak_validator_is_reported_not_resumable()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 512 * 1024,
            WeakETag = true,
            LastModified = null, // ne güçlü ETag ne Last-Modified
        });
        var engine = new DownloadEngine(Opts());

        var preview = await engine.ProbeAsync(Req(server));
        var control = new DownloadControl();
        TargetSelectedInfo? info = null;
        control.TargetSelected += i => info = i;
        await engine.DownloadAsync(Req(server), control: control);

        Assert.True(preview.SupportsRanges);
        Assert.Equal(ResumeValidatorKind.None, preview.ValidatorKind);
        Assert.False(preview.CanResume);
        Assert.NotNull(info);
        Assert.True(info.Preview.SupportsRanges);
        Assert.False(info.CanResume);
    }

    [Fact]
    public async Task ProbeAsync_returns_name_size_and_resumability_without_touching_disk()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1_234_567,
            ContentDisposition = "attachment; filename=\"rapor.bin\"",
        });

        var preview = await new DownloadEngine(Opts()).ProbeAsync(Req(server));

        Assert.Equal("rapor.bin", preview.FileName);
        Assert.Equal(1_234_567, preview.TotalBytes);
        Assert.True(preview.CanResume);
        Assert.Equal(ResumeValidatorKind.StrongETag, preview.ValidatorKind);
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public async Task ProbeAsync_does_not_throw_on_content_encoding_and_reports_not_resumable()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100_000, Gzip = true });

        var preview = await new DownloadEngine(Opts()).ProbeAsync(Req(server));

        Assert.False(preview.CanResume);
        Assert.Equal("gzip", preview.Probe.ContentEncoding);
    }

    // ---- AllStalled ----

    [Fact]
    public async Task All_workers_stalled_reports_AllStalled_keeps_journal_and_resume_completes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            StallRangeStart = 0,
            StallFor = TimeSpan.FromSeconds(60),
            StallCount = 3, // MaxRetries(2) + 1 deneme
        });
        var engine = new DownloadEngine(Opts(t =>
        {
            t.Stall = TimeSpan.FromMilliseconds(300);
            t.MaxRetries = 2;
        }));

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => engine.DownloadAsync(Req(server, 1)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.AllStalled, ex.Code);
        Assert.Contains("sunucu yanıt vermeyi kesti", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("resume", ex.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Out() + BoltFetch.Storage.ResumeJournal.MetaSuffix), "journal korunmalı");
        Assert.False(File.Exists(Out()));

        var resumed = await engine.DownloadAsync(Req(server, 1).WithRequiredResume());

        Assert.True(resumed.Resumed);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(resumed.FilePath));
    }

    // ---- Bozuk journal'lı aday: artık dosya uyarısı ----

    [Fact]
    public async Task Skipped_corrupt_journal_candidate_leaves_files_but_reports_warning()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 512 * 1024 });
        File.WriteAllText(Out() + BoltFetch.Storage.ResumeJournal.MetaSuffix, "{ bozuk json");
        File.WriteAllBytes(Out() + ".part", [1, 2, 3]);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.Equal(Out("out (1).bin"), result.FilePath);
        Assert.True(File.Exists(Out() + BoltFetch.Storage.ResumeJournal.MetaSuffix), "başkasının olabilecek meta silinmemeli");
        Assert.True(File.Exists(Out() + ".part"));
        var warning = Assert.Single(result.Warnings);
        Assert.Contains(Out() + BoltFetch.Storage.ResumeJournal.MetaSuffix, warning, StringComparison.Ordinal);
        Assert.Contains(Out() + ".part", warning, StringComparison.Ordinal);
        Assert.Contains("silinmedi", warning, StringComparison.Ordinal);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }
}

internal static class RequestExtensions
{
    /// <summary>Aynı isteği zorunlu resume ile döndürür.</summary>
    public static DownloadRequest WithRequiredResume(this DownloadRequest r) => new()
    {
        Uri = r.Uri,
        Connections = r.Connections,
        OutputPath = r.OutputPath,
        HttpVersion = r.HttpVersion,
        ResumeMode = ResumeMode.Required,
    };
}
