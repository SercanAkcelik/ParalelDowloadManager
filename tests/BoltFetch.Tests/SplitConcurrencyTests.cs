using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;
using Microsoft.Extensions.Time.Testing;

namespace BoltFetch.Tests;

/// <summary>
/// Faz 15b adım 1-2: eşzamanlı bölme + ilerleme değişmezleri, journal gidiş-dönüşü, öldür-devam et bütünlüğü
/// ve dinamik bölmede kuyruk eşiği (yavaş bağlantı kuyruğu).
/// </summary>
public sealed class SplitConcurrencyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public SplitConcurrencyTests() => Directory.CreateDirectory(_dir);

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

    private static void AssertInvariants(IReadOnlyList<SegmentInfo> segs, long total)
    {
        long expected = 0;
        foreach (var s in segs)
        {
            Assert.Equal(expected, s.Start); // sıralı, çakışmasız, boşluksuz
            Assert.True(s.End > s.Start, $"boş segment {s}");
            Assert.True(s.Start <= s.PersistedOffset && s.PersistedOffset <= s.ReceivedOffset && s.ReceivedOffset <= s.End, $"ofset sırası bozuk: {s}");
            if (s.State == SegmentState.Completed)
            {
                Assert.Equal(s.End, s.PersistedOffset);
            }

            expected = s.End;
        }

        Assert.Equal(total, expected);
    }

    // ---- Adım 1: eşzamanlı bölme + ilerleme ----

    [Fact]
    public async Task ConcurrentSplitProgressAndComplete_KeepInvariants()
    {
        long steals = 0;
        for (var round = 0; round < 100; round++)
        {
            steals += await RunConcurrentRoundAsync(round);
        }

        Assert.True(steals > 1_000, $"beklenenden az bölme: {steals}");
    }

    private static async Task<long> RunConcurrentRoundAsync(int round)
    {
        const long total = 100_000;
        var m = SegmentManager.CreateInitial(total, 4, minSplitBytes: 16);
        var done = false;
        using var start = new Barrier(9); // 8 worker + örnekleyici aynı anda başlar

        void Worker(int seed)
        {
            start.SignalAndWait();
            var rnd = new Random(seed);
            while (true)
            {
                if (!m.TryAcquire(out var seg, out _))
                {
                    if (!m.HasOutstandingWork)
                    {
                        return;
                    }

                    Thread.Yield();
                    continue;
                }

                long persisted = m.GetRemaining(seg!).Received;
                while (true)
                {
                    var (received, end) = m.GetRemaining(seg!);
                    if (received >= end)
                    {
                        break;
                    }

                    Thread.Yield(); // bölmelerle iç içe geçmeyi artır
                    var accepted = m.ReportReceived(seg!, received + Math.Min(rnd.Next(1, 8), end - received));
                    if (rnd.Next(2) == 0)
                    {
                        persisted = persisted + rnd.NextInt64(0, accepted - persisted + 1);
                        m.ReportPersisted(seg!, persisted);
                    }
                }

                m.ReportPersisted(seg!, m.GetRemaining(seg!).Received);
                m.Complete(seg!);
            }
        }

        var checker = Task.Run(() =>
        {
            start.SignalAndWait();
            var last = new Dictionary<int, long>();
            while (!Volatile.Read(ref done))
            {
                var segs = m.GetSegments();
                AssertInvariants(segs, total);
                foreach (var s in segs)
                {
                    if (last.TryGetValue(s.Id, out var prev))
                    {
                        Assert.True(s.ReceivedOffset >= prev, $"ReceivedOffset geri gitti: segment {s.Id} {prev} -> {s.ReceivedOffset}");
                    }

                    last[s.Id] = s.ReceivedOffset;
                }
            }
        });

        var workers = Enumerable.Range(0, 8).Select(i => Task.Run(() => Worker((round * 100) + i))).ToArray();
        try
        {
            await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(60));
        }
        finally
        {
            Volatile.Write(ref done, true);
        }

        await checker;
        Assert.True(m.AllCompleted);
        var final = m.GetSegments();
        AssertInvariants(final, total);
        Assert.All(final, s => Assert.Equal(SegmentState.Completed, s.State));
        Assert.Equal(total, m.GetProgress().Persisted);
        return m.StealCount;
    }

    // ---- Adım 1: snapshot gidiş-dönüş ----

    [Fact]
    public void Snapshot_AfterManySplits_RoundTripsThroughFromSnapshot()
    {
        const long total = 2L * 1024 * 1024;
        var m = SegmentManager.CreateInitial(total, 4, minSplitBytes: 1_000);
        var rnd = new Random(7);
        var held = new List<Segment>();
        for (var i = 0; i < 400 && m.TryAcquire(out var seg, out _); i++)
        {
            held.Add(seg!);
            var s = held[rnd.Next(held.Count)];
            var (received, end) = m.GetRemaining(s);
            if (received < end)
            {
                var accepted = m.ReportReceived(s, received + rnd.NextInt64(0, (end - received) / 3 + 1));
                m.ReportPersisted(s, s.PersistedOffset + rnd.NextInt64(0, accepted - s.PersistedOffset + 1));
            }

            if (rnd.Next(5) == 0)
            {
                var c = held[rnd.Next(held.Count)];
                var (r2, e2) = m.GetRemaining(c);
                if (c.State == SegmentState.Active && r2 < e2)
                {
                    m.ReportReceived(c, e2);
                    m.ReportPersisted(c, e2);
                    m.Complete(c);
                }
            }
        }

        Assert.True(m.StealCount > 50);
        Assert.Contains(m.GetSegments(), s => s.End - s.Start < 1024 * 1024); // 1 MiB altına inildi
        var records = m.Snapshot();
        var loaded = SegmentManager.FromSnapshot(records, minSplitBytes: 1_000);
        var segs = loaded.GetSegments();
        Assert.Equal(records.Count, segs.Count);
        AssertInvariants(segs, total);
        for (var i = 0; i < records.Count; i++)
        {
            Assert.Equal(records[i].Start, segs[i].Start);
            Assert.Equal(records[i].End, segs[i].End);
            Assert.Equal(records[i].PersistedOffset, segs[i].PersistedOffset);
            Assert.Equal(records[i].PersistedOffset, segs[i].ReceivedOffset);
            Assert.Equal(records[i].PersistedOffset == records[i].End ? SegmentState.Completed : SegmentState.Pending, segs[i].State);
        }

        // Yüklenen yönetici kaldığı yerden bitirilebilir.
        while (loaded.TryAcquire(out var seg, out _))
        {
            var (received, end) = loaded.GetRemaining(seg!);
            loaded.ReportReceived(seg!, end);
            loaded.ReportPersisted(seg!, end);
            loaded.Complete(seg!);
        }

        Assert.True(loaded.AllCompleted);
        Assert.Equal(total, loaded.GetProgress().Persisted);
    }

    // ---- Adım 1: öldür-devam et bütünlüğü ----

    /// <summary>Yalnız <c>split</c> olaylarını sayan trace (kararın sonucu ve nedeni).</summary>
    private sealed class SplitSpy : IDownloadTrace
    {
        private int _splits;
        private int _tailSplits;

        public int Splits => Volatile.Read(ref _splits);

        public int TailSplits => Volatile.Read(ref _tailSplits);

        public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
        {
            if (ev != "split")
            {
                return;
            }

            string? result = null, reason = null;
            foreach (var f in fields)
            {
                if (f.Name == "result")
                {
                    result = f.Value as string;
                }
                else if (f.Name == "reason")
                {
                    reason = f.Value as string;
                }
            }

            if (result == "split")
            {
                Interlocked.Increment(ref _splits);
                if (reason == "tail")
                {
                    Interlocked.Increment(ref _tailSplits);
                }
            }
        }
    }

    private static DownloadEngineOptions Opts(long minSplit = 64 * 1024, IDownloadTrace? trace = null) => new()
    {
        Trace = trace,
        MinSplitBytes = minSplit,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(50),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
    };

    private DownloadRequest Req(MockDownloadServer server, int connections = 4) => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        OutputPath = Out(),
        HttpVersion = HttpVersionPreference.Http11,
        ResumeMode = ResumeMode.Auto,
    };

    private sealed class CancelAtProgress(CancellationTokenSource cts, long threshold, SplitSpy spy, bool requireSplit) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            // İptal, en az bir bölme gerçekleşmeden tetiklenmez.
            if (value.PersistedBytes >= threshold && (!requireSplit || spy.Splits > 0) && !cts.IsCancellationRequested)
            {
                ThreadPool.QueueUserWorkItem(_ => cts.Cancel());
            }
        }
    }

    private async Task KillAsync(MockDownloadServer server, long threshold, bool requireSplit)
    {
        using var cts = new CancellationTokenSource();
        var spy = new SplitSpy();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DownloadEngine(Opts(trace: spy)).DownloadAsync(Req(server), new CancelAtProgress(cts, threshold, spy, requireSplit), cts.Token));
        if (requireSplit)
        {
            Assert.True(spy.Splits > 0, "iptalden önce bölme gerçekleşmedi");
        }
    }

    /// <summary>Journal tutarlı: segmentler [0, Total)'ı boşluksuz kaplar, ofsetler sınır içinde ve diskteki baytlar beklenen içerikle birebir aynı.</summary>
    private void AssertJournalConsistent(int seed, long size)
    {
        var (status, meta) = ResumeJournal.TryLoad(Out());
        Assert.Equal(JournalLoadStatus.Ok, status);
        Assert.Equal(size, meta!.TotalBytes);
        long expected = 0;
        foreach (var s in meta.Segments)
        {
            Assert.Equal(expected, s.Start);
            Assert.True(s.End > s.Start && s.Start <= s.PersistedOffset && s.PersistedOffset <= s.End);
            expected = s.End;
        }

        Assert.Equal(size, expected);

        using var fs = new FileStream(ResumeJournal.PartPathFor(Out()), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[64 * 1024];
        var want = new byte[64 * 1024];
        foreach (var s in meta.Segments)
        {
            for (var pos = s.Start; pos < s.PersistedOffset; pos += buffer.Length)
            {
                var count = (int)Math.Min(buffer.Length, s.PersistedOffset - pos);
                fs.Position = pos;
                fs.ReadExactly(buffer, 0, count);
                DeterministicContent.Fill(seed, pos, want.AsSpan(0, count));
                Assert.True(buffer.AsSpan(0, count).SequenceEqual(want.AsSpan(0, count)), $"[{pos}, {pos + count}) beklenen içerikle uyuşmuyor");
            }
        }
    }

    [Fact]
    public async Task KillWhileSplitting_ThenResumeTwice_FinalFileIsCorrect()
    {
        const long size = 6L * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            BytesPerSecond = 1024 * 1024,
            SlowRangeStarts = new HashSet<long> { 3L * 1024 * 1024 },
            SlowBytesPerSecond = 100 * 1024,
        });
        var seed = server.Options.Seed;

        await KillAsync(server, 2L * 1024 * 1024, requireSplit: true);
        AssertJournalConsistent(seed, size);
        Assert.False(File.Exists(Out()));

        await KillAsync(server, 3L * 1024 * 1024, requireSplit: false);
        AssertJournalConsistent(seed, size);
        Assert.False(File.Exists(Out()));

        server.Options.BytesPerSecond = null;
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));
        Assert.True(result.Resumed);
        await using var fs = File.OpenRead(Out());
        Assert.Equal(server.ExpectedSha256Hex, Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant());
        Assert.False(File.Exists(ResumeJournal.MetaPathFor(Out())));
        Assert.False(File.Exists(ResumeJournal.PartPathFor(Out())));
        Assert.False(File.Exists(ResumeJournal.LockPathFor(Out())));
    }

    // ---- Adım 2: dinamik bölmede kuyruk eşiği ----

    private const long SegLen = 1_000_000; // iki segment; MinSplit 1_000_000 => 1 MiB geçişi kalan < 1_000_000 iken kurban bulamaz
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>
    /// İki aktif segment: [0] kurban adayı, [1] hızlı. Her ikisinde ilk bayt t0'da (taban), ölçüm <paramref name="elapsed"/> sonra.
    /// Kurban: taban ofset <paramref name="victimBase"/> -> <paramref name="victimFinal"/>; hızlı: 10_000 -> 910_000.
    /// </summary>
    private static (SegmentManager M, Segment Victim) Scenario(
        long victimBase, long victimFinal, TimeSpan? elapsed = null, bool configureTail = true)
    {
        var time = new FakeTimeProvider();
        var m = SegmentManager.CreateInitial(2 * SegLen, 2, minSplitBytes: SegLen, time);
        if (configureTail)
        {
            m.ConfigureTail(64 * 1024, 0.5);
        }

        Assert.True(m.TryAcquire(out var victim, out _));
        Assert.True(m.TryAcquire(out var fast, out _));
        m.ReportReceived(victim!, victimBase);
        m.ReportReceived(fast!, 10_000 + SegLen);
        time.Advance(elapsed ?? Tick);
        m.ReportReceived(victim!, victimFinal);
        m.ReportReceived(fast!, 910_000 + SegLen);
        return (m, victim!);
    }

    private static bool TryTail(SegmentManager m, double reference, bool enabled, out Segment? seg, out SplitTraceInfo? info) =>
        m.TryAcquire(out seg, out _, out info, wantInfo: true, new TailSplitContext(reference, enabled));

    [Fact]
    public void Tail_SlowVictim_SplitsBelowOneMiB()
    {
        var (m, _) = Scenario(victimBase: 10_000, victimFinal: 60_000); // v = 50 KB/s, kalan 940_000 (< 1_000_000)
        Assert.True(TryTail(m, 1_000_000, true, out var seg, out var info));
        Assert.Equal("split", info!.Value.Outcome);
        Assert.Equal("tail", info.Value.Reason);
        Assert.Equal(0, info.Value.VictimId);
        Assert.InRange(info.Value.VictimBps, 49_000, 51_000);
        Assert.Equal(1_000_000, info.Value.RefBps);
        Assert.True(info.Value.EtaMs > 10_000);
        Assert.Equal(60_000 + 940_000 / 2, seg!.Start); // simetrik yarı
        Assert.True(seg.End - seg.Start >= 64 * 1024);
        AssertInvariants(m.GetSegments(), 2 * SegLen);
        Assert.Equal(1, m.StealCount);
    }

    [Fact]
    public void Tail_ReferenceFromFastActiveSegment_WithoutWorkerReference_Splits()
    {
        var (m, _) = Scenario(10_000, 60_000);
        Assert.True(TryTail(m, 0, true, out var seg, out var info)); // F = hızlı segmentin ölçülen v'si (~900 KB/s)
        Assert.Equal("tail", info!.Value.Reason);
        Assert.InRange(info.Value.RefBps, 890_000, 910_000);
        Assert.NotNull(seg);
    }

    [Fact]
    public void Tail_EqualSpeeds_DoesNotSplit()
    {
        var (m, _) = Scenario(10_000, 910_000); // kurban da ~900 KB/s
        Assert.False(TryTail(m, 900_000, true, out var seg, out var info));
        Assert.Null(seg);
        Assert.Equal("none", info!.Value.Outcome);
        Assert.Equal(2, m.GetSegments().Count);
    }

    [Fact]
    public void Tail_SpeedUnknown_ShortMeasurement_DoesNotSplit()
    {
        var (m, _) = Scenario(10_000, 60_000, elapsed: TimeSpan.FromMilliseconds(100));
        Assert.False(TryTail(m, 1_000_000, true, out _, out _));
    }

    [Fact]
    public void Tail_NoReference_DoesNotSplit()
    {
        var time = new FakeTimeProvider();
        var m = SegmentManager.CreateInitial(SegLen, 1, minSplitBytes: SegLen, time);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.True(m.TryAcquire(out var seg, out _));
        m.ReportReceived(seg!, 10_000);
        time.Advance(Tick);
        m.ReportReceived(seg!, 60_000); // yavaş görünür ama kıyaslanacak hızlı hız yok: F = kendi hızı
        Assert.False(TryTail(m, 0, true, out _, out _));
        Assert.False(m.TryAcquire(out _, out _)); // genel imza: referans yok => kural çalışmaz
    }

    [Fact]
    public void Tail_Disabled_WhenThrottledOrNotConfigured_DoesNotSplit()
    {
        var (m, _) = Scenario(10_000, 60_000);
        Assert.False(TryTail(m, 1_000_000, enabled: false, out _, out _)); // hız sınırı etkin
        var (off, _) = Scenario(10_000, 60_000, configureTail: false);
        Assert.False(TryTail(off, 1_000_000, true, out _, out _)); // yapılandırılmadı (TailMinSplitBytes = 0 ile aynı)
        var (zero, _) = Scenario(10_000, 60_000, configureTail: false);
        zero.ConfigureTail(0, 0.5);
        Assert.False(TryTail(zero, 1_000_000, true, out _, out _));
        Assert.True(TryTail(m, 1_000_000, enabled: true, out _, out _)); // kontrol: aynı yönetici açıkken bölünür
    }

    [Fact]
    public void Tail_EtaBelowFloor_DoesNotSplit_ButJustAboveDoes()
    {
        // v = 300 KB/s, kalan 70_000 -> ETA 233 ms < 250 ms: bölünmez.
        var (tooSoon, _) = Scenario(victimBase: 630_000, victimFinal: 930_000);
        Assert.False(TryTail(tooSoon, 1_000_000, true, out _, out _));

        // v = 270 KB/s, kalan 100_000 -> ETA 370 ms: bölünür.
        var (ok, _) = Scenario(victimBase: 630_000, victimFinal: 900_000);
        Assert.True(TryTail(ok, 1_000_000, true, out var seg, out var info));
        Assert.Equal("tail", info!.Value.Reason);
        Assert.Equal(900_000 + 100_000 / 2, seg!.Start);
    }

    [Fact]
    public void Tail_RemainingBelowTailMin_DoesNotSplit()
    {
        // Yavaş (40 KB/s), ETA uzun, F çok yüksek; tek engel: kalan 60_000 < 64 KiB (65_536).
        var (below, _) = SingleSlow(baseOffset: 900_000, finalOffset: 940_000);
        Assert.False(TryTail(below, 10_000_000, true, out _, out _));

        // Kontrol: kalan 70_000 >= 64 KiB ise aynı koşulda bölünür.
        var (above, _) = SingleSlow(baseOffset: 890_000, finalOffset: 930_000);
        Assert.True(TryTail(above, 10_000_000, true, out _, out _));
    }

    private static (SegmentManager M, Segment Seg) SingleSlow(long baseOffset, long finalOffset)
    {
        var time = new FakeTimeProvider();
        var m = SegmentManager.CreateInitial(SegLen, 1, minSplitBytes: SegLen, time);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.True(m.TryAcquire(out var seg, out _));
        m.ReportReceived(seg!, baseOffset);
        time.Advance(Tick);
        m.ReportReceived(seg!, finalOffset);
        return (m, seg!);
    }

    /// <summary>
    /// F hazır verilmez: motorun F için kullandığı ölçüm (<c>MeasureSegmentSpeed</c>). İki segment aynı hızla (1 MB/s) akar; birinin ilk okuması büyük patlama.
    /// A biter, worker hızı F = tracker ölçümü; B'nin v'si ilk bayttan ölçülür. Eşit hızlarda kuyruk bölmesi olmamalı.
    /// </summary>
    [Theory]
    [InlineData(100_000, 100_000)] // patlamasız
    [InlineData(400_000, 400_000)] // ilk okumada büyük blok (her iki tarafta)
    [InlineData(400_000, 100_000)] // yalnız biten worker'da patlama
    [InlineData(100_000, 400_000)] // yalnız kurbanda patlama
    [InlineData(400_000, 100_000, 4)] // kısa ömürlü worker (400 ms; F için >= 256 KiB bayt gerekir) + patlama: F şişmesi
    [InlineData(400_000, 400_000, 4)]
    public void Tail_EqualSpeeds_RealMeasuredReference_DoesNotSplit(long burstA, long burstB, int steps = 12)
    {
        var time = new FakeTimeProvider();
        const long len = 2_000_000;
        var m = SegmentManager.CreateInitial(2 * len, 2, minSplitBytes: len, time);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.True(m.TryAcquire(out var a, out _));
        Assert.True(m.TryAcquire(out var b, out _));

        long ra = 0, rb = 0;
        void Feed(Segment seg, ref long received, long bytes)
        {
            received += bytes;
            m.ReportReceived(seg, seg.Start + received);
        }

        // t0: ilk okumalar (patlama), sonra her 100 ms'de 100 KB (1 MB/s) — A biter, B sürer.
        Feed(a!, ref ra, burstA);
        Feed(b!, ref rb, burstB);
        for (var i = 0; i < steps; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            Feed(a!, ref ra, 100_000);
            Feed(b!, ref rb, 100_000);
        }

        var f = m.MeasureSegmentSpeed(a!); // worker'ın bitirdiği segmentte ölçülen hız (motorun F için kullandığı yol)
        Assert.True(f > 0);
        Assert.False(
            TryTail(m, f, true, out _, out var info),
            $"eşit hızda kuyruk bölmesi oldu: F={f:0}, v={info?.VictimBps:0}, ref={info?.RefBps:0}");
    }

    /// <summary>
    /// Regresyon (slow1of3): hızlı segment ~100 ms'de biter (150 ms'den kısa); F yine de ölçülmeli ve yavaş kurban 1 MiB altında bölünmeli.
    /// </summary>
    [Fact]
    public void Tail_FastSegmentFinishesIn100ms_ReferenceKnown_SlowVictimSplits()
    {
        var time = new FakeTimeProvider();
        var m = SegmentManager.CreateInitial(2 * SegLen, 2, minSplitBytes: SegLen, time);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.True(m.TryAcquire(out var fast, out _));
        Assert.True(m.TryAcquire(out var slow, out _));

        // t0: ilk okumalar. Hızlı: 4 MB/s ile 100 ms'de biter; yavaş: 128 KB/s, 1 sn sonra kalan < 1 MiB.
        m.ReportReceived(fast!, 100_000);
        m.ReportReceived(slow!, SegLen + 10_000);
        time.Advance(TimeSpan.FromMilliseconds(100));
        m.ReportReceived(fast!, SegLen); // 900 KB / 100 ms = 9 MB/s
        m.ReportPersisted(fast!, SegLen);
        m.Complete(fast!);
        var f = m.MeasureSegmentSpeed(fast!);
        Assert.InRange(f, 8_000_000, 10_000_000); // 150 ms'den kısa olsa da bilinir

        time.Advance(TimeSpan.FromMilliseconds(900));
        m.ReportReceived(slow!, SegLen + 10_000 + 128_000);
        Assert.True(TryTail(m, f, true, out var seg, out var info));
        Assert.Equal("tail", info!.Value.Reason);
        Assert.Equal(slow!.Id, info.Value.VictimId);
        Assert.NotNull(seg);
    }

    /// <summary>Regresyon (loopback): hızlı segment ilk bayttan ~10 ms'de biter (4 MiB); F bilinmeli, yavaş kurban tail ile bölünmeli.</summary>
    [Fact]
    public void Tail_FastSegmentFinishesIn10ms_ReferenceKnown_SlowVictimSplits()
    {
        var time = new FakeTimeProvider();
        const long len = 4L * 1024 * 1024;
        var m = SegmentManager.CreateInitial(2 * len, 2, minSplitBytes: len, time);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.True(m.TryAcquire(out var fast, out _));
        Assert.True(m.TryAcquire(out var slow, out _));
        m.ReportReceived(fast!, 64 * 1024);
        m.ReportReceived(slow!, len + 16 * 1024);
        time.Advance(TimeSpan.FromMilliseconds(10));
        m.ReportReceived(fast!, len);
        m.ReportPersisted(fast!, len);
        m.Complete(fast!);
        var f = m.MeasureSegmentSpeed(fast!);
        Assert.True(f > 100_000_000, $"F bilinmiyor/düşük: {f}");

        time.Advance(TimeSpan.FromMilliseconds(990));
        m.ReportReceived(slow!, len + 16 * 1024 + 128_000);
        Assert.True(TryTail(m, f, true, out _, out var info));
        Assert.Equal("tail", info!.Value.Reason);
        Assert.Equal(slow!.Id, info.Value.VictimId);

        // none kararında da referans raporlanır (teşhis).
        var (slowOnly, _) = SingleSlow(baseOffset: 900_000, finalOffset: 940_000);
        Assert.False(TryTail(slowOnly, 10_000_000, true, out _, out var none));
        Assert.Equal(10_000_000, none!.Value.RefBps);
    }

    /// <summary>
    /// Codex 2: iki EŞİT hızlı segment ortak bir başlangıç patlaması yaşar (iki okumaya yayılır). Kısa segment gerçekten tamamlanır,
    /// worker referansı <c>MeasureSegmentSpeed</c>'den gelir; uzun segmentte kuyruk bölmesi OLMAZ.
    /// </summary>
    [Fact]
    public void Tail_EqualSpeeds_SharedBurstAcrossTwoReads_CompletedShortSegment_DoesNotSplit()
    {
        var time = new FakeTimeProvider();
        var m = SegmentManager.FromSnapshot(
            [
                new SegmentRecord { Start = 0, End = 500_000, PersistedOffset = 0 },
                new SegmentRecord { Start = 500_000, End = 1_400_000, PersistedOffset = 500_000 },
            ],
            minSplitBytes: 1_000_000,
            time);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.True(m.TryAcquire(out var shortSeg, out _));
        Assert.True(m.TryAcquire(out var longSeg, out _));

        void Feed(long bytes)
        {
            m.ReportReceived(shortSeg!, Math.Min(shortSeg!.ReceivedOffset + bytes, 500_000));
            m.ReportReceived(longSeg!, longSeg!.ReceivedOffset + bytes);
        }

        Feed(100_000); // ilk okuma (taban)
        time.Advance(TimeSpan.FromMilliseconds(2));
        Feed(200_000); // patlamanın ikinci okuması
        for (var i = 0; i < 2; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            Feed(100_000); // eşit hız: 1 MB/s
        }

        Assert.Equal(500_000, shortSeg!.ReceivedOffset);
        m.ReportPersisted(shortSeg, 500_000);
        m.Complete(shortSeg);
        var f = m.MeasureSegmentSpeed(shortSeg);
        Assert.True(f > 0, "F bilinmiyor");
        Assert.False(
            TryTail(m, f, true, out _, out var info),
            $"eşit hızda kuyruk bölmesi oldu: F={f:0}, v={info?.VictimBps:0}");
    }

    /// <summary>Regresyon (slow1of3 ~2,35 sn): küçük parça bitiren worker'ın bilinmeyen (0) ölçümü önceki geçerli F'yi ezmemeli.</summary>
    [Fact]
    public void FinishedSegmentSpeed_UnknownMeasurementKeepsPreviousReference_AndTailKeepsSplitting()
    {
        var time = new FakeTimeProvider();
        var activity = new WorkerActivity(0);
        var maxAge = TimeSpan.FromSeconds(5);

        // Önce büyük hızlı segment: geçerli F.
        activity.NoteFinishedSegmentSpeed(50_000_000, time.GetTimestamp());
        time.Advance(TimeSpan.FromSeconds(1));
        // Sonra 256 KiB altı küçük parça: ölçüm bilinmiyor (0).
        activity.NoteFinishedSegmentSpeed(0, time.GetTimestamp());
        Assert.Equal(50_000_000, activity.FinishedSegmentSpeed(time, maxAge));

        // Tazelik yine ilk geçerli ölçümden sayılır.
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(0, activity.FinishedSegmentSpeed(time, maxAge));

        // Korunan referansla yavaş kurban tail ile bölünür.
        activity.NoteFinishedSegmentSpeed(50_000_000, time.GetTimestamp());
        activity.NoteFinishedSegmentSpeed(0, time.GetTimestamp());
        var (m, _) = Scenario(10_000, 60_000);
        Assert.True(TryTail(m, activity.FinishedSegmentSpeed(time, maxAge), true, out _, out var info));
        Assert.Equal("tail", info!.Value.Reason);
    }

    [Fact]
    public void Tail_RewindResetsMeasurement()
    {
        var (m, victim) = Scenario(10_000, 60_000);
        // Yeni deneme (bağlantı) başında ölçüm sıfırlanır: ilk bayt gelene dek kurbanın hızı bilinmez.
        m.ReportPersisted(victim, 60_000);
        m.RewindToPersisted(victim);
        Assert.False(TryTail(m, 1_000_000, true, out _, out _));
    }

    [Fact]
    public void CreateInitialAndFromSnapshot_Unchanged_ByTailSettings()
    {
        var m = SegmentManager.CreateInitial(100L * 1024 * 1024, 8);
        m.ConfigureTail(64 * 1024, 0.5);
        Assert.Equal(8, m.GetSegments().Count);
        Assert.Single(SegmentManager.CreateInitial(1_500_000, 8).GetSegments());
        Assert.Single(SegmentManager.CreateInitial(1024L * 1024, 8).GetSegments());

        var snap = SegmentManager.FromSnapshot(
        [
            new SegmentRecord { Start = 0, End = 500_000, PersistedOffset = 500_000 },
            new SegmentRecord { Start = 500_000, End = 900_000, PersistedOffset = 600_000 },
            new SegmentRecord { Start = 900_000, End = 1_200_000, PersistedOffset = 900_000 },
        ]);
        var segs = snap.GetSegments();
        Assert.Equal(3, segs.Count); // ön bölme yok
        Assert.Equal(
            [SegmentState.Completed, SegmentState.Pending, SegmentState.Pending],
            segs.Select(s => s.State));
        Assert.Equal(1024 * 1024, snap.SplitThreshold);
        Assert.Equal(1024 * 1024, m.SplitThreshold);
    }

    // ---- Adım 2: uçtan uca ----

    [Fact]
    public async Task EndToEnd_OneSlowConnection_TailSplitFinishesMuchSooner_AndHashIsCorrect()
    {
        const long size = 4L * 1024 * 1024; // 4 x 1 MiB ilk parça (MinSplit 1 MiB): 1 MiB geçişi hiç bölemez
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            // Her 4. yanıt yavaş (64 KiB/s); aksi halde tek başına 1 MiB ~16 sn sürerdi.
            BytesPerSecondPattern = [1024 * 1024, 1024 * 1024, 1024 * 1024, 64 * 1024],
        });
        var spy = new SplitSpy();
        var options = new DownloadEngineOptions
        {
            ProgressInterval = TimeSpan.FromMilliseconds(100),
            SnapshotInterval = TimeSpan.FromMilliseconds(200),
            RetryBaseDelay = TimeSpan.FromMilliseconds(10),
            Trace = spy,
        };

        var sw = Stopwatch.StartNew();
        var result = await new DownloadEngine(options).DownloadAsync(Req(server)).WaitAsync(TimeSpan.FromSeconds(60));
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(9), $"kuyruk bölmesi çalışmadı: {sw.Elapsed}");
        Assert.True(result.StealCount > 0);
        Assert.True(spy.TailSplits > 0, "hiç reason=tail bölmesi yok");
        await using var fs = File.OpenRead(Out());
        Assert.Equal(server.ExpectedSha256Hex, Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant());
    }
}
