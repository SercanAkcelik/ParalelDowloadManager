using System.Text;
using System.Text.Json;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 17b: kapasite sinyalinde bekleyen worker parçasını havuza bırakır; bekleme parçasız ve yuvasızdır.</summary>
public sealed class SegmentReturnTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public SegmentReturnTests() => Directory.CreateDirectory(_dir);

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

    private static List<JsonElement> Parse(MemoryStream ms)
    {
        var list = new List<JsonElement>();
        foreach (var line in Encoding.UTF8.GetString(ms.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            list.Add(doc.RootElement.Clone());
        }

        return list;
    }

    private static string Ev(JsonElement e) => e.GetProperty("ev").GetString()!;

    private DownloadRequest Req(MockDownloadServer server, string name, int connections) => new()
    {
        Uri = server.FileUri, Connections = connections, OutputPath = Path.Combine(_dir, name), HttpVersion = HttpVersionPreference.Http11,
    };

    /// <summary>
    /// Her segment_return için olay sırasına göre: aynı segment için sonraki "range" olayı FARKLI worker'a ait olmalı ve ret alanın
    /// park süresi dolmadan (t farkı &lt; delay_ms) gelmeli; yani parça park boyunca sahipsiz kalmaz. En az bir devir zorunlu.
    /// </summary>
    private static List<(JsonElement Return, JsonElement Next)> AssertReturnedSegmentsTakenByOthersBeforeWaitEnds(List<JsonElement> events)
    {
        var returns = events.Where(e => Ev(e) == "segment_return").ToList();
        Assert.NotEmpty(returns);
        var pairs = new List<(JsonElement, JsonElement)>();
        foreach (var r in returns)
        {
            var seg = r.GetProperty("segment").GetInt32();
            var seq = r.GetProperty("seq").GetInt64();
            var next = events.FirstOrDefault(e => Ev(e) == "range" && e.GetProperty("segment").GetInt32() == seg
                && e.GetProperty("seq").GetInt64() > seq);
            Assert.True(next.ValueKind != JsonValueKind.Undefined, $"Segment {seg} geri verildikten sonra hiç alınmadı");
            Assert.NotEqual(r.GetProperty("worker").GetInt32(), next.GetProperty("worker").GetInt32());
            var gap = next.GetProperty("t").GetDouble() - r.GetProperty("t").GetDouble();
            Assert.True(gap < r.GetProperty("delay_ms").GetDouble(), $"Segment {seg} park süresi boyunca sahipsiz kaldı ({gap} ms)");
            pairs.Add((r, next));
        }

        return pairs;
    }

    [Fact]
    public async Task Silent_limit_returns_segment_and_another_worker_takes_it_before_wait_ends()
    {
        const int size = 16 * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            AbortRangeRequestsBeforeHeaders = 1,
            AbortRequestsAboveConcurrency = 2,
            ConcurrentAbortDelay = TimeSpan.FromMilliseconds(100),
            BytesPerSecond = 4 * 1024 * 1024,
            LargeChunks = true,
        });
        using var ms = new MemoryStream();
        var path = Path.Combine(_dir, "silent.bin");
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = trace, MinSplitBytes = size / 8, TailMinSplitBytes = 0,
                RetryBaseDelay = TimeSpan.FromSeconds(3), RetryMaxDelay = TimeSpan.FromSeconds(3), MaxRetries = 40,
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await new DownloadEngine(options).DownloadAsync(Req(server, "silent.bin", 8), cancellationToken: timeout.Token);
        }

        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
        var events = Parse(ms);
        Assert.All(events.Where(e => Ev(e) == "segment_return"), e => Assert.Equal("silent_limit", e.GetProperty("reason").GetString()));
        Assert.Contains(events, e => Ev(e) == "retry_wait" && e.GetProperty("reason").GetString() == "silent_limit" && e.GetProperty("released").GetBoolean());
        AssertReturnedSegmentsTakenByOthersBeforeWaitEnds(events);
    }

    [Fact]
    public async Task Immediate_429_with_observed_capacity_returns_segment_and_another_worker_takes_it()
    {
        const int size = 8 * 1024 * 1024;
        var headersGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            MaxConcurrentRequests = 5,
            ContentGetHeadersGate = headersGate.Task,
            RetryAfter = "1",
        });
        using var ms = new MemoryStream();
        var path = Path.Combine(_dir, "rl.bin");
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = new GateAfterRejectsTrace(trace, 3, headersGate), MinSplitBytes = size / 8, TailMinSplitBytes = 0, RetryAfterGate = false,
                RateLimitBaseDelay = TimeSpan.FromMilliseconds(10), RateLimitMaxDelay = TimeSpan.FromMilliseconds(500),
                RateLimitReduceCooldown = TimeSpan.FromSeconds(15),
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await new DownloadEngine(options).DownloadAsync(Req(server, "rl.bin", 8), cancellationToken: timeout.Token);
        }

        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
        var events = Parse(ms);
        Assert.Equal(5, events.Where(e => Ev(e) == "concurrency" && e.GetProperty("dir").GetString() == "down")
            .Min(e => e.GetProperty("limit").GetInt32()));
        Assert.All(events.Where(e => Ev(e) == "segment_return"), e => Assert.Equal("rate_limit", e.GetProperty("reason").GetString()));
        AssertReturnedSegmentsTakenByOthersBeforeWaitEnds(events);
    }

    [Fact]
    public async Task Rate_limit_without_other_connections_keeps_segment_and_old_behavior()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            TooManyRequestsAfter = 0, // her içerik GET'i (probe'un bytes=0-0'ı hariç) kesin 429; yalnız ilk 2'si
            TooManyRequestsCount = 2,
        });
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = trace, RateLimitBaseDelay = TimeSpan.FromMilliseconds(10), RateLimitMaxDelay = TimeSpan.FromMilliseconds(50),
            };
            await new DownloadEngine(options).DownloadAsync(Req(server, "solo.bin", 1)).WaitAsync(TimeSpan.FromSeconds(15));
        }

        var events = Parse(ms);
        Assert.DoesNotContain(events, e => Ev(e) == "segment_return");
        var waits = events.Where(e => Ev(e) == "retry_wait" && e.GetProperty("reason").GetString() == "rate_limit").ToList();
        Assert.NotEmpty(waits); // 429 yoluna gerçekten girildi
        Assert.All(waits, e => Assert.False(e.GetProperty("released").GetBoolean()));
    }

    [Fact]
    public async Task Partially_downloaded_segment_is_returned_and_completed_by_another_worker_with_correct_bytes()
    {
        const int size = 8 * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            MaxConcurrentRequests = 2,
            DropAfterBytes = 200 * 1024,
            MaxDrops = 6,
            BytesPerSecond = 4 * 1024 * 1024,
            LargeChunks = true,
            RetryAfter = "1",
        });
        using var ms = new MemoryStream();
        var path = Path.Combine(_dir, "partial.bin");
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = trace, MinSplitBytes = size / 8, TailMinSplitBytes = 0, MaxRetries = 40, RetryAfterGate = false,
                RetryBaseDelay = TimeSpan.FromMilliseconds(10), RetryMaxDelay = TimeSpan.FromMilliseconds(50),
                RateLimitBaseDelay = TimeSpan.FromMilliseconds(10), RateLimitMaxDelay = TimeSpan.FromMilliseconds(500),
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await new DownloadEngine(options).DownloadAsync(Req(server, "partial.bin", 4), cancellationToken: timeout.Token);
        }

        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
        var events = Parse(ms);
        var partial = events.Where(e => Ev(e) == "segment_return" && e.GetProperty("persisted").GetInt64() > 0).ToList();
        Assert.NotEmpty(partial);
        var pairs = AssertReturnedSegmentsTakenByOthersBeforeWaitEnds(events);
        // Devralan worker istek aralığını persisted ofsetinden başlatır (alınan bayt yeniden indirilmez, boşluk kalmaz).
        foreach (var (ret, next) in pairs.Where(p => p.Return.GetProperty("persisted").GetInt64() > 0))
        {
            Assert.Equal(ret.GetProperty("persisted").GetInt64(), next.GetProperty("start").GetInt64());
        }
    }

    [Fact]
    public async Task Parked_workers_wake_early_when_others_finish_all_work()
    {
        const int size = 4 * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            MaxConcurrentRequests = 2,
            RetryAfter = "10",
            BytesPerSecond = 2 * 1024 * 1024,
            LargeChunks = true,
        });
        var path = Path.Combine(_dir, "early.bin");
        var options = new DownloadEngineOptions
        {
            MinSplitBytes = size / 4, TailMinSplitBytes = 0, RateLimitBaseDelay = TimeSpan.FromMilliseconds(10), RetryAfterGate = false,
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await new DownloadEngine(options).DownloadAsync(Req(server, "early.bin", 4)).WaitAsync(TimeSpan.FromSeconds(30));

        // Ret alanlar 10 sn park eder; indirme başkalarınca bitince beklemeyi beklemeden tamamlanmalı (park/2 altında).
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Süre: {watch.Elapsed}");
        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Cancel_while_parked_without_segment_ends_cleanly_and_resume_completes()
    {
        const int size = 8 * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            MaxConcurrentRequests = 2,
            RetryAfter = "3",
            BytesPerSecond = 2 * 1024 * 1024,
            LargeChunks = true,
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var ms = new MemoryStream();
        var path = Path.Combine(_dir, "cancel.bin");
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = new CancelOnReturnTrace(trace, cts, TimeSpan.FromMilliseconds(300)), MinSplitBytes = size / 8, TailMinSplitBytes = 0,
                RateLimitBaseDelay = TimeSpan.FromMilliseconds(10),
            };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new DownloadEngine(options).DownloadAsync(Req(server, "cancel.bin", 8), cancellationToken: cts.Token));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"İptal gecikti: {watch.Elapsed}");
        }

        var events = Parse(ms);
        var returned = events.First(e => Ev(e) == "segment_return"); // iptal, park başladıktan (yuva bırakıldıktan) 300 ms sonra
        Assert.True(File.Exists(path + BoltFetch.Storage.ResumeJournal.MetaSuffix), "journal korunmalı");
        var segStart = events.First(e => Ev(e) == "range" && e.GetProperty("segment").GetInt32() == returned.GetProperty("segment").GetInt32())
            .GetProperty("seg_start").GetInt64();
        var (status, meta) = BoltFetch.Storage.ResumeJournal.TryLoad(path);
        Assert.Equal(BoltFetch.Storage.JournalLoadStatus.Ok, status);
        var record = Assert.Single(meta!.Segments!, x => x.Start == segStart);
        Assert.Equal(returned.GetProperty("persisted").GetInt64(), record.PersistedOffset);

        var resumeRequest = new DownloadRequest
        {
            Uri = server.FileUri, Connections = 1, OutputPath = path, HttpVersion = HttpVersionPreference.Http11, ResumeMode = ResumeMode.Required,
        };
        var resumed = await new DownloadEngine(new DownloadEngineOptions { MinSplitBytes = size / 8 })
            .DownloadAsync(resumeRequest).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(resumed.Resumed);
        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
    }

    private sealed class GateAfterRejectsTrace(IDownloadTrace inner, int remaining, TaskCompletionSource gate) : IDownloadTrace
    {
        public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
        {
            inner.Write(ev, worker, segment, attempt, fields);
            if (ev == "segment_return" && Interlocked.Decrement(ref remaining) == 0)
            {
                gate.TrySetResult();
            }
        }
    }

    private sealed class CancelOnReturnTrace(IDownloadTrace inner, CancellationTokenSource cts, TimeSpan delay) : IDownloadTrace
    {
        public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
        {
            inner.Write(ev, worker, segment, attempt, fields);
            if (ev == "segment_return")
            {
                cts.CancelAfter(delay);
            }
        }
    }
}
