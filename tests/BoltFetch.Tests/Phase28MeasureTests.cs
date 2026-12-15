using System.Globalization;
using System.Text;
using System.Text.Json;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;
using Xunit.Abstractions;

namespace BoltFetch.Tests;

[Collection("Queue")]
public sealed class Phase28MeasureTests(ITestOutputHelper output)
{
    private static readonly TimeSpan ObservationWindow = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Measure_requests_during_the_first_fifteen_seconds_after_resume()
    {
        const int connections = 8;
        const int size = 16 * 1024 * 1024;
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = size,
            AcceptRanges = true,
            MinRequestInterval = TimeSpan.FromSeconds(10),
            RetryAfter = "10",
            RateLimitResponseDelay = TimeSpan.FromMilliseconds(200),
            BytesPerSecond = 256 * 1024,
        });

        var directory = Directory.CreateTempSubdirectory("BoltFetch-phase28-");
        try
        {
            using var buffer = new MemoryStream();
            var trace = new JsonlDownloadTrace(buffer, leaveOpen: true);
            int pausedRequests, pausedRateLimits, resumedRequests, resumedRateLimits;
            await using (trace)
            {
                var measurement = new MeasurementTrace(trace);
                await using var manager = new DownloadManager(new DownloadManagerOptions
                {
                    QueueFilePath = Path.Combine(directory.FullName, "queue.json"),
                    DisableDefaultSecretProtector = true,
                    MaxConcurrentDownloads = 1,
                    HostConnectionBudget = connections,
                    EngineOptionsFactory = bucket => new DownloadEngineOptions
                    {
                        SharedBucket = bucket,
                        Trace = measurement,
                        MinSplitBytes = size / connections,
                        ConnectionCostFactor = 0,
                        ProgressInterval = TimeSpan.FromMilliseconds(50),
                        SnapshotInterval = TimeSpan.FromMilliseconds(100),
                    },
                });

                var item = manager.Add(new AddDownloadRequest
                {
                    Uri = server.FileUri,
                    TargetFolder = directory.FullName,
                    FileName = "measure.bin",
                    Connections = connections,
                    StartImmediately = true,
                    HttpVersion = HttpVersionPreference.Http11,
                });
                manager.Start();

                using var setupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await measurement.LimitReached.Task.WaitAsync(setupTimeout.Token);
                while (manager.Get(item.Id)!.PersistedBytes == 0)
                {
                    await Task.Delay(20, setupTimeout.Token);
                }

                Assert.Equal(PauseResult.Paused, await manager.PauseAsync(item.Id).WaitAsync(setupTimeout.Token));
                var paused = manager.Get(item.Id)!;
                Assert.Equal(DownloadState.Paused, paused.State);
                Assert.True(paused.PersistedBytes > 0);
                pausedRequests = server.Requests.Count;
                pausedRateLimits = server.RateLimitedAt.Count;
                output.WriteLine($"Pause: persisted={paused.PersistedBytes}, mock_requests={pausedRequests}, mock_429={pausedRateLimits}");

                trace.Write("measure_resume", -1, -1, 0);
                Assert.True(manager.Resume(item.Id));
                await Task.Delay(ObservationWindow);
                resumedRequests = server.Requests.Count - pausedRequests;
                resumedRateLimits = server.RateLimitedAt.Count - pausedRateLimits;
            }

            Assert.Null(trace.Warning);
            var events = ParseEvents(buffer);
            Report(events, pausedRateLimits, resumedRequests, resumedRateLimits);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private void Report(JsonElement[] events, int pausedRateLimits, int resumedRequests, int resumedRateLimits)
    {
        var resume = Assert.Single(events, e => Kind(e) == "measure_resume");
        var resumeMs = Time(resume);
        var before = events.Where(e => Time(e) < resumeMs).ToArray();
        var after = events.Where(e => Time(e) >= resumeMs).ToArray();
        var starts = events.Where(e => Kind(e) == "transfer_start").ToArray();
        Assert.Equal(2, starts.Length);
        Assert.Equal(8, starts[0].GetProperty("connections").GetInt32());
        Assert.True(starts[0].GetProperty("range_mode").GetBoolean());
        Assert.False(starts[0].GetProperty("resumed").GetBoolean());
        Assert.True(starts[1].GetProperty("resumed").GetBoolean());

        var reductions = before.Where(e => Kind(e) == "concurrency" && e.GetProperty("dir").GetString() == "down").ToArray();
        Assert.Contains(reductions, e => e.GetProperty("limit").GetInt32() == 1 && e.GetProperty("signal").GetString() == "rate_limit");
        Assert.True(pausedRateLimits >= 2);
        var lastRetry = before.Last(e => Kind(e) == "retry_wait" && e.GetProperty("reason").GetString() == "rate_limit");
        var retryMs = lastRetry.GetProperty("retry_after_ms").GetDouble();
        Assert.Equal(10_000, retryMs);
        Assert.InRange(resumeMs - Time(lastRetry), 0, retryMs);
        output.WriteLine(FormattableString.Invariant(
            $"Before resume: initial={starts[0].GetProperty("connections")}, lowest_limit={reductions.Min(e => e.GetProperty("limit").GetInt32())}, last_429_wait_t={Time(lastRetry) - resumeMs:F3}ms, retry_after={retryMs}ms"));

        var responses = after.Where(e => Kind(e) == "response").ToDictionary(RequestKey);
        var requests = after.Where(e => Kind(e) == "request" && Time(e) - resumeMs < ObservationWindow.TotalMilliseconds).ToArray();
        var rateLimits = 0;
        var probeRequests = 0;
        output.WriteLine("t_ms | method | Range | phase | status");
        foreach (var request in requests)
        {
            var phase = request.GetProperty("phase").GetString();
            var rangeStart = request.GetProperty("range_start");
            var range = rangeStart.ValueKind == JsonValueKind.Null ? "-" : $"bytes={rangeStart}-{request.GetProperty("range_end")}";
            int? status = responses.TryGetValue(RequestKey(request), out var response) ? response.GetProperty("status").GetInt32() : null;
            rateLimits += status == 429 ? 1 : 0;
            probeRequests += phase is "probe" or "reprobe" ? 1 : 0;
            output.WriteLine(FormattableString.Invariant(
                $"{Time(request) - resumeMs:F3} | {request.GetProperty("method")} | {range} | {phase} | {status?.ToString(CultureInfo.InvariantCulture) ?? "no response"}"));
        }

        output.WriteLine($"Resume: initial={starts[1].GetProperty("connections")}, requests={requests.Length}, probe={probeRequests}, 429={rateLimits}, mock_requests={resumedRequests}, mock_429={resumedRateLimits}");
        var retryDelays = after.Where(e => Kind(e) == "retry_wait" && e.GetProperty("reason").GetString() == "rate_limit")
            .Select(e => e.GetProperty("delay_ms").GetInt32()).Order();
        output.WriteLine($"Resume rate-limit delays (ms): {string.Join(",", retryDelays)}");
        // Faz 28.2 sonrası: devam öğrenilmiş sınırla başlar ve Retry-After kalanını bekler; ilk 15 sn'de 8'li 429 patlaması yok.
        var learned = Assert.Single(after, e => Kind(e) == "host_memory");
        Assert.True(learned.GetProperty("limit").GetInt32() < 8);
        Assert.Equal(resumedRequests, requests.Length);
        Assert.Equal(resumedRateLimits, rateLimits);
        Assert.Equal(0, rateLimits);
    }

    private static JsonElement[] ParseEvents(MemoryStream buffer) =>
        Encoding.UTF8.GetString(buffer.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.Clone();
        }).ToArray();

    private static string? Kind(JsonElement e) => e.GetProperty("ev").GetString();

    private static double Time(JsonElement e) => e.GetProperty("t").GetDouble();

    private static (int Attempt, int Hop) RequestKey(JsonElement e) =>
        (e.GetProperty("attempt").GetInt32(), e.GetProperty("hop").GetInt32());

    private sealed class MeasurementTrace(JsonlDownloadTrace trace) : IDownloadTrace
    {
        public TaskCompletionSource LimitReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
        {
            trace.Write(ev, worker, segment, attempt, fields);
            if (ev == "concurrency")
            {
                foreach (var field in fields)
                {
                    if (field is { Name: "limit", Value: 1 })
                    {
                        LimitReached.TrySetResult();
                    }
                }
            }
        }
    }
}
