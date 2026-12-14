using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 27b: Retry-After kapısı, dayanıklı ilk probe, Range kaybının görünür olması.</summary>
[Collection("Queue")]
public sealed class Phase27bTests : IDisposable
{
    private const long Size = 6L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase27b-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];
    private volatile bool _failConnects;

    public Phase27bTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var m in _managers)
        {
            try
            {
                m.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
            }
            catch (Exception)
            {
            }
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Out(string name = "out.bin") => Path.Combine(_dir, name);

    private static DownloadEngineOptions Base(Action<System.Net.Http.SocketsHttpHandler>? configure = null) => new()
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(50),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
        ProbeRetryDelays = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)],
        ProbeAttemptTimeout = TimeSpan.FromSeconds(5),
        MaxRetryAfter = TimeSpan.FromMilliseconds(500),
        RateLimitBaseDelay = TimeSpan.FromMilliseconds(20),
        RateLimitMaxDelay = TimeSpan.FromMilliseconds(100),
        RateLimitReduceCooldown = TimeSpan.FromMilliseconds(30),
        // Varsayılan 30 sn: bağlantı sınırı yalnız sunucunun Retry-After aralığıyla (RequestGate.ServerPacing) geri kazanılabilir.
        RateLimitRecoveryInterval = TimeSpan.FromSeconds(30),
        ConfigureHandler = configure,
    };

    private DownloadRequest Req(MockDownloadServer server, int connections = 4, string name = "out.bin") => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        OutputPath = Out(name),
        HttpVersion = HttpVersionPreference.Http11,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private static string Sha256Hex(int seed, long size) => Convert.ToHexString(DeterministicContent.Sha256(seed, size)).ToLowerInvariant();

    private static Action<System.Net.Http.SocketsHttpHandler> FailingConnects(int port, Func<bool> shouldFail, Action? onConnect = null) =>
        handler => handler.ConnectCallback = async (ctx, ct) =>
        {
            if (ctx.DnsEndPoint.Port == port)
            {
                onConnect?.Invoke();
                if (shouldFail())
                {
                    throw new SocketException((int)SocketError.ConnectionRefused);
                }
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(ctx.DnsEndPoint, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };

    private sealed class CancelAtProgress(CancellationTokenSource cts, long threshold) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            if (value.PersistedBytes >= threshold && !cts.IsCancellationRequested)
            {
                ThreadPool.QueueUserWorkItem(_ => cts.Cancel());
            }
        }
    }

    /// <summary>İndirmeyi persisted >= eşik olunca iptal eder (journal + .part kalır); sunucu hız sınırı sonra kaldırılır.</summary>
    private async Task CancelMidwayAsync(MockDownloadServer server, DownloadRequest request, long threshold = 1536 * 1024)
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DownloadEngine(Base()).DownloadAsync(request, new CancelAtProgress(cts, threshold), cts.Token));
        server.Options.BytesPerSecond = null;
    }

    private static long RequestedBytes(MockDownloadServer server, int skip = 0)
    {
        long requested = 0;
        foreach (var r in server.Requests.Skip(skip))
        {
            if (r.Method == "GET" && r.GetHeader("Range") is { } range && range != "bytes=0-0" && range.StartsWith("bytes=", StringComparison.Ordinal))
            {
                var parts = range["bytes=".Length..].Split('-');
                var from = long.Parse(parts[0]);
                var to = parts[1].Length == 0 ? Size - 1 : long.Parse(parts[1]);
                requested += to - from + 1;
            }
        }

        return requested;
    }

    private DownloadMetadata LoadMeta()
    {
        var (status, meta) = ResumeJournal.TryLoad(Out());
        Assert.Equal(JournalLoadStatus.Ok, status);
        return meta!;
    }

    /// <summary>
    /// Devamda her yarım segment journal ofsetinden istenir (Range başlangıcı == PersistedOffset) ve yazılmış aralık yeniden istenmez.
    /// </summary>
    private static void AssertResumedFromJournalOffsets(DownloadMetadata meta, MockDownloadServer server, int skip)
    {
        var ranges = new List<(long From, long To)>();
        foreach (var r in server.Requests.Skip(skip))
        {
            if (r.Method == "GET" && r.GetHeader("Range") is { } range && range != "bytes=0-0" && range.StartsWith("bytes=", StringComparison.Ordinal))
            {
                var parts = range["bytes=".Length..].Split('-');
                ranges.Add((long.Parse(parts[0]), parts[1].Length == 0 ? long.MaxValue : long.Parse(parts[1])));
            }
        }

        var partial = meta.Segments.Where(s => s.PersistedOffset > s.Start && s.PersistedOffset < s.End).ToList();
        Assert.NotEmpty(partial);
        foreach (var s in partial)
        {
            Assert.Contains(ranges, r => r.From == s.PersistedOffset);
        }

        foreach (var (from, to) in ranges)
        {
            foreach (var s in meta.Segments.Where(s => s.PersistedOffset > s.Start))
            {
                Assert.False(from < s.PersistedOffset && to >= s.Start, $"[{from}-{to}] zaten yazılmış [{s.Start}, {s.PersistedOffset}) aralığını yeniden istedi");
            }
        }
    }

    // ---- Retry-After kapısı ----

    [Fact]
    public async Task Gate_paces_new_requests_after_429_and_connections_grow_beyond_one()
    {
        // Sunucu: kabul edilen iki GET arası >= 300 ms, aksi 429 + Retry-After. Motor Retry-After'ı 500 ms'ye kısar.
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            BytesPerSecond = 256 * 1024, // her 512 KiB'lık segment ~2 sn akar: kapıdan 500 ms arayla açılan istekler çakışır
            MinRequestInterval = TimeSpan.FromMilliseconds(300),
            RetryAfter = "1",
        });
        var path = Out();

        var result = await new DownloadEngine(Base()).DownloadAsync(Req(server, 4)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(Sha256Hex(42, 2L * 1024 * 1024), await HashFileAsync(result.FilePath));
        Assert.True(File.Exists(path));

        var limited = server.RateLimitedAt;
        var arrivals = server.GetArrivals.OrderBy(static t => t).ToList();
        Assert.NotEmpty(limited); // ilk dalga 429 aldı
        // Kapı olmadan her park eden worker aynı anda geri gelirdi (429 fırtınası); kapıyla yalnız ilk dalga (4 bağlantı - 1) 429 alır.
        Assert.True(limited.Count <= 3 + 1, $"429 sayısı beklenenden fazla: {limited.Count}");
        // İlk dalgadan (ilk 100 ms) sonra gelen istekler tek tek ve aralıklı: komşu iki geliş arası en az 250 ms.
        var afterFirstWave = arrivals.Where(t => t > arrivals[0] + TimeSpan.FromMilliseconds(100)).ToList();
        Assert.NotEmpty(afterFirstWave);
        for (var i = 1; i < afterFirstWave.Count; i++)
        {
            Assert.True(
                afterFirstWave[i] - afterFirstWave[i - 1] >= TimeSpan.FromMilliseconds(250),
                $"Kapı süresinde ek istek: {(afterFirstWave[i] - afterFirstWave[i - 1]).TotalMilliseconds:0} ms arayla");
        }

        Assert.True(server.PeakConcurrentServed >= 2, $"Bağlantılar 1'de kaldı (tepe {server.PeakConcurrentServed}).");
    }

    [Fact]
    public void Controller_recovers_at_server_retry_after_pace_instead_of_waiting_the_default_interval()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        time.Advance(TimeSpan.FromSeconds(100));
        var options = new DownloadEngineOptions
        {
            TimeProvider = time,
            RateLimitReduceCooldown = TimeSpan.FromSeconds(1),
            RateLimitRecoveryInterval = TimeSpan.FromSeconds(30),
        };
        var controller = new ConcurrencyController(8, options);
        Assert.True(controller.OnSignal(soloAttempt: false).Reduced);
        var reduced = controller.Gate.Limit;

        time.Advance(TimeSpan.FromSeconds(9));
        Assert.False(controller.TryRecover(TimeSpan.FromSeconds(10))); // aralık dolmadı
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(controller.TryRecover()); // varsayılan 30 sn dolmadı
        Assert.True(controller.TryRecover(TimeSpan.FromSeconds(10))); // sunucunun 10 sn'lik aralığı doldu
        Assert.Equal(reduced + 1, controller.Gate.Limit);
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.True(controller.TryRecover(TimeSpan.FromSeconds(10))); // her aralıkta bir bağlantı daha
        Assert.Equal(reduced + 2, controller.Gate.Limit);
    }

    [Fact]
    public async Task Gate_is_a_noop_until_rate_limited_then_spaces_tickets_by_retry_after()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var options = new DownloadEngineOptions { TimeProvider = time, RateLimitBaseDelay = TimeSpan.FromSeconds(1) };
        var gate = new RequestGate(options);

        Assert.Null(await gate.AcquireAsync(CancellationToken.None)); // 429 yok: bekleme yok, bilet yok
        Assert.Equal(TimeSpan.FromSeconds(30), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // 429 yok: varsayılan

        gate.OnRateLimited(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(30), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // gövde akışı yok: hızlandırma yok
        gate.NoteStreamStarted(); // ilk pozitif gövde okuması
        Assert.Equal(TimeSpan.FromSeconds(10), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // hızlandırılmış: Retry-After aralığı
        gate.NoteStreamEnded();
        Assert.Equal(TimeSpan.FromSeconds(10), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // 429'dan sonra akış başlamıştı
        gate.OnRateLimited(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(30), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // yeni 429: yeniden akış beklenir
        var first = gate.AcquireAsync(CancellationToken.None).AsTask();
        var second = gate.AcquireAsync(CancellationToken.None).AsTask();
        await Task.Delay(50);
        Assert.False(first.IsCompleted); // kapalı süre dolmadı

        time.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(50);
        var winner = first.IsCompleted ? first : second;
        var loser = ReferenceEquals(winner, first) ? second : first;
        Assert.True(winner.IsCompleted);
        var winnerTicket = await winner;
        Assert.NotNull(winnerTicket);
        Assert.False(loser.IsCompleted); // tek bilet: biri bırakana kadar diğeri bekler

        winnerTicket.Dispose();
        await Task.Delay(50);
        Assert.False(loser.IsCompleted); // bırakıldı ama aralık (10 sn, gönderim anından) dolmadı
        time.Advance(TimeSpan.FromSeconds(10));
        var ticket = await loser.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(ticket);
        ticket.Dispose();

        // Sessiz kalınca (3 x aralık) aralıklı kip kendiliğinden biter.
        time.Advance(TimeSpan.FromSeconds(31));
        Assert.Null(await gate.AcquireAsync(CancellationToken.None));
    }

    // ---- Dayanıklı ilk probe ----

    [Fact]
    public async Task Probe_429_honors_retry_after_and_retries_without_get_fallback()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 512 * 1024,
            HeadRateLimitCount = 2,
            RetryAfter = "1", // motor 500 ms'ye kısar
        });
        var sw = Stopwatch.StartNew();

        var result = await new DownloadEngine(Base()).DownloadAsync(Req(server, 2)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(900), $"Retry-After beklenmedi: {sw.Elapsed.TotalMilliseconds:0} ms");
        Assert.Equal(Sha256Hex(42, 512 * 1024), await HashFileAsync(result.FilePath));
        // HEAD 429'dan sonra ek GET denenmez: ilk üç istek HEAD'dir (2 x 429 + başarılı).
        Assert.Equal(["HEAD", "HEAD", "HEAD"], server.Requests.Take(3).Select(static r => r.Method));
        Assert.Equal(2, server.RateLimitedAt.Count);
    }

    [Fact]
    public async Task Probe_429_beyond_attempt_budget_fails_with_rate_limited()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 512 * 1024,
            HeadRateLimitCount = 100,
            RetryAfter = "0",
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(Base()).DownloadAsync(Req(server, 2)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.RateLimited, ex.Code);
        Assert.Equal(3, server.Requests.Count(static r => r.Method == "HEAD")); // bütçe: 3 deneme, 429 döngüsü yok
        Assert.False(File.Exists(Out()));
    }

    [Fact]
    public async Task Resume_probe_survives_two_failed_connects_and_continues_from_journal_offset()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        var request = Req(server);
        await CancelMidwayAsync(server, request);
        var metaBefore = LoadMeta();
        var requestsBefore = server.Requests.Count;

        // İlk iki deneme bağlanamaz (HEAD + GET yedeği = deneme başına 2 bağlantı), üçüncüsü başarılı.
        var connects = 0;
        var statuses = new List<ProbeStatusInfo>();
        var control = new DownloadControl();
        control.ProbeStatus += statuses.Add;
        var options = Base(FailingConnects(server.BaseUri.Port, () => connects <= 4, () => Interlocked.Increment(ref connects)));

        var result = await new DownloadEngine(options).DownloadAsync(request, control: control).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(result.Resumed);
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(result.FilePath));
        // Kaldığı yerden devam: baştan indirilseydi toplam Size kadar istenirdi.
        Assert.True(RequestedBytes(server, requestsBefore) <= Size - 1024 * 1024, $"İstenen bayt: {RequestedBytes(server, requestsBefore)}");
        AssertResumedFromJournalOffsets(metaBefore, server, requestsBefore);
        Assert.Contains(statuses, static s => s.Kind == ProbeStatusKind.Connecting && s.Attempt == 2 && s.MaxAttempts == 3);
        Assert.Contains(statuses, static s => s.Kind == ProbeStatusKind.Connecting && s.Attempt == 3);
        Assert.Contains(statuses, static s => s.Kind == ProbeStatusKind.Waiting && !s.ServerBusy);
    }

    [Fact]
    public async Task Resume_probe_failing_all_attempts_keeps_part_and_meta_and_retry_continues()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        var request = Req(server);
        await CancelMidwayAsync(server, request);
        var partBefore = await HashFileAsync(ResumeJournal.PartPathFor(Out()));
        var metaBefore = await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(Out()));
        var journalBefore = LoadMeta();
        var requestsBefore = server.Requests.Count;

        var failing = Base(FailingConnects(server.BaseUri.Port, () => true));
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(failing).DownloadAsync(request).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.ProbeTimeout, ex.Code);
        Assert.Contains("Devam", ex.Message);
        Assert.Equal(partBefore, await HashFileAsync(ResumeJournal.PartPathFor(Out())));
        Assert.Equal(metaBefore, await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(Out())));

        // Sonra (Retry/Devam) aynı istek: kısmi veriden sürer.
        var result = await new DownloadEngine(Base()).DownloadAsync(request).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(result.Resumed);
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(result.FilePath));
        Assert.True(RequestedBytes(server, requestsBefore) <= Size - 1024 * 1024);
        AssertResumedFromJournalOffsets(journalBefore, server, requestsBefore);
    }

    [Fact]
    public async Task User_cancellation_during_probe_backoff_is_immediate()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 512 * 1024 });
        var options = Base(FailingConnects(server.BaseUri.Port, () => true));
        var slow = new DownloadEngineOptions
        {
            ProbeRetryDelays = [TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)],
            ConfigureHandler = options.ConfigureHandler,
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        var sw = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DownloadEngine(slow).DownloadAsync(Req(server, 2), cancellationToken: cts.Token).WaitAsync(TimeSpan.FromSeconds(20)));

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"İptal beklemeyi kesmedi: {sw.Elapsed.TotalSeconds:0.0} sn");
    }

    // ---- Range kaybı / yönetici ----

    private DownloadManager NewManager(Func<bool>? failConnects = null, int? port = null)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = Path.Combine(_dir, "state", "queue.json"),
            EngineOptionsFactory = bucket => new DownloadEngineOptions
            {
                MinSplitBytes = 64 * 1024,
                ConnectionCostFactor = 0,
                RetryBaseDelay = TimeSpan.FromMilliseconds(10),
                ProgressInterval = TimeSpan.FromMilliseconds(40),
                SnapshotInterval = TimeSpan.FromMilliseconds(100),
                ProbeRetryDelays = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)],
                ConfigureHandler = failConnects is null
                    ? null
                    : FailingConnects(Volatile.Read(ref _port), failConnects),
                SharedBucket = bucket,
            },
        });
        manager.Start();
        _managers.Add(manager);
        return manager;
    }

    private int _port;

    private static async Task WaitUntilAsync(Func<bool> condition, string what, TimeSpan? timeout = null)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > (timeout ?? TimeSpan.FromSeconds(60)))
            {
                throw new TimeoutException($"Zaman aşımı: {what}");
            }

            await Task.Delay(15);
        }
    }

    private AddDownloadRequest AddReq(MockDownloadServer server) => new()
    {
        Uri = server.FileUri,
        TargetFolder = Path.Combine(_dir, "dl"),
        FileName = "out.bin",
        Connections = 2,
        HttpVersion = HttpVersionPreference.Http11,
        StartImmediately = true,
    };

    private static async Task<DownloadItem> PauseWithProgressAsync(DownloadManager m, Guid id, long minBytes = 2L * 1024 * 1024)
    {
        await WaitUntilAsync(
            () => m.Get(id) is { State: DownloadState.Downloading, FinalPath: not null, PersistedBytes: var b } && b >= minBytes, "ilerleme");
        Assert.Equal(PauseResult.Paused, await m.PauseAsync(id));
        var item = m.Get(id)!;
        Assert.Equal(DownloadState.Paused, item.State);
        return item;
    }

    [Fact]
    public async Task Range_support_lost_on_resume_marks_item_restarted_from_scratch()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        var manager = NewManager();
        var seen = new List<DownloadItem>();
        manager.ItemChanged += item =>
        {
            lock (seen)
            {
                seen.Add(item);
            }
        };
        var id = manager.Add(AddReq(server)).Id;
        var paused = await PauseWithProgressAsync(manager, id);
        Assert.False(paused.RestartedFromScratch);

        server.Options.AcceptRanges = false; // sunucu artık Range desteklemiyor (HEAD'de Accept-Ranges yok, Range yok sayılır)
        server.Options.BytesPerSecond = null;
        Assert.True(manager.Resume(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Completed, "tamamlanma");

        var done = manager.Get(id)!;
        Assert.True(done.RestartedFromScratch);
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(done.FinalPath!));
        lock (seen)
        {
            // "İndiriliyor (baştan)" indirme sırasında görünür olmuştu (yalnız bitişte değil).
            Assert.Contains(seen, static i => i.State == DownloadState.Downloading && i.RestartedFromScratch);
        }
    }

    [Fact]
    public async Task Manager_failed_probe_shows_status_note_keeps_files_and_retry_resumes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        Volatile.Write(ref _port, server.BaseUri.Port);
        var manager = NewManager(() => _failConnects);
        var notes = new List<string>();
        manager.ItemChanged += item =>
        {
            if (item.StatusNote is { } note)
            {
                lock (notes)
                {
                    notes.Add(note);
                }
            }
        };
        var id = manager.Add(AddReq(server)).Id;
        var paused = await PauseWithProgressAsync(manager, id);
        var part = ResumeJournal.PartPathFor(paused.FinalPath!);
        var meta = ResumeJournal.MetaPathFor(paused.FinalPath!);
        var partBefore = await HashFileAsync(part);
        var metaBefore = await File.ReadAllTextAsync(meta);

        _failConnects = true;
        server.Options.BytesPerSecond = null;
        Assert.True(manager.Resume(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");

        var failed = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.ProbeTimeout, failed.ErrorCode);
        Assert.Equal(SuggestedAction.ResumeLater, ErrorCatalog.Get(failed.ErrorCode!.Value, failed.HttpStatus).Action);
        Assert.Null(failed.StatusNote);
        Assert.Equal(partBefore, await HashFileAsync(part));
        Assert.Equal(metaBefore, await File.ReadAllTextAsync(meta));
        lock (notes)
        {
            Assert.Contains(notes, static n => n.Contains("deneme 2/3", StringComparison.Ordinal));
        }

        _failConnects = false;
        Assert.True(manager.Retry(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Completed, "tamamlanma");
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(manager.Get(id)!.FinalPath!));
        Assert.False(manager.Get(id)!.RestartedFromScratch);
    }

    [Fact]
    public void Resume_not_safe_suggests_restart_from_scratch()
    {
        Assert.Equal(SuggestedAction.RestartFromScratch, ErrorCatalog.Get(BoltFetchErrorCode.ResumeNotSafe).Action);
        Assert.Equal(SuggestedAction.ResumeLater, ErrorCatalog.Get(BoltFetchErrorCode.ProbeTimeout).Action);
    }

    [Fact]
    public async Task RestartFromScratch_on_failed_item_discards_partial_data_and_downloads_everything_again()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        Volatile.Write(ref _port, server.BaseUri.Port);
        var manager = NewManager(() => _failConnects);
        var id = manager.Add(AddReq(server)).Id;
        Assert.False(manager.RestartFromScratch(id)); // Failed değil: reddedilir
        var paused = await PauseWithProgressAsync(manager, id);

        _failConnects = true;
        server.Options.BytesPerSecond = null;
        Assert.True(manager.Resume(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");
        Assert.True(File.Exists(ResumeJournal.PartPathFor(paused.FinalPath!)));
        var requestsBefore = server.Requests.Count;

        _failConnects = false;
        Assert.True(manager.RestartFromScratch(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Completed, "tamamlanma");

        var done = manager.Get(id)!;
        Assert.True(done.RestartedFromScratch);
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(done.FinalPath!));
        Assert.True(RequestedBytes(server, requestsBefore) >= Size, $"Baştan indirilmedi: {RequestedBytes(server, requestsBefore)}");
    }

    // ---- REVISE 1 ----

    [Fact]
    public async Task Rev1_P1_restart_with_undeletable_meta_leaves_part_untouched()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        var request = Req(server);
        await CancelMidwayAsync(server, request);
        var part = ResumeJournal.PartPathFor(Out());
        var partBefore = await HashFileAsync(part);
        var metaBefore = await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(Out()));

        // Bir okuyucu meta'yı silinmeye izin vermeden açık tutuyor (Windows paylaşım ihlali).
        await using (var holder = new FileStream(ResumeJournal.MetaPathFor(Out()), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var restart = new DownloadRequest
            {
                Uri = request.Uri, Connections = 4, OutputPath = request.OutputPath, HttpVersion = HttpVersionPreference.Http11,
                ResumeMode = ResumeMode.Never,
            };
            var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
                new DownloadEngine(Base()).DownloadAsync(restart).WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(BoltFetchErrorCode.DiskWriteFailed, ex.Code);
        }

        Assert.Equal(partBefore, await HashFileAsync(part));
        Assert.Equal(metaBefore, await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(Out())));
    }

    [Fact]
    public async Task Rev1_P2_persistent_429_ends_with_rate_limited_instead_of_looping()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0, // her içerik GET'i 429
            RetryAfter = "1",
        });
        var options = new DownloadEngineOptions
        {
            MinSplitBytes = 64 * 1024, ConnectionCostFactor = 0, RetryBaseDelay = TimeSpan.FromMilliseconds(10),
            MaxRetryAfter = TimeSpan.FromMilliseconds(100), RateLimitBaseDelay = TimeSpan.FromMilliseconds(20),
            RateLimitMaxDelay = TimeSpan.FromMilliseconds(100), RateLimitReduceCooldown = TimeSpan.FromMilliseconds(30),
            RateLimitRecoveryInterval = TimeSpan.FromMilliseconds(300), MaxRateLimitRetries = 3,
        };

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(options).DownloadAsync(Req(server, 3)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.RateLimited, ex.Code);
    }

    [Fact]
    public async Task Rev1_P3_head_ok_without_accept_ranges_then_get_429_retries_get_only_and_resumes_from_journal()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = Size, BytesPerSecond = 1024 * 1024, HideAcceptRangesHeader = true, RetryAfter = "1",
        });
        var request = Req(server);
        await CancelMidwayAsync(server, request);
        var journal = LoadMeta();
        var requestsBefore = server.Requests.Count;
        server.Options.ProbeGetRateLimitCount = 2; // sayaç kümülatif: ilk çalışmanın probe GET'i 1'i tüketti, devamdaki ilk probe GET'i 429 alır

        var result = await new DownloadEngine(Base()).DownloadAsync(request).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(result.Resumed); // Range kaybı sayılmadı, .part silinmedi
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(result.FilePath));
        var after = server.Requests.Skip(requestsBefore).ToList();
        Assert.Single(after, static r => r.Method == "HEAD"); // başarılı HEAD adımı tekrarlanmadı
        Assert.Equal(2, after.Count(static r => r.Method == "GET" && r.GetHeader("Range") == "bytes=0-0"));
        AssertResumedFromJournalOffsets(journal, server, requestsBefore);
    }

    [Fact]
    public async Task Rev1_P4_retry_after_zero_still_closes_gate_for_a_positive_time()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var gate = new RequestGate(new DownloadEngineOptions { TimeProvider = time, RateLimitBaseDelay = TimeSpan.FromSeconds(1) });

        gate.OnRateLimited(TimeSpan.Zero, TimeSpan.Zero); // Retry-After: 0
        var pending = gate.AcquireAsync(CancellationToken.None).AsTask();
        await Task.Delay(50);
        Assert.False(pending.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(1));
        var ticket = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(ticket);
        ticket.Dispose();
    }

    [Fact]
    public async Task Rev1_P5_restart_from_scratch_discards_same_url_journal_even_when_final_path_was_never_recorded()
    {
        // Doğrulayıcısız (zayıf ETag, Last-Modified yok) journal diskte: ilk çalışma hedef olayından önce ResumeNotSafe verir (FinalPath null).
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = Size, BytesPerSecond = 1024 * 1024, ETag = "\"w1\"", WeakETag = true, LastModified = null,
        });
        var folder = Path.Combine(_dir, "dl");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, "out.bin");
        await CancelMidwayAsync(server, new DownloadRequest
        {
            Uri = server.FileUri, Connections = 4, OutputPath = target, HttpVersion = HttpVersionPreference.Http11,
        });
        Assert.True(File.Exists(ResumeJournal.MetaPathFor(target)));

        var manager = NewManager();
        var id = manager.Add(AddReq(server)).Id; // hedef: dl/out.bin
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");
        var failed = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.ResumeNotSafe, failed.ErrorCode);
        Assert.Equal(target, failed.FinalPath); // hedef olayı gelmedi ama hata hedefi taşıdı: öğe FinalPath'i bununla doldurdu
        var requestsBefore = server.Requests.Count;

        Assert.True(manager.RestartFromScratch(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Completed, "tamamlanma");

        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(manager.Get(id)!.FinalPath!));
        Assert.True(RequestedBytes(server, requestsBefore) >= Size, $"Baştan indirilmedi: {RequestedBytes(server, requestsBefore)}");
    }

    [Fact]
    public async Task Rev1_P6_ticket_is_held_until_first_body_byte_not_until_headers()
    {
        // Probe'daki 429 kapıyı aralıklı kipe alır (aralık 300 ms). İlk Range'li gövde başlıkları gönderip 1,5 sn bayt vermez:
        // ikinci istek bilet bırakılana (ilk bayt) kadar gönderilmemeli (başlıkta bırakılsaydı ~300 ms sonra giderdi).
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, HeadRateLimitCount = 1, RetryAfter = "1",
            StallAnyRange = true, StallCount = 1, StallFor = TimeSpan.FromMilliseconds(1500),
        });
        var options = Base();

        var result = await new DownloadEngine(options).DownloadAsync(Req(server, 2)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(Sha256Hex(42, 1024 * 1024), await HashFileAsync(result.FilePath));
        var arrivals = server.GetArrivals.OrderBy(static t => t).ToList();
        Assert.True(arrivals.Count >= 2);
        Assert.True(arrivals[1] - arrivals[0] >= TimeSpan.FromMilliseconds(1200), $"İkinci istek erken gitti: {(arrivals[1] - arrivals[0]).TotalMilliseconds:0} ms");
    }

    [Fact]
    public void Rev1_P7_tooltip_blames_the_server_only_when_range_support_was_lost()
    {
        DownloadItem Item(RestartReason reason) => new()
        {
            Id = Guid.NewGuid(), Url = new Uri("https://example.com/f"), TargetFolder = ".", State = DownloadState.Downloading,
            RestartedFromScratch = true, RestartReason = reason, CanResume = true,
        };

        Assert.Equal(
            "Sunucu kaldığı yerden devamı desteklemiyor; baştan indiriliyor.",
            new BoltFetch.Desktop.ViewModels.DownloadItemViewModel(Item(RestartReason.RangeLost)).StatusTooltip);
        Assert.Equal("Baştan indiriliyor.", new BoltFetch.Desktop.ViewModels.DownloadItemViewModel(Item(RestartReason.UserRequested)).StatusTooltip);
    }

    // ---- REVISE 2 ----

    [Fact]
    public async Task Rev2_P1_restart_without_known_final_path_behaves_like_retry_and_deletes_nothing()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size });
        Volatile.Write(ref _port, server.BaseUri.Port);
        _failConnects = true; // ilk probe hiç başarılı olmaz: hedef hiç seçilmez, FinalPath null kalır
        var manager = NewManager(() => _failConnects);
        var id = manager.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");
        Assert.Null(manager.Get(id)!.FinalPath);

        _failConnects = false;
        Assert.True(manager.RestartFromScratch(id));
        Assert.False(manager.Get(id)!.ForceRestart);
        Assert.False(manager.Get(id)!.RestartedFromScratch);
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Completed, "tamamlanma");
        Assert.Equal(Sha256Hex(42, Size), await HashFileAsync(manager.Get(id)!.FinalPath!));
    }

    [Fact]
    public async Task Rev2_P2_change_url_clears_force_restart_and_reason()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        Volatile.Write(ref _port, server.BaseUri.Port);
        var manager = NewManager(() => _failConnects);
        var id = manager.Add(AddReq(server)).Id;
        await PauseWithProgressAsync(manager, id);
        _failConnects = true;
        Assert.True(manager.Resume(id));
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");
        Assert.True(manager.RestartFromScratch(id)); // niyet: baştan
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "ikinci Failed");
        Assert.True(manager.Get(id)!.ForceRestart); // probe hatası niyeti korudu
        Assert.Equal(RestartReason.UserRequested, manager.Get(id)!.RestartReason);

        _failConnects = false;
        var changed = await manager.ChangeUrlAsync(id, new UriBuilder(server.FileUri) { Query = "src=other" }.Uri);

        Assert.True(changed.Status is ChangeUrlStatus.Applied or ChangeUrlStatus.AppliedRestart, changed.Status.ToString());
        Assert.False(manager.Get(id)!.ForceRestart);
        Assert.Equal(RestartReason.None, manager.Get(id)!.RestartReason);
    }

    [Fact]
    public async Task Rev2_P3_corrupt_journal_with_undeletable_meta_leaves_part_untouched()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });
        var manager = NewManager();
        var id = manager.Add(AddReq(server)).Id;
        var paused = await PauseWithProgressAsync(manager, id);
        var part = ResumeJournal.PartPathFor(paused.FinalPath!);
        var meta = ResumeJournal.MetaPathFor(paused.FinalPath!);
        var partBefore = await HashFileAsync(part);
        await File.WriteAllTextAsync(meta, "{ bozuk");

        await using (var holder = new FileStream(meta, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.True(manager.Resume(id));
            await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");
            Assert.Equal(BoltFetchErrorCode.DiskWriteFailed, manager.Get(id)!.ErrorCode);
            Assert.Equal(partBefore, await HashFileAsync(part));
        }
    }

    [Fact]
    public async Task Rev2_P4_persistent_429_with_long_retry_after_does_not_recover_faster_than_retry_after_and_ends_rate_limited()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, TooManyRequestsAfter = 0, RetryAfter = "45",
        });
        var options = new DownloadEngineOptions
        {
            MinSplitBytes = 64 * 1024, ConnectionCostFactor = 0, RetryBaseDelay = TimeSpan.FromMilliseconds(10),
            MaxRetryAfter = TimeSpan.FromMilliseconds(200), RateLimitBaseDelay = TimeSpan.FromMilliseconds(20),
            RateLimitMaxDelay = TimeSpan.FromMilliseconds(100), RateLimitReduceCooldown = TimeSpan.FromMilliseconds(30),
            RateLimitRecoveryInterval = TimeSpan.FromMilliseconds(50), MaxRateLimitRetries = 3,
        };

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(options).DownloadAsync(Req(server, 3)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.RateLimited, ex.Code);
    }

    [Fact]
    public async Task Rev2_P4_recovery_interval_waits_for_retry_after_until_a_body_starts()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var options = new DownloadEngineOptions { TimeProvider = time, MaxRetryAfter = TimeSpan.FromSeconds(60), RateLimitBaseDelay = TimeSpan.FromSeconds(1) };
        var gate = new RequestGate(options);
        await Task.CompletedTask;

        gate.OnRateLimited(TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(45)); // sürekli 429 + Retry-After: 45
        Assert.Equal(TimeSpan.FromSeconds(45), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // max(30, 45)
        gate.NoteStreamStarted();
        Assert.Equal(TimeSpan.FromSeconds(30), gate.RecoveryInterval(TimeSpan.FromSeconds(30))); // min(30, 45): başlık değil gövde başladı
    }
}
