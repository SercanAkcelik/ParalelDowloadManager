using System.Security.Cryptography;
using System.Text.Json;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Tests.TestServer;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Win32.SafeHandles;

namespace BoltFetch.Tests;

/// <summary>REVIEW (faz 5 + 429/UA) revize 1 maddeleri için saf mantık ve dar kanca testleri.</summary>
public sealed class ReviewFixTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public ReviewFixTests() => Directory.CreateDirectory(_dir);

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

    // ---- Madde 3/11: ortak eşzamanlılık sinyali durum makinesi ----

    private static (ConcurrencyController Controller, FakeTimeProvider Time) NewController(int max = 8)
    {
        var time = new FakeTimeProvider();
        time.Advance(TimeSpan.FromSeconds(100));
        var options = new DownloadEngineOptions
        {
            TimeProvider = time,
            RateLimitReduceCooldown = TimeSpan.FromSeconds(1),
            RateLimitRecoveryInterval = TimeSpan.FromSeconds(30),
            MaxRateLimitRetries = 5,
        };
        return (new ConcurrencyController(max, options), time);
    }

    [Fact]
    public void Controller_ReducesToOne_ThenCountsOnlySoloAttemptSignals_AndResetsBackoffOnReduce()
    {
        var (c, time) = NewController();

        var s1 = c.OnSignal(soloAttempt: false);
        Assert.True(s1.Reduced);
        Assert.Equal(4, c.Gate.Limit);
        Assert.Equal(1, s1.BackoffStreak); // düşürme sonrası geri çekilme baştan
        Assert.Equal(0, s1.SoloStreak);

        var burst = c.OnSignal(false); // cooldown içinde: düşürmez, üs artar
        Assert.False(burst.Reduced);
        Assert.Equal(2, burst.BackoffStreak);

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(c.OnSignal(false).Reduced);
        Assert.Equal(2, c.Gate.Limit);
        time.Advance(TimeSpan.FromSeconds(2));
        var toOne = c.OnSignal(false);
        Assert.True(toOne.Reduced);
        Assert.Equal(1, toOne.BackoffStreak);
        Assert.Equal(1, c.Gate.Limit);
        Assert.Equal(3, c.Reductions);

        // Düşürmeden önce uçuşta olan eşzamanlı denemelerin geç 429'ları tek bağlantı denemesi sayılmaz.
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(0, c.OnSignal(soloAttempt: false).SoloStreak);
        }

        // Limit 1'de gerçek tek-bağlantı denemeleri: MaxRateLimitRetries (5) kez tolere edilir, 6.'da vazgeçilir.
        for (var i = 1; i <= 5; i++)
        {
            Assert.Equal(i, c.OnSignal(soloAttempt: true).SoloStreak);
        }

        Assert.Equal(6, c.OnSignal(soloAttempt: true).SoloStreak);

        c.NoteProgress();
        Assert.Equal(1, c.OnSignal(soloAttempt: true).SoloStreak);
    }

    [Fact]
    public void Controller_SoloAttemptSignal_AtLimitAboveOne_IsNotCounted()
    {
        var (c, _) = NewController();

        Assert.Equal(0, c.OnSignal(soloAttempt: true).SoloStreak); // sınır 8: solo işaretli olsa da sayılmaz
    }

    [Fact]
    public void Controller_RecoversOneStepAfterInterval_Only()
    {
        var (c, time) = NewController();
        c.OnSignal(false); // 8 -> 4

        time.Advance(TimeSpan.FromSeconds(10));
        Assert.False(c.TryRecover());
        time.Advance(TimeSpan.FromSeconds(21));
        Assert.True(c.TryRecover());
        Assert.Equal(5, c.Gate.Limit);
        Assert.False(c.TryRecover()); // yeniden beklenir
    }

    // ---- Madde 1: snapshot flush'tan ÖNCE ----

    private sealed class HookSink(Action? onFlush = null, bool failFlush = false) : IRandomAccessSink
    {
        public void SetLength(long length)
        {
        }

        public ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public void Flush()
        {
            onFlush?.Invoke();
            if (failFlush)
            {
                throw new IOException("flush boom");
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class CapturingState : IDownloadStateSink
    {
        public List<(long Persisted, DownloadOutcome Outcome)> Items { get; } = [];

        public ValueTask SnapshotAsync(
            IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken)
        {
            Items.Add((segments.Sum(s => s.PersistedOffset - s.Start), outcome));
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task FlushThenSnapshot_TakesSnapshotBeforeFlush_SoOffsetsPersistedDuringFlushAreNotJournaled()
    {
        var manager = SegmentManager.CreateInitial(4000, 1, 2);
        Assert.True(manager.TryAcquire(out var seg, out _));
        manager.ReportReceived(seg!, 1000);
        manager.ReportPersisted(seg!, 1000);
        var writer = new RandomAccessFileWriter(new HookSink(onFlush: () =>
        {
            manager.ReportReceived(seg!, 2500); // flush sürerken bir worker daha yazdı (fsync edilmemiş)
            manager.ReportPersisted(seg!, 2500);
        }));
        var state = new CapturingState();

        await DownloadEngine.FlushThenSnapshotAsync(manager, writer, state, DownloadOutcome.Periodic, null, CancellationToken.None);

        Assert.Equal(1000, Assert.Single(state.Items).Persisted); // 2500 henüz diske inmediği için görüntüde olmamalı
        await DownloadEngine.FlushThenSnapshotAsync(manager, writer, state, DownloadOutcome.Periodic, null, CancellationToken.None);
        Assert.Equal(2500, state.Items[1].Persisted); // sonraki flush'tan sonra girer
    }

    [Fact]
    public async Task FlushThenSnapshot_FlushFailure_DoesNotReachSink()
    {
        var manager = SegmentManager.CreateInitial(4000, 1, 2);
        var writer = new RandomAccessFileWriter(new HookSink(failFlush: true));
        var state = new CapturingState();

        await Assert.ThrowsAsync<IOException>(() =>
            DownloadEngine.FlushThenSnapshotAsync(manager, writer, state, DownloadOutcome.Periodic, null, CancellationToken.None).AsTask());

        Assert.Empty(state.Items);
    }

    /// <summary>Gerçek dosyayı sarar: flush'ı yavaşlatır, yazılan bayt sayısını tutar, tüm veri yazılınca flush'ı bozar.</summary>
    private sealed class FaultyFlushSink(IRandomAccessSink inner, long total, bool failAtEnd) : IRandomAccessSink
    {
        private long _written;
        private long _writtenAtLastFlushStart;

        public long WrittenAtLastFlushStart => Volatile.Read(ref _writtenAtLastFlushStart);

        public void SetLength(long length) => inner.SetLength(length);

        public async ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            await inner.WriteAsync(fileOffset, data, cancellationToken);
            Interlocked.Add(ref _written, data.Length);
        }

        public void Flush()
        {
            Volatile.Write(ref _writtenAtLastFlushStart, Volatile.Read(ref _written));
            Thread.Sleep(40); // flush sürerken yazmalar sürsün
            if (failAtEnd && Volatile.Read(ref _written) >= total)
            {
                throw new IOException("flush boom");
            }

            inner.Flush();
        }

        public void Dispose() => inner.Dispose();
    }

    private sealed class RecordingState(Func<long> writtenAtLastFlushStart) : IDownloadStateSink
    {
        private readonly Lock _gate = new();
        public List<(DownloadOutcome Outcome, long Persisted, long WrittenAtFlushStart)> Items { get; } = [];

        public ValueTask SnapshotAsync(
            IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                Items.Add((outcome, segments.Sum(s => s.PersistedOffset - s.Start), writtenAtLastFlushStart()));
            }

            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Engine_PeriodicSnapshots_NeverExceedWhatWasWrittenBeforeFlushStarted_AndFinalFlushFailureSkipsFinalSnapshot()
    {
        const long size = 6L * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = size, BytesPerSecond = 1024 * 1024 });
        var outPath = Path.Combine(_dir, "out.bin");
        FaultyFlushSink? faulty = null;
        var state = new RecordingState(() => faulty?.WrittenAtLastFlushStart ?? 0);
        var options = new DownloadEngineOptions
        {
            MinSplitBytes = 64 * 1024,
            ConnectionCostFactor = 0,
            ProgressInterval = TimeSpan.FromMilliseconds(50),
            SnapshotInterval = TimeSpan.FromMilliseconds(100),
            StateSink = state,
            WriterFactory = (path, total, _, _) =>
            {
                var handle = File.OpenHandle(Path.GetFullPath(path), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous);
                RandomAccess.SetLength(handle, total);
                faulty = new FaultyFlushSink(new FileHandleSink(handle), total, failAtEnd: true);
                return new RandomAccessFileWriter(faulty);
            },
        };
        var request = new DownloadRequest
        {
            Uri = server.FileUri,
            Connections = 4,
            OutputPath = outPath,
            HttpVersion = HttpVersionPreference.Http11,
        };

        await Assert.ThrowsAsync<IOException>(() => new DownloadEngine(options).DownloadAsync(request));

        List<(DownloadOutcome Outcome, long Persisted, long WrittenAtFlushStart)> items;
        lock (state.Items)
        {
            items = [.. state.Items];
        }

        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(DownloadOutcome.Periodic, i.Outcome)); // Completed/Failed son görüntüsü yazılmadı (madde 2)
        Assert.All(items, i => Assert.True(i.Persisted <= i.WrittenAtFlushStart, $"journal {i.Persisted} > flush başında yazılan {i.WrittenAtFlushStart}")); // madde 1
        var (status, meta) = ResumeJournal.TryLoad(outPath); // son periyodik meta korundu
        Assert.Equal(JournalLoadStatus.Ok, status);
        Assert.True(meta!.Segments.Sum(s => s.PersistedOffset - s.Start) <= size);
        Assert.True(File.Exists(outPath + ".part"));
        Assert.False(File.Exists(outPath));
    }

    // ---- Madde 4/7: doğrulayıcı sınıflandırma ve journal tutarlılığı ----

    private static ProbeResult Probe(string? etag, bool weak, DateTimeOffset? lastModified, DateTimeOffset? date, long total = 1000) =>
        new(new Uri("http://h/f"), total, true, etag, weak, lastModified, date, "f.bin", null, new Version(1, 1));

    [Fact]
    public void Classify_WithoutDateHeader_LastModifiedIsNotTrusted_WithDateItIs()
    {
        var old = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var time = TimeProvider.System;

        Assert.Equal(ResumeValidatorKind.None, ResumeValidator.Classify(Probe(null, false, old, null), time));
        Assert.Equal(ResumeValidatorKind.LastModified, ResumeValidator.Classify(Probe(null, false, old, old.AddDays(1)), time));
        Assert.Equal(ResumeValidatorKind.None, ResumeValidator.Classify(Probe(null, false, old, old.AddSeconds(10)), time));
    }

    [Fact]
    public void IfRangeValue_NeverReturnsWeakEtag()
    {
        Assert.Null(ResumeValidator.IfRangeValue(ResumeValidatorKind.StrongETag, "W/\"x\"", null));
        Assert.Null(ResumeValidator.IfRangeValue(ResumeValidatorKind.StrongETag, null, null));
        Assert.Equal("\"x\"", ResumeValidator.IfRangeValue(ResumeValidatorKind.StrongETag, "\"x\"", null));
    }

    [Theory]
    [InlineData(ResumeValidatorKind.StrongETag, "\"e\"", false, JournalLoadStatus.Ok)]
    [InlineData(ResumeValidatorKind.StrongETag, null, false, JournalLoadStatus.Corrupt)]
    [InlineData(ResumeValidatorKind.StrongETag, "W/\"e\"", false, JournalLoadStatus.Corrupt)]
    [InlineData(ResumeValidatorKind.LastModified, null, true, JournalLoadStatus.Ok)]
    [InlineData(ResumeValidatorKind.LastModified, null, false, JournalLoadStatus.Corrupt)]
    [InlineData(ResumeValidatorKind.None, null, false, JournalLoadStatus.Ok)]
    public void Journal_ValidatorKind_MustMatchStoredValues(ResumeValidatorKind kind, string? etag, bool hasLastModified, JournalLoadStatus expected)
    {
        var target = Path.Combine(_dir, "v.bin");
        var meta = new DownloadMetadata
        {
            Url = "http://h/f",
            TotalBytes = 100,
            ValidatorKind = kind,
            ETag = etag,
            LastModified = hasLastModified ? new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero) : null,
            FileName = "v.bin",
            Segments = [new SegmentRecord { Start = 0, End = 100, PersistedOffset = 10 }],
        };
        File.WriteAllBytes(ResumeJournal.MetaPathFor(target), JsonSerializer.SerializeToUtf8Bytes(meta, BoltFetchJsonContext.Default.DownloadMetadata));

        Assert.Equal(expected, ResumeJournal.TryLoad(target).Status);
    }

    // ---- Madde 8: re-probe'ta ETag kaybı ----

    [Fact]
    public async Task UrlRefresher_StrongEtagBaseline_ReprobeWithoutOrWithWeakEtag_IsRemoteFileChanged()
    {
        var baseline = Probe("\"e\"", false, null, null);

        foreach (var reprobe in new[] { Probe(null, false, null, null), Probe(null, true, null, null) })
        {
            var refresher = new UrlRefresher(baseline, _ => Task.FromResult(reprobe));
            var ex = await Assert.ThrowsAsync<BoltFetchException>(() => refresher.RefreshAsync(0, CancellationToken.None));
            Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, ex.Code);
        }

        // Baseline'da ETag yoksa ETag'siz re-probe değişiklik değildir.
        var plain = new UrlRefresher(Probe(null, false, null, null), _ => Task.FromResult(Probe(null, false, null, null)));
        await plain.RefreshAsync(0, CancellationToken.None);
        Assert.Equal(1, plain.Current.Generation);
    }
}
