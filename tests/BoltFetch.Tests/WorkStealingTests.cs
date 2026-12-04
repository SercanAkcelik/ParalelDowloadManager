using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Throttling;
using Microsoft.Extensions.Time.Testing;

namespace BoltFetch.Tests;

public sealed class WorkStealingTests
{
    private static void AssertInvariants(SegmentManager manager, long total)
    {
        var segs = manager.GetSegments();
        long expected = 0;
        foreach (var s in segs)
        {
            Assert.Equal(expected, s.Start); // çakışma yok, boşluk yok, sıralı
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

    [Fact]
    public void CreateInitial_SplitsEvenly_AndCoversTotal()
    {
        var m = SegmentManager.CreateInitial(10_000_003, 8, minSplitBytes: 1024);
        var segs = m.GetSegments();
        Assert.Equal(8, segs.Count);
        AssertInvariants(m, 10_000_003);
        Assert.True(segs.Max(s => s.End - s.Start) - segs.Min(s => s.End - s.Start) <= 1);
    }

    [Theory]
    [InlineData(1L, 1)]
    [InlineData(1024L * 1024 - 1, 1)]
    [InlineData(1024L * 1024, 1)]
    [InlineData(3L * 1024 * 1024, 3)]
    [InlineData(100L * 1024 * 1024, 8)]
    public void CreateInitial_SmallFilesGetFewerSegments(long total, int expectedCount)
    {
        var m = SegmentManager.CreateInitial(total, 8);
        Assert.Equal(expectedCount, m.GetSegments().Count);
        AssertInvariants(m, total);
    }

    [Fact]
    public void CreateInitial_ZeroBytes_NoSegments()
    {
        var m = SegmentManager.CreateInitial(0, 8);
        Assert.Empty(m.GetSegments());
        Assert.True(m.AllCompleted);
        Assert.False(m.TryAcquire(out _, out _));
    }

    [Fact]
    public void NoSplit_WhenRemainingBelowThreshold()
    {
        var m = SegmentManager.CreateInitial(1_500_000, 1); // minSplit 1 MiB
        Assert.True(m.TryAcquire(out var seg, out var stolen));
        Assert.False(stolen);
        m.ReportReceived(seg!, 600_000); // kalan 900_000 < 1 MiB
        Assert.False(m.TrySteal(out _));
        Assert.Single(m.GetSegments());
    }

    [Fact]
    public void Split_UsesReceivedOffset_AndHalvesRemaining()
    {
        var m = SegmentManager.CreateInitial(4_000_000, 1);
        m.TryAcquire(out var seg, out _);
        m.ReportReceived(seg!, 1_000_000);
        m.ReportPersisted(seg!, 600_000);

        Assert.True(m.TryAcquire(out var thief, out var stolen));
        Assert.True(stolen);
        Assert.Equal(2_500_000, thief!.Start); // 1_000_000 + 3_000_000/2
        Assert.Equal(2_500_000, m.GetEnd(seg!));
        Assert.Equal(4_000_000, m.GetEnd(thief));
        AssertInvariants(m, 4_000_000);
        Assert.Equal(1, m.StealCount);
    }

    [Fact]
    public void PendingSegments_AreGivenBeforeStealing()
    {
        var m = SegmentManager.CreateInitial(8_000_000, 2);
        m.TryAcquire(out var a, out var stolenA);
        Assert.False(stolenA);
        m.TryAcquire(out var b, out var stolenB);
        Assert.False(stolenB); // ikinci Pending, çalma değil
        Assert.NotSame(a, b);
        m.TryAcquire(out _, out var stolenC);
        Assert.True(stolenC);
    }

    [Fact]
    public void ReportReceived_ClampsToEnd_AfterSplit()
    {
        var m = SegmentManager.CreateInitial(4_000_000, 1);
        m.TryAcquire(out var seg, out _);
        m.ReportReceived(seg!, 100);
        m.TryAcquire(out _, out _); // End küçülür
        var end = m.GetEnd(seg!);
        var accepted = m.ReportReceived(seg!, 3_999_999, out var observedEnd);
        Assert.Equal(end, accepted);
        Assert.Equal(end, observedEnd);
    }

    [Fact]
    public void ConnectionCost_RaisesSplitThreshold()
    {
        var m = SegmentManager.CreateInitial(8_000_000, 1);
        m.ConnectionCostFactor = 2;
        m.UpdateConnectionCost(TimeSpan.FromMilliseconds(100), 30_000_000); // 3 MB maliyet -> eşik 6 MB
        Assert.Equal(6_000_000, m.SplitThreshold);
        m.TryAcquire(out var seg, out _);
        m.ReportReceived(seg!, 3_000_000); // kalan 5 MB < 6 MB
        Assert.False(m.TrySteal(out _));
    }

    [Fact]
    public void SlowMarkedSegment_IsPreferredVictim()
    {
        var m = SegmentManager.CreateInitial(8_000_000, 2, minSplitBytes: 1000);
        m.TryAcquire(out var big, out _);
        m.TryAcquire(out var small, out _);
        m.ReportReceived(big!, 1_000_000); // big'in kalanı 3 MB
        m.ReportReceived(small!, 4_000_000 + 3_000_000); // small'ın kalanı 1 MB, ama yavaş
        Assert.True(m.MarkSlow(small!));
        m.TryAcquire(out var thief, out var stolen);
        Assert.True(stolen);
        Assert.Equal(small!.End, m.GetEnd(small));
        Assert.True(thief!.Start >= 7_000_000);
    }

    [Fact]
    public void RewindToPersisted_DropsUnwrittenReceivedBytes()
    {
        var m = SegmentManager.CreateInitial(1000, 1, minSplitBytes: 2);
        m.TryAcquire(out var seg, out _);
        m.ReportReceived(seg!, 500);
        m.ReportPersisted(seg!, 300);
        m.RewindToPersisted(seg!);
        Assert.Equal(300, seg!.ReceivedOffset);
        AssertInvariants(m, 1000);
    }

    [Fact]
    public void MinSplitBelowTwo_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentManager.CreateInitial(100, 2, minSplitBytes: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SegmentManager.FromSnapshot([], minSplitBytes: 1));
    }

    [Fact]
    public void Steal_NeverProducesEmptySegments_WithTinyThreshold()
    {
        var m = SegmentManager.CreateInitial(5, 1, minSplitBytes: 2);
        m.TryAcquire(out _, out _);
        while (m.TryAcquire(out _, out _))
        {
            AssertInvariants(m, 5);
        }

        AssertInvariants(m, 5);
    }

    [Fact]
    public void Snapshot_FromSnapshot_RoundTrips()
    {
        var m = SegmentManager.CreateInitial(5_000_000, 3, minSplitBytes: 1000);
        m.TryAcquire(out var a, out _);
        m.ReportReceived(a!, a!.Start + 5000);
        m.ReportPersisted(a, a.Start + 3000);

        var snap = m.Snapshot();
        var restored = SegmentManager.FromSnapshot(snap, 1000);
        var infos = restored.GetSegments();
        Assert.Equal(snap.Count, infos.Count);
        for (var i = 0; i < snap.Count; i++)
        {
            Assert.Equal(snap[i].Start, infos[i].Start);
            Assert.Equal(snap[i].End, infos[i].End);
            Assert.Equal(snap[i].PersistedOffset, infos[i].PersistedOffset);
            Assert.Equal(infos[i].PersistedOffset, infos[i].ReceivedOffset); // resume: received = persisted
        }

        AssertInvariants(restored, 5_000_000);
    }

    [Fact]
    public void FromSnapshot_RejectsGapsAndBadOffsets()
    {
        Assert.Throws<ArgumentException>(() => SegmentManager.FromSnapshot(
            [new SegmentRecord { Start = 0, End = 10, PersistedOffset = 0 }, new SegmentRecord { Start = 11, End = 20, PersistedOffset = 11 }]));
        Assert.Throws<ArgumentException>(() => SegmentManager.FromSnapshot(
            [new SegmentRecord { Start = 0, End = 10, PersistedOffset = 11 }]));
    }

    [Fact]
    public void FromSnapshot_FullSegmentsAreCompleted()
    {
        var m = SegmentManager.FromSnapshot(
            [new SegmentRecord { Start = 0, End = 10, PersistedOffset = 10 }, new SegmentRecord { Start = 10, End = 20, PersistedOffset = 12 }]);
        Assert.False(m.AllCompleted);
        Assert.True(m.TryAcquire(out var seg, out var stolen));
        Assert.False(stolen);
        Assert.Equal(10, seg!.Start);
        Assert.Equal(12, seg.ReceivedOffset);
    }

    [Fact]
    public void SingleMode_NeverSplits()
    {
        var m = SegmentManager.CreateSingle(100_000_000);
        Assert.True(m.TryAcquire(out var seg, out _));
        Assert.False(m.TryAcquire(out _, out _));
        m.ReportReceived(seg!, 10);
        Assert.False(m.TrySteal(out _));
    }

    [Fact]
    public void Invariants_HoldUnderRandomScenarios()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var rng = new Random(seed);
            var total = rng.NextInt64(1, 200_000);
            var connections = rng.Next(1, 9);
            var minSplit = rng.Next(2, 5000);
            var m = SegmentManager.CreateInitial(total, connections, minSplit);
            m.ConnectionCostFactor = rng.Next(0, 3);
            if (rng.Next(3) == 0)
            {
                m.UpdateConnectionCost(TimeSpan.FromMilliseconds(rng.Next(1, 50)), rng.Next(1000, 1_000_000));
            }

            var owned = new List<Segment>();
            AssertInvariants(m, total);

            for (var step = 0; step < 300; step++)
            {
                switch (rng.Next(6))
                {
                    case 0 or 1:
                        if (m.TryAcquire(out var got, out var stolen))
                        {
                            Assert.Equal(SegmentState.Active, got!.State);
                            if (stolen)
                            {
                                Assert.True(got.Start >= 0);
                            }

                            owned.Add(got);
                        }

                        break;
                    case 2 or 3 when owned.Count > 0:
                    {
                        var s = owned[rng.Next(owned.Count)];
                        if (s.State == SegmentState.Active)
                        {
                            var (recv, end) = m.GetRemaining(s);
                            var accepted = m.ReportReceived(s, recv + rng.NextInt64(0, (end - recv) + 5));
                            Assert.InRange(accepted, recv, end);
                        }

                        break;
                    }

                    case 4 when owned.Count > 0:
                    {
                        var s = owned[rng.Next(owned.Count)];
                        if (s.State == SegmentState.Active)
                        {
                            var info = m.GetSegments().First(x => x.Id == s.Id);
                            m.ReportPersisted(s, info.PersistedOffset + rng.NextInt64(0, info.ReceivedOffset - info.PersistedOffset + 1));
                        }

                        break;
                    }

                    case 5 when owned.Count > 0:
                    {
                        var s = owned[rng.Next(owned.Count)];
                        if (s.State == SegmentState.Active)
                        {
                            var (_, end) = m.GetRemaining(s);
                            if (m.ReportReceived(s, end) == end)
                            {
                                m.ReportPersisted(s, end);
                                m.Complete(s);
                            }
                        }

                        break;
                    }
                }

                AssertInvariants(m, total);
            }

            // Hepsini bitir.
            while (!m.AllCompleted)
            {
                foreach (var s in owned.Where(x => x.State == SegmentState.Active).ToList())
                {
                    var (_, end) = m.GetRemaining(s);
                    m.ReportReceived(s, end);
                    m.ReportPersisted(s, end);
                    m.Complete(s);
                }

                while (m.TryAcquire(out var g, out _))
                {
                    owned.Add(g!);
                }
            }

            AssertInvariants(m, total);
        }
    }

    [Fact]
    public async Task ParallelStress_StealAndReport_KeepsInvariants()
    {
        const long total = 50_000_000;
        var m = SegmentManager.CreateInitial(total, 4, minSplitBytes: 2000);
        var done = 0;
        using var startBarrier = new Barrier(8); // hepsi birlikte başlasın: yüklü makinede geç başlayan thread'ler çalacak iş bulamazdı
        var tasks = Enumerable.Range(0, 8).Select(w => Task.Factory.StartNew(() =>
        {
            var rng = new Random(w);
            startBarrier.SignalAndWait();
            while (m.TryAcquire(out var seg, out _))
            {
                // Her thread yalnız kendi segmentinin ofsetlerini ilerletir; diğerleri onu böler.
                while (true)
                {
                    var (recv, end) = m.GetRemaining(seg!);
                    if (recv >= end)
                    {
                        break;
                    }

                    var accepted = m.ReportReceived(seg!, recv + rng.Next(1, 4000), out _);
                    var info = m.GetSegments().First(x => x.Id == seg!.Id);
                    m.ReportPersisted(seg!, Math.Min(accepted, info.ReceivedOffset));
                }

                var (r2, e2) = m.GetRemaining(seg!);
                Assert.Equal(e2, r2);
                m.ReportPersisted(seg!, e2);
                m.Complete(seg!);
                Interlocked.Increment(ref done);
            }
        }, TaskCreationOptions.LongRunning)).ToArray();

        await Task.WhenAll(tasks);
        Assert.True(m.AllCompleted);
        AssertInvariants(m, total);
        Assert.True(m.StealCount > 0);
        Assert.Equal(m.GetSegments().Count, done);
    }

    // --- SharedTokenBucket ---

    [Fact]
    public async Task TokenBucket_LimitsRate_WithFakeTime()
    {
        var time = new FakeTimeProvider();
        var bucket = new SharedTokenBucket(1_000_000, time); // burst = 1 MB
        await bucket.ConsumeAsync(1_000_000); // burst: bekleme yok

        var pending = bucket.ConsumeAsync(500_000).AsTask(); // 0.5 s gecikmeli
        Assert.False(pending.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(499));
        await Task.Yield();
        Assert.False(pending.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(2));
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TokenBucket_SharedByMultipleConsumers_TotalRateHolds()
    {
        var time = new FakeTimeProvider();
        var bucket = new SharedTokenBucket(1_000_000, time);
        await bucket.ConsumeAsync(1_000_000); // burst'i boşalt

        var tasks = Enumerable.Range(0, 4).Select(_ => bucket.ConsumeAsync(250_000).AsTask()).ToArray();
        // Toplam 1 MB borç -> hepsi bitmesi 1 sn.
        time.Advance(TimeSpan.FromMilliseconds(900));
        await Task.Yield();
        Assert.Contains(tasks, t => !t.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(150));
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TokenBucket_Cancellation_RefundsAndThrows()
    {
        var time = new FakeTimeProvider();
        var bucket = new SharedTokenBucket(1000, time);
        await bucket.ConsumeAsync(SharedTokenBucket.MinBurstBytes);
        using var cts = new CancellationTokenSource();
        var pending = bucket.ConsumeAsync(1000, cts.Token).AsTask();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public void TokenBucket_NullOrZeroRate_IsUnlimited()
    {
        Assert.Null(SharedTokenBucket.Create(null));
        Assert.Null(SharedTokenBucket.Create(0));
        Assert.NotNull(SharedTokenBucket.Create(10));
    }
}
