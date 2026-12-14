using System.Text;
using System.Text.Json;
using BoltFetch.Cli;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;
using Spectre.Console;

namespace BoltFetch.Tests;

public sealed class TraceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public TraceTests() => Directory.CreateDirectory(_dir);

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

    private static List<JsonElement> Parse(string text)
    {
        var list = new List<JsonElement>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line); // geçerli JSON değilse patlar
            list.Add(doc.RootElement.Clone());
        }

        return list;
    }

    private static DownloadEngineOptions Opts(IDownloadTrace? trace) => new()
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(50),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
        Trace = trace,
    };

    private static void AssertRequiredFields(IEnumerable<JsonElement> events)
    {
        foreach (var e in events)
        {
            foreach (var name in new[] { "t", "seq", "ev", "worker", "segment", "attempt" })
            {
                Assert.True(e.TryGetProperty(name, out _), $"'{name}' alanı yok: {e}");
            }
        }
    }

    [Fact]
    public async Task Download_with_trace_writes_valid_jsonl_with_expected_events()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2L * 1024 * 1024 });
        var path = Path.Combine(_dir, "t.jsonl");
        await using (var trace = new JsonlDownloadTrace(path))
        {
            var request = new DownloadRequest
            {
                Uri = server.FileUri, Connections = 4, OutputPath = Path.Combine(_dir, "o.bin"), HttpVersion = HttpVersionPreference.Http11,
            };
            await new DownloadEngine(Opts(trace)).DownloadAsync(request);
        }

        var events = Parse(await File.ReadAllTextAsync(path));
        AssertRequiredFields(events);
        var kinds = events.Select(e => e.GetProperty("ev").GetString()).ToHashSet();
        foreach (var expected in new[] { "download_start", "range", "connect", "headers", "first_byte", "close", "download_end" })
        {
            Assert.Contains(expected, kinds);
        }

        // Zaman ve sıra monoton.
        for (var i = 1; i < events.Count; i++)
        {
            Assert.True(events[i].GetProperty("t").GetDouble() >= events[i - 1].GetProperty("t").GetDouble());
            Assert.True(events[i].GetProperty("seq").GetInt64() > events[i - 1].GetProperty("seq").GetInt64());
        }

        // Aynı isteğin olayları aynı attempt kimliğini taşır; her connect'in bir close'u var.
        var connects = events.Where(e => e.GetProperty("ev").GetString() == "connect").Select(e => e.GetProperty("attempt").GetInt32()).ToList();
        var closes = events.Where(e => e.GetProperty("ev").GetString() == "close").Select(e => e.GetProperty("attempt").GetInt32()).ToList();
        Assert.Equal(connects.Order(), closes.Order());
        Assert.Equal("completed", events.First(e => e.GetProperty("ev").GetString() == "close").GetProperty("reason").GetString());
        Assert.Equal("Completed", events.Last().GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task Trace_never_contains_query_string_or_sensitive_header_values()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 512 * 1024 });
        var path = Path.Combine(_dir, "p.jsonl");
        await using (var trace = new JsonlDownloadTrace(path))
        {
            var request = new DownloadRequest
            {
                Uri = new Uri(server.FileUri + "?sig=SECRETSIG123&token=TOPSECRET"),
                Connections = 2,
                OutputPath = Path.Combine(_dir, "o.bin"),
                HttpVersion = HttpVersionPreference.Http11,
                Cookie = "session=COOKIESECRET",
                Headers = [new("Authorization", "Bearer AUTHSECRET"), new("X-Api-Key", "KEYSECRET")],
            };
            await new DownloadEngine(Opts(trace)).DownloadAsync(request);
        }

        var text = await File.ReadAllTextAsync(path);
        Assert.NotEmpty(text);
        foreach (var secret in new[] { "SECRETSIG123", "TOPSECRET", "COOKIESECRET", "AUTHSECRET", "KEYSECRET", "?sig", "sig=" })
        {
            Assert.DoesNotContain(secret, text);
        }
    }

    [Fact]
    public void Sanitizer_strips_query_fragment_and_userinfo()
    {
        Assert.Equal("https://host.example:8443/a/b.bin", TraceSanitizer.Url(new Uri("https://user:pw@host.example:8443/a/b.bin?x=1#frag")));
    }

    [Fact]
    public void TraceError_never_carries_free_text()
    {
        const string secret = "Authorization: Bearer AUTHSECRET Cookie: COOKIESECRET X-Key: KEYSECRET ?sig=SIGSECRET";
        var errors = new Exception[]
        {
            new HttpRequestException(HttpRequestError.ConnectionError, secret, new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionReset)),
            new TransientFailureException($"Sunucu 503 {secret} döndü.") { HttpStatus = 503 },
            new BoltFetchException(BoltFetchErrorCode.HttpStatus, secret, System.Net.HttpStatusCode.Forbidden),
            new IOException(secret),
        };
        foreach (var ex in errors)
        {
            var e = TraceError.From(ex);
            var flat = string.Join("|", e.Type, e.Status, e.Socket, e.HttpError, e.Code);
            Assert.DoesNotContain("SECRET", flat);
            Assert.DoesNotContain("sig=", flat);
        }

        Assert.Equal("ConnectionReset", TraceError.From(errors[0]).Socket);
        Assert.Equal("ConnectionError", TraceError.From(errors[0]).HttpError);
        Assert.Equal(503, TraceError.From(errors[1]).Status);
        Assert.Equal("HttpStatus", TraceError.From(errors[2]).Code);
        Assert.Equal(403, TraceError.From(errors[2]).Status);
    }

    [Fact]
    public async Task Concurrent_writes_keep_every_line_intact()
    {
        using var ms = new MemoryStream();
        const int threads = 16;
        const int perThread = 500;
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            await Task.WhenAll(Enumerable.Range(0, threads).Select(w => Task.Run(() =>
            {
                for (var i = 0; i < perThread; i++)
                {
                    trace.Write("x", w, i, i, ("msg", new string('ç', 40) + "\"\\\n" + w), ("n", (long)i), ("f", double.NaN));
                }
            })));
        }

        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        Assert.Equal(threads * perThread, events.Count);
        AssertRequiredFields(events);
        Assert.Equal(threads * perThread, events.Select(e => e.GetProperty("seq").GetInt64()).Distinct().Count());
        Assert.All(events, e => Assert.Equal(JsonValueKind.Null, e.GetProperty("f").ValueKind));
    }

    [Fact]
    public async Task Write_after_dispose_is_ignored()
    {
        using var ms = new MemoryStream();
        var trace = new JsonlDownloadTrace(ms, leaveOpen: true);
        trace.Write("a", 0, 0, 0);
        await trace.DisposeAsync();
        trace.Write("b", 0, 0, 0);
        await trace.DisposeAsync(); // tekrar güvenli
        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        Assert.Single(events);
    }

    [Fact]
    public async Task Slow_worker_produces_split_and_watchdog_free_events_with_consistent_ids()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024,
            SlowRangeStarts = new HashSet<long> { 0 },
            SlowBytesPerSecond = 1024 * 1024,
        });
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var request = new DownloadRequest
            {
                Uri = server.FileUri, Connections = 2, OutputPath = Path.Combine(_dir, "o.bin"), HttpVersion = HttpVersionPreference.Http11,
            };
            await new DownloadEngine(Opts(trace)).DownloadAsync(request);
        }

        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        var splits = events.Where(e => e.GetProperty("ev").GetString() == "split").ToList();
        Assert.Contains(splits, e => e.GetProperty("result").GetString() == "split" && e.GetProperty("new_start").GetInt64() > 0);
        Assert.Contains(events, e => e.GetProperty("ev").GetString() == "close" && e.GetProperty("reason").GetString() == "split");
    }

    [Fact]
    public async Task Failed_attempts_emit_close_with_pre_http_and_retry_wait()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024,
            DropAfterBytes = 100_000,
            MaxDrops = 2,
        });
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var request = new DownloadRequest
            {
                Uri = server.FileUri, Connections = 1, OutputPath = Path.Combine(_dir, "o.bin"), HttpVersion = HttpVersionPreference.Http11,
            };
            await new DownloadEngine(Opts(trace)).DownloadAsync(request);
        }

        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        var errorCloses = events.Where(e => e.GetProperty("ev").GetString() == "close" && e.GetProperty("reason").GetString() == "error").ToList();
        Assert.NotEmpty(errorCloses);
        Assert.All(errorCloses, e => Assert.False(e.GetProperty("before_response_headers").GetBoolean())); // başlıklar gelmişti
        Assert.All(events, e => Assert.False(e.TryGetProperty("message", out _))); // serbest hata metni yok
        Assert.Contains(events, e => e.GetProperty("ev").GetString() == "retry_wait" && e.GetProperty("reason").GetString() == "transient");
    }

    [Fact]
    public void TryAcquire_reports_split_decision_and_reasons()
    {
        var m = SegmentManager.CreateInitial(4_000_000, 1, minSplitBytes: 1_000_000);
        Assert.True(m.TryAcquire(out var seg, out _, out var info, wantInfo: true));
        Assert.Null(info); // Pending'den alındı: karar noktası yok

        m.ReportReceived(seg!, 3_500_000); // kalan 500_000 < eşik
        Assert.False(m.TryAcquire(out _, out _, out info, wantInfo: true));
        Assert.Equal("none", info!.Value.Outcome);
        Assert.Equal("below_threshold", info.Value.Reason);
        Assert.Equal(500_000, info.Value.VictimRemaining);
        Assert.Equal(1_000_000, info.Value.Threshold);

        var m2 = SegmentManager.CreateInitial(4_000_000, 1, minSplitBytes: 1_000_000);
        m2.TryAcquire(out _, out _);
        Assert.True(m2.TryAcquire(out var stolen, out var wasStolen, out info, wantInfo: true));
        Assert.True(wasStolen);
        Assert.Equal("split", info!.Value.Outcome);
        Assert.Equal(stolen!.Start, info.Value.NewStart);
        Assert.Equal(stolen.Id, info.Value.NewSegmentId);
        Assert.Equal(4_000_000, info.Value.VictimRemaining);

        var single = SegmentManager.CreateSingle(1000);
        single.TryAcquire(out _, out _);
        Assert.False(single.TryAcquire(out _, out _, out info, wantInfo: true));
        Assert.Equal("not_splittable", info!.Value.Reason);

        // wantInfo=false: hiç bilgi üretilmez.
        Assert.False(single.TryAcquire(out _, out _, out info, wantInfo: false));
        Assert.Null(info);
    }

    private static (CliContext Ctx, StringWriter Err) NewContext()
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(o), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors });
        return (new CliContext(o, e, console, hookConsole: false) { LiveAllowed = false }, e);
    }

    [Fact]
    public async Task Cli_trace_option_creates_file_only_when_given()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 600 * 1024 });

        var (ctx1, err1) = NewContext();
        var traceOff = Path.Combine(_dir, "off.jsonl");
        Assert.Equal(0, await Program.RunAsync(["download", server.FileUri.ToString(), "-o", Path.Combine(_dir, "a.bin"), "--quiet"], ctx1));
        Assert.False(File.Exists(traceOff));
        Assert.Equal(string.Empty, err1.ToString());

        var (ctx2, _) = NewContext();
        var traceOn = Path.Combine(_dir, "sub", "on.jsonl");
        Assert.Equal(0, await Program.RunAsync(
            ["download", server.FileUri.ToString(), "-o", Path.Combine(_dir, "b.bin"), "--quiet", "--trace", traceOn], ctx2));
        var events = Parse(await File.ReadAllTextAsync(traceOn));
        AssertRequiredFields(events);
        Assert.Contains(events, e => e.GetProperty("ev").GetString() == "download_end");
    }

    [Fact]
    public async Task Cli_trace_unwritable_path_fails_cleanly()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100 * 1024 });
        var (ctx, err) = NewContext();
        var blocker = Path.Combine(_dir, "file.txt");
        await File.WriteAllTextAsync(blocker, "x");
        var code = await Program.RunAsync(
            ["download", server.FileUri.ToString(), "-o", Path.Combine(_dir, "c.bin"), "--quiet", "--trace", Path.Combine(blocker, "t.jsonl")], ctx);
        Assert.NotEqual(0, code);
        Assert.Contains("--trace", err.ToString());
    }

    private sealed class FailingStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new IOException("disk dolu (test)");
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("disk dolu (test)");
    }

    [Fact]
    public async Task Failing_stream_drains_queue_and_reports_warning_without_throwing()
    {
        var trace = new JsonlDownloadTrace(new FailingStream(), leaveOpen: true);
        for (var i = 0; i < 1000; i++)
        {
            trace.Write("x", 0, 0, 0, ("i", i));
        }

        await trace.DisposeAsync(); // fırlatmaz
        Assert.NotNull(trace.Warning);
        Assert.Contains("eksik", trace.Warning);
    }

    [Fact]
    public async Task Concurrent_dispose_calls_wait_for_the_same_completion()
    {
        using var ms = new MemoryStream();
        var trace = new JsonlDownloadTrace(ms, leaveOpen: true);
        for (var i = 0; i < 5000; i++)
        {
            trace.Write("x", 0, 0, 0, ("i", i));
        }

        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            await trace.DisposeAsync();
            // Dönen her çağrı için kuyruk tamamen yazılmış olmalı.
            return Parse(Encoding.UTF8.GetString(ms.ToArray())).Count;
        })).ToArray();
        var counts = await Task.WhenAll(tasks);
        Assert.All(counts, c => Assert.Equal(5000, c));
        Assert.Null(trace.Warning);
    }

    [Fact]
    public async Task Request_events_match_server_request_count_and_phases()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2L * 1024 * 1024 });
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var request = new DownloadRequest
            {
                Uri = server.FileUri, Connections = 4, OutputPath = Path.Combine(_dir, "o.bin"), HttpVersion = HttpVersionPreference.Http11,
            };
            await new DownloadEngine(Opts(trace)).DownloadAsync(request);
        }

        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        var requests = events.Where(e => e.GetProperty("ev").GetString() == "request").ToList();
        Assert.Equal(server.Requests.Count, requests.Count);
        Assert.Contains(requests, e => e.GetProperty("phase").GetString() == "probe");
        Assert.Contains(requests, e => e.GetProperty("phase").GetString() == "segment");
        Assert.Equal(requests.Count, events.Count(e => e.GetProperty("ev").GetString() == "response"));
        var end = events.First(e => e.GetProperty("ev").GetString() == "transfer_end");
        Assert.Equal(requests.Count, end.GetProperty("http_sends").GetInt32());
        // download_start/download_end tüm indirmeyi kapsar.
        Assert.Equal("download_start", events[0].GetProperty("ev").GetString());
        Assert.Equal("download_end", events[^1].GetProperty("ev").GetString());
    }

    [Fact]
    public async Task Single_abort_before_response_headers_is_retried_without_reducing_concurrency()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            AbortRangeRequestsBeforeHeaders = 1,
            RangeAbortDelay = TimeSpan.FromMilliseconds(400),
        });
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var request = new DownloadRequest
            {
                Uri = server.FileUri, Connections = 4, OutputPath = Path.Combine(_dir, "o.bin"), HttpVersion = HttpVersionPreference.Http11,
            };
            await new DownloadEngine(Opts(trace)).DownloadAsync(request);
        }

        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        var pre = events.Where(e => e.GetProperty("ev").GetString() == "close" && e.GetProperty("before_response_headers").GetBoolean()).ToList();
        var close = Assert.Single(pre);
        Assert.Equal("error", close.GetProperty("reason").GetString());
        Assert.False(close.GetProperty("got_bytes").GetBoolean());
        var start = Assert.Single(events, e => e.GetProperty("ev").GetString() == "range"
            && e.GetProperty("attempt").GetInt32() == close.GetProperty("attempt").GetInt32());
        Assert.Contains(events, e => e.GetProperty("ev").GetString() == "close" && e.GetProperty("persisted").GetInt64() > 0
            && e.GetProperty("seq").GetInt64() > start.GetProperty("seq").GetInt64()
            && e.GetProperty("seq").GetInt64() < close.GetProperty("seq").GetInt64());
        Assert.DoesNotContain(events, e => e.GetProperty("ev").GetString() == "concurrency");
        // Her kopan istek için sunucu tarafında karşılığı olan bir request olayı var.
        var sends = events.Count(e => e.GetProperty("ev").GetString() == "request");
        Assert.Equal(server.Requests.Count, sends);
        Assert.Equal("Completed", events[^1].GetProperty("outcome").GetString());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public async Task Repeated_pre_header_closes_reduce_eight_connections_to_observed_capacity(int capacity)
    {
        const int size = 16 * 1024 * 1024;

        async Task<(int Requests, List<JsonElement> Events)> DownloadAsync(string name, TimeProvider time)
        {
            await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
            {
                Size = size,
                AbortRangeRequestsBeforeHeaders = 1,
                AbortRequestsAboveConcurrency = capacity,
                ConcurrentAbortDelay = TimeSpan.FromMilliseconds(200),
                // İlk ret ve yeniden deneme başlıkları gelirken kabul edilen ilk gövdeleri açık tut.
                BytesPerSecond = 2 * 1024 * 1024,
                LargeChunks = true,
            });
            using var ms = new MemoryStream();
            var path = Path.Combine(_dir, name);
            await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
            {
                var options = new DownloadEngineOptions
                {
                    Trace = trace, TimeProvider = time, MinSplitBytes = size / 8, TailMinSplitBytes = 0,
                    RetryBaseDelay = TimeSpan.FromMilliseconds(10), RetryMaxDelay = TimeSpan.FromMilliseconds(100), MaxRetries = 40,
                };
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await new DownloadEngine(options).DownloadAsync(new DownloadRequest
                {
                    Uri = server.FileUri, Connections = 8, OutputPath = path, HttpVersion = HttpVersionPreference.Http11,
                }, cancellationToken: timeout.Token);
            }

            Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
            return (server.Requests.Count, Parse(Encoding.UTF8.GetString(ms.ToArray())));
        }

        var adaptive = await DownloadAsync("adaptive.bin", TimeProvider.System);
        var firstAbort = adaptive.Events.First(e => e.GetProperty("ev").GetString() == "close"
            && e.GetProperty("before_response_headers").GetBoolean());
        Assert.Equal("error", firstAbort.GetProperty("reason").GetString());
        var reduction = Assert.Single(adaptive.Events, e => e.GetProperty("ev").GetString() == "concurrency"
            && e.GetProperty("dir").GetString() == "down");
        Assert.Equal("capacity", reduction.GetProperty("reason").GetString());
        Assert.Equal(capacity, reduction.GetProperty("observed").GetInt32());
        Assert.Equal(capacity, reduction.GetProperty("limit").GetInt32());
        var silentCloses = adaptive.Events.Where(e => e.GetProperty("ev").GetString() == "close"
            && e.GetProperty("reason").GetString() == "silent_limit").ToList();
        Assert.NotEmpty(silentCloses);
        Assert.All(silentCloses, close =>
        {
            Assert.True(close.GetProperty("before_response_headers").GetBoolean());
            var wait = Assert.Single(adaptive.Events, e => e.GetProperty("ev").GetString() == "retry_wait"
                && e.GetProperty("attempt").GetInt32() == close.GetProperty("attempt").GetInt32());
            Assert.Equal("silent_limit", wait.GetProperty("reason").GetString());
            Assert.True(wait.GetProperty("before_response_headers").GetBoolean());
        });
        if (capacity == 2)
        {
            // Sabit zaman damgalarıyla ilerleme sinyali doğrulanamaz; zamanlayıcılar çalışmaya devam eder.
            var baseline = await DownloadAsync("baseline.bin", new TestTimestampProvider());
            Assert.DoesNotContain(baseline.Events, e => e.GetProperty("ev").GetString() == "concurrency");
            Assert.True(adaptive.Requests <= baseline.Requests - 2, $"Uyarlamalı: {adaptive.Requests}, sabit: {baseline.Requests}");
        }
    }

    private sealed class TestTimestampProvider : TimeProvider
    {
        public long Timestamp { get; set; } = 1;

        public override long GetTimestamp() => Timestamp;
    }

    [Theory]
    [InlineData(5, 3, 5)]
    [InlineData(null, 8, 4)]
    public async Task Immediate_rate_limits_reduce_eight_connections_before_success_headers(
        int? serverCapacity, int rejectedRequests, int expectedLimit)
    {
        const int size = 8 * 1024 * 1024;
        var headersGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            MaxConcurrentRequests = serverCapacity,
            TooManyRequestsAfter = serverCapacity is null ? 0 : null,
            TooManyRequestsCount = serverCapacity is null ? rejectedRequests : int.MaxValue,
            ContentGetHeadersGate = headersGate.Task,
            RetryAfter = "1",
        });
        using var ms = new MemoryStream();
        var path = Path.Combine(_dir, "early-rate-limit.bin");
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = new RateLimitHeadersGateTrace(trace, rejectedRequests, headersGate),
                MinSplitBytes = size / 8,
                TailMinSplitBytes = 0,
                RateLimitBaseDelay = TimeSpan.FromMilliseconds(10),
                RateLimitMaxDelay = TimeSpan.FromMilliseconds(500),
                RateLimitReduceCooldown = TimeSpan.FromSeconds(15),
                // Bu test bağlantı sınırı düşüş izini sınar; Retry-After kapısı (Faz 27b) 8 isteği 1 sn arayla açıp süreyi 14 sn'ye (zaman aşımı 15 sn) çıkarıyordu.
                RetryAfterGate = false,
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var result = await new DownloadEngine(options).DownloadAsync(new DownloadRequest
            {
                Uri = server.FileUri, Connections = 8, OutputPath = path, HttpVersion = HttpVersionPreference.Http11,
            }, cancellationToken: timeout.Token);
            Assert.Equal(rejectedRequests, result.RateLimitCount);
        }

        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        var firstSuccess = events.FindIndex(e => e.GetProperty("ev").GetString() == "headers"
            && e.GetProperty("status").GetInt32() == 206);
        Assert.True(firstSuccess >= 0);
        Assert.Equal(rejectedRequests, events.Take(firstSuccess).Count(e => e.GetProperty("ev").GetString() == "headers"
            && e.GetProperty("status").GetInt32() == 429));
        var reductions = events.Where(e => e.GetProperty("ev").GetString() == "concurrency"
            && e.GetProperty("dir").GetString() == "down").ToList();
        Assert.Equal(expectedLimit, reductions.Min(e => e.GetProperty("limit").GetInt32()));
        if (serverCapacity is not null)
        {
            var reduction = Assert.Single(reductions, e => e.GetProperty("limit").GetInt32() == expectedLimit);
            Assert.Equal("capacity", reduction.GetProperty("reason").GetString());
            Assert.Equal("rate_limit", reduction.GetProperty("signal").GetString());
            Assert.Equal(expectedLimit, reduction.GetProperty("observed").GetInt32());
            Assert.Equal(0, reduction.GetProperty("streaming").GetInt32());
            Assert.Equal(expectedLimit, reduction.GetProperty("awaiting_headers").GetInt32());
        }
    }

    private sealed class RateLimitHeadersGateTrace(IDownloadTrace trace, int remaining, TaskCompletionSource headersGate) : IDownloadTrace
    {
        public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
        {
            trace.Write(ev, worker, segment, attempt, fields);
            if (ev != "retry_wait")
            {
                return;
            }

            foreach (var field in fields)
            {
                if (field is { Name: "reason", Value: "rate_limit" } && Interlocked.Decrement(ref remaining) == 0)
                {
                    headersGate.TrySetResult();
                }
            }
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(2)]
    public async Task Rate_limits_reduce_eight_connections_to_observed_capacity(int capacity)
    {
        const int size = 16 * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            MaxConcurrentRequests = capacity,
            RetryAfter = "1",
            RateLimitResponseDelay = TimeSpan.FromMilliseconds(200),
            BytesPerSecond = 2 * 1024 * 1024,
            LargeChunks = true,
        });
        using var ms = new MemoryStream();
        var path = Path.Combine(_dir, "rate-limited.bin");
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var options = new DownloadEngineOptions
            {
                Trace = trace, MinSplitBytes = size / 8, TailMinSplitBytes = 0,
                RateLimitBaseDelay = TimeSpan.FromMilliseconds(10), RateLimitMaxDelay = TimeSpan.FromMilliseconds(500),
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await new DownloadEngine(options).DownloadAsync(new DownloadRequest
            {
                Uri = server.FileUri, Connections = 8, OutputPath = path, HttpVersion = HttpVersionPreference.Http11,
            }, cancellationToken: timeout.Token);
        }

        Assert.Equal(server.GetExpectedBytes(0, size), await File.ReadAllBytesAsync(path));
        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        var reductions = events.Where(e => e.GetProperty("ev").GetString() == "concurrency"
            && e.GetProperty("dir").GetString() == "down").ToList();
        Assert.Equal(capacity, reductions.Min(e => e.GetProperty("limit").GetInt32()));
        var reduction = Assert.Single(reductions, e => e.GetProperty("limit").GetInt32() == capacity);
        Assert.Equal("capacity", reduction.GetProperty("reason").GetString());
        Assert.Equal("rate_limit", reduction.GetProperty("signal").GetString());
        Assert.Equal(capacity, reduction.GetProperty("observed").GetInt32());
        Assert.Equal(capacity, reduction.GetProperty("limit").GetInt32());
        Assert.Contains(events, e => e.GetProperty("ev").GetString() == "retry_wait"
            && e.GetProperty("reason").GetString() == "rate_limit"
            && e.GetProperty("retry_after_ms").GetDouble() == 1000 && e.GetProperty("delay_ms").GetDouble() == 1000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(9)]
    public void Rate_limits_without_a_lower_observation_halve_with_cooldown(int observed)
    {
        var controller = new ConcurrencyController(8, new DownloadEngineOptions { TimeProvider = new TestTimestampProvider() });

        Assert.True(controller.OnSignal(false, observed, rateLimited: true).Reduced);
        Assert.Equal(4, controller.Gate.Limit);
        Assert.False(controller.OnSignal(false, observed, rateLimited: true).Reduced);
        Assert.Equal(4, controller.Gate.Limit);
    }

    [Fact]
    public void Smaller_rate_limit_observations_bypass_cooldown()
    {
        var controller = new ConcurrencyController(8, new DownloadEngineOptions { TimeProvider = new TestTimestampProvider() });

        Assert.True(controller.OnSignal(false, 5, rateLimited: true).Reduced);
        Assert.Equal(5, controller.Gate.Limit);
        Assert.False(controller.OnSignal(false, 5, rateLimited: true).Reduced);
        Assert.True(controller.OnSignal(false, 2, rateLimited: true).Reduced);
        Assert.Equal(2, controller.Gate.Limit);
    }

    [Fact]
    public async Task Unconfirmed_rate_limits_round_up_the_wave_floor_and_reset_it_after_cooldown()
    {
        var time = new TestTimestampProvider();
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            var controller = new ConcurrencyController(9, new DownloadEngineOptions { TimeProvider = time, Trace = trace });

            Assert.True(controller.OnSignal(false, 0, rateLimited: true, awaitingHeaders: 8).Reduced);
            Assert.Equal(8, controller.Gate.Limit);
            Assert.True(controller.OnSignal(false, 0, rateLimited: true, awaitingHeaders: 3).Reduced);
            Assert.Equal(5, controller.Gate.Limit);
            Assert.False(controller.OnSignal(false, 0, rateLimited: true, awaitingHeaders: 2).Reduced);
            Assert.False(controller.OnSignal(false, 0, rateLimited: true).Reduced);

            time.Timestamp += time.TimestampFrequency;
            Assert.True(controller.OnSignal(false, 0, rateLimited: true, awaitingHeaders: 1).Reduced);
            Assert.Equal(3, controller.Gate.Limit);
            Assert.True(controller.OnSignal(false, 1, rateLimited: true, awaitingHeaders: 1).Reduced);
            Assert.Equal(2, controller.Gate.Limit);
        }

        var reduction = Assert.Single(Parse(Encoding.UTF8.GetString(ms.ToArray())), e =>
            e.GetProperty("dir").GetString() == "down" && e.GetProperty("limit").GetInt32() == 5);
        Assert.True(reduction.GetProperty("floored").GetBoolean());
        Assert.Equal(3, reduction.GetProperty("observed").GetInt32());
    }

    [Fact]
    public void Capacity_signals_bypass_halving_cooldown_and_only_lower_the_limit_without_trace()
    {
        var controller = new ConcurrencyController(8, new DownloadEngineOptions { TimeProvider = new TestTimestampProvider() });

        Assert.True(controller.OnSignal(soloAttempt: false).Reduced);
        Assert.Equal(4, controller.Gate.Limit);
        Assert.False(controller.OnSignal(soloAttempt: false).Reduced);

        Assert.True(controller.OnSignal(soloAttempt: false, observedCapacity: 2).Reduced);
        Assert.False(controller.OnSignal(soloAttempt: false, observedCapacity: 2).Reduced);
        Assert.False(controller.OnSignal(soloAttempt: false, observedCapacity: 5).Reduced);
        Assert.Equal(2, controller.Gate.Limit);

        Assert.True(controller.OnSignal(soloAttempt: false, observedCapacity: 0).Reduced);
        Assert.Equal(1, controller.Gate.Limit);
    }

    [Fact]
    public async Task All_requests_closed_before_headers_exhaust_retries_without_reducing_concurrency()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2 * 1024 * 1024,
            AbortRangeRequestsBeforeHeaders = int.MaxValue,
        });
        using var ms = new MemoryStream();
        await using (var trace = new JsonlDownloadTrace(ms, leaveOpen: true))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts(trace)).DownloadAsync(
                new DownloadRequest
                {
                    Uri = server.FileUri, Connections = 4, OutputPath = Path.Combine(_dir, "rejected.bin"),
                    HttpVersion = HttpVersionPreference.Http11,
                }, cancellationToken: timeout.Token));
            Assert.Equal(BoltFetchErrorCode.RetriesExhausted, ex.Code);
        }

        var events = Parse(Encoding.UTF8.GetString(ms.ToArray()));
        Assert.Contains(events, e => e.GetProperty("ev").GetString() == "retry_wait"
            && e.GetProperty("reason").GetString() == "transient");
        Assert.DoesNotContain(events, e => e.GetProperty("ev").GetString() == "concurrency");
    }

    [Fact]
    public async Task Engine_rejects_trace_path_equal_to_target_and_leaves_file_untouched()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 300 * 1024 });
        var target = Path.Combine(_dir, "target.bin");
        await File.WriteAllTextAsync(target, "EXISTING-DATA");
        var trace = new JsonlDownloadTrace(target.ToUpperInvariant()); // büyük/küçük harf duyarsız karşılaştırma
        var request = new DownloadRequest
        {
            Uri = server.FileUri, Connections = 2, OutputPath = target, OverwriteExisting = true, HttpVersion = HttpVersionPreference.Http11,
        };
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts(trace)).DownloadAsync(request));
        await trace.DisposeAsync();
        Assert.Equal(BoltFetchErrorCode.UnsafePath, ex.Code);
        Assert.Equal("EXISTING-DATA", await File.ReadAllTextAsync(target));
        Assert.Null(trace.Warning);
    }

    [Fact]
    public async Task Trace_does_not_clobber_existing_non_trace_file_when_target_never_selected()
    {
        var victim = Path.Combine(_dir, "precious.json");
        await File.WriteAllTextAsync(victim, "{\"keep\":true}");
        var trace = new JsonlDownloadTrace(victim);
        trace.Write("x", 0, 0, 0);
        await trace.DisposeAsync();
        Assert.Equal("{\"keep\":true}", await File.ReadAllTextAsync(victim));
        Assert.NotNull(trace.Warning);

        // Hedef seçilmediyse CreateNew: önceki bir trace kaydı bile ezilmez.
        var again = Path.Combine(_dir, "again.jsonl");
        await using (var t1 = new JsonlDownloadTrace(again))
        {
            t1.Write("a", 0, 0, 0);
        }

        var t2 = new JsonlDownloadTrace(again);
        t2.Write("b", 0, 0, 0);
        await t2.DisposeAsync();
        Assert.NotNull(t2.Warning);
        Assert.Equal("a", Parse(await File.ReadAllTextAsync(again)).Single().GetProperty("ev").GetString());
    }

    [Fact]
    public async Task Probe_failure_leaves_existing_file_at_trace_path_untouched()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { HeadStatusCode = 404 });
        var existing = Path.Combine(_dir, "existing.jsonl");
        await File.WriteAllTextAsync(existing, "{\"t\":1}");
        var (ctx, err) = NewContext();
        var code = await Program.RunAsync(
            ["download", new Uri(server.BaseUri, "/yok").ToString(), "-o", Path.Combine(_dir, "x.bin"), "--quiet", "--trace", existing], ctx);
        Assert.NotEqual(0, code);
        Assert.Equal("{\"t\":1}", await File.ReadAllTextAsync(existing));
        Assert.Contains("Uyarı", err.ToString());
    }

    [Fact]
    public async Task Engine_rejects_trace_path_that_is_a_part_sidecar()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 300 * 1024 });
        var target = Path.Combine(_dir, "side.bin");
        var trace = new JsonlDownloadTrace(target + ".part.idm.meta.tmp");
        var request = new DownloadRequest
        {
            Uri = server.FileUri, Connections = 2, OutputPath = target, HttpVersion = HttpVersionPreference.Http11,
        };
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts(trace)).DownloadAsync(request));
        await trace.DisposeAsync();
        Assert.Equal(BoltFetchErrorCode.UnsafePath, ex.Code);
        Assert.False(File.Exists(target + ".part.idm.meta.tmp"));
    }

    [Fact]
    public async Task Cli_rejects_trace_equal_to_output_before_download_starts()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 200 * 1024 });
        var (ctx, err) = NewContext();
        var target = Path.Combine(_dir, "same.bin");
        var code = await Program.RunAsync(
            ["download", server.FileUri.ToString(), "-o", target, "--quiet", "--trace", target, "--overwrite"], ctx);
        Assert.NotEqual(0, code);
        Assert.Contains("--trace", err.ToString());
        Assert.False(File.Exists(target));
    }
}
