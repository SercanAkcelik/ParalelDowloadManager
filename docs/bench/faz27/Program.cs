using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

const int MiB = 1024 * 1024;
bool useTls = args.Contains("--tls", StringComparer.Ordinal);
string root = Path.Combine(Path.GetFullPath(args[0]), "run-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    await MeasureAsync("h2", HttpVersionPreference.Http2, hold: false);
    await MeasureAsync("h1", HttpVersionPreference.Http11, hold: false);
    await MeasureAsync("h2-hold-1", HttpVersionPreference.Http2, hold: true);
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Environment.ExitCode = 1;
}
finally
{
    Directory.Delete(root, recursive: true);
}

async Task MeasureAsync(string name, HttpVersionPreference version, bool hold)
{
    const int Size = 200 * MiB;
    const int SegmentSize = Size / 8;
    string dir = Path.Combine(root, name);
    Directory.CreateDirectory(dir);
    await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
    {
        Size = Size,
        Http2 = useTls || version == HttpVersionPreference.Http2,
        BytesPerSecond = hold ? 7 * MiB : 4 * MiB,
        LargeChunks = true,
        HoldRequestsAboveConcurrency = hold ? 1 : null,
    });
    var uri = server.FileUri;
    var trace = new BenchTrace();
    bool blockConnect = false;
    int blockedConnects = 0;
    await using var manager = new DownloadManager(new DownloadManagerOptions
    {
        QueueFilePath = Path.Combine(dir, "queue.json"),
        DisableDefaultSecretProtector = true,
        HostConnectionBudget = 8,
        EngineOptionsFactory = bucket => new DownloadEngineOptions
        {
            SharedBucket = bucket,
            Trace = trace,
            ConfigureHandler = handler =>
            {
                // Test certificates are accepted only for the local mock.
                handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
                if (blockConnect)
                {
                    handler.ConnectCallback = async (_, ct) =>
                    {
                        Interlocked.Increment(ref blockedConnects);
                        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                        throw new InvalidOperationException("Expected cancellation");
                    };
                }
            },
        },
    });
    manager.Start();
    var item = manager.Add(new AddDownloadRequest
    {
        Uri = uri,
        TargetFolder = dir,
        FileName = "payload.dat",
        Connections = 8,
        HttpVersion = version,
        ExpectedHash = server.ExpectedSha256Hex,
    });
    var watch = Stopwatch.StartNew();
    if (hold)
    {
        // Pause before segment 0 can finish and before the default 15 s worker stall timer.
        await WaitAsync(i => i.PersistedBytes >= 8 * MiB);
        await manager.PauseAsync(item.Id);
        var paused = await WaitAsync(i => i.State == DownloadState.Paused);
        string part = paused.FinalPath! + ".part";
        string meta = part + ".idm.meta";
        string partHash = await HashAsync(part);
        string metaHash = await HashAsync(meta);
        PrintStats();
        var initialCloses = trace.Events.Where(e => e.Name == "close").ToArray();
        if (server.Requests.Count(IsBodyRange) != 8 ||
            initialCloses.Count(e => (long)e.Fields["persisted"]! > 0) != 1)
            throw new InvalidOperationException("Expected eight GETs and one segment with persisted bytes");
        blockConnect = true;
        int previousRequests = server.Requests.Count;
        var resumeWatch = Stopwatch.StartNew();
        bool resumePaused = manager.Resume(item.Id);
        var failed = await WaitAsync(i => i.State == DownloadState.Failed);
        bool resumeFailed = manager.Resume(item.Id);
        bool preserved = partHash == await HashAsync(part) && metaHash == await HashAsync(meta);
        Console.WriteLine($"pause/resume: Start={resumePaused} Failure={failed.ErrorCode} Seconds={resumeWatch.Elapsed.TotalSeconds:F3} " +
            $"BlockedConnects={blockedConnects} ServerRequests={server.Requests.Count - previousRequests} " +
            $"CanResume={failed.CanResume} Validator={failed.ValidatorKind} PartAndMetaIdentical={preserved} ResumeFailed={resumeFailed}");
        if (!resumePaused || failed.ErrorCode != BoltFetchErrorCode.ProbeTimeout || !preserved || resumeFailed || blockedConnects != 1)
            throw new InvalidOperationException("Unexpected pause/resume result");

        blockConnect = false;
        if (!manager.Retry(item.Id)) throw new InvalidOperationException("Retry was rejected");
        await WaitAsync(i => i.PersistedBytes > paused.PersistedBytes || i.State == DownloadState.Completed);
        var sessions = trace.Events.Where(e => e.Name == "transfer_start").ToArray();
        Console.WriteLine($"retry: sessionStarts={sessions.Length} resumed={sessions.Last().Fields["resumed"]} " +
            $"serverRanges={string.Join(',', server.Requests.Skip(previousRequests).Select(r => r.GetHeader("Range")).Where(r => r is not null))}");
        if (sessions.Last().Fields["resumed"] is not true) throw new InvalidOperationException("Retry did not resume");
        await manager.PauseAsync(item.Id);
        await WaitAsync(i => i.State == DownloadState.Paused);

        server.Options.AcceptRanges = false;
        int rangeLostStart = server.Requests.Count;
        if (!manager.Resume(item.Id)) throw new InvalidOperationException("Resume after loss of Range was rejected");
        var restarted = await WaitAsync(i =>
            i.State == DownloadState.Downloading && i.CanResume == false &&
            server.Requests.Skip(rangeLostStart).Any(r => r.Method == "GET" && r.GetHeader("Range") is null));
        var restart = trace.Events.Last(e => e.Name == "transfer_start");
        Console.WriteLine($"range-lost: resumed={restart.Fields["resumed"]} rangeMode={restart.Fields["range_mode"]} " +
            $"CanResume={restarted.CanResume} RestartedFromScratch={restarted.RestartedFromScratch} MetaExists={File.Exists(meta)}");
        if (restart.Fields["resumed"] is not false || restart.Fields["range_mode"] is not false || File.Exists(meta))
            throw new InvalidOperationException("Expected sequential restart without the old journal");
        await manager.PauseAsync(item.Id, allowProgressLoss: true);
        return;
    }

    await WaitAsync(i => i.State == DownloadState.Completed);
    PrintStats();
    var closed = trace.Events.Where(e => e.Name == "close").ToArray();
    int expectedConnections = version == HttpVersionPreference.Http2 ? 1 : 8;
    var bodyRequests = server.Requests.Where(IsBodyRange).ToArray();
    if (bodyRequests.Length != 8 || bodyRequests.Select(r => r.ConnectionId).Distinct().Count() != expectedConnections ||
        bodyRequests.Select(r => r.Protocol).Distinct().Single() != (expectedConnections == 1 ? "HTTP/2" : "HTTP/1.1") ||
        Enumerable.Range(0, 8).Any(s => closed.Where(e => e.Segment == s).Sum(e => (long)e.Fields["persisted"]!) != SegmentSize) ||
        await HashAsync(manager.Get(item.Id)!.FinalPath!) != server.ExpectedSha256Hex)
        throw new InvalidOperationException("Unexpected connection count, per-segment bytes, protocol or final hash");

    void PrintStats()
    {
        Console.WriteLine($"{name}: scheme={uri.Scheme} size={Size} limitPerResponse={server.Options.BytesPerSecond} elapsed={watch.Elapsed.TotalSeconds:F3}s " +
            $"bodyTcp={server.Requests.Where(IsBodyRange).Select(r => r.ConnectionId).Distinct().Count()} " +
            $"allTcp={server.Requests.Select(r => r.ConnectionId).Distinct().Count()} peakServed={server.PeakConcurrentServed}");
        foreach (var request in server.Requests)
            Console.WriteLine($"  server {request.Protocol} {request.ConnectionId} {request.Method} {request.GetHeader("Range") ?? "-"}");
        var events = trace.Events.ToArray();
        var session = events.First(e => e.Name == "transfer_start");
        Console.WriteLine($"  initial={session.Fields["connections"]} ceiling={session.Fields["ceiling"]} segments={session.Fields["segments"]}");
        for (int segment = 0; segment < 8; segment++)
        {
            var matching = events.Where(e => e.Segment == segment).ToArray();
            var connect = matching.First(e => e.Name == "connect");
            var firstByte = matching.FirstOrDefault(e => e.Name == "first_byte");
            var millis = firstByte is null ? "-" : $"{firstByte.Millis - session.Millis:F1}";
            long persisted = matching.Where(e => e.Name == "close").Sum(e => (long)e.Fields["persisted"]!);
            Console.WriteLine($"  segment {segment} worker={connect.Worker} start={segment * SegmentSize} connectMs={connect.Millis - session.Millis:F1} firstByteMs={millis} persisted={persisted}");
        }
    }

    async Task<DownloadItem> WaitAsync(Func<DownloadItem, bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (true)
        {
            var state = manager.Get(item.Id)!;
            if (done(state)) return state;
            if (state.State == DownloadState.Failed)
                throw new InvalidOperationException($"Download failed: {state.ErrorCode}: {state.ErrorMessage}");
            await Task.Delay(25, timeout.Token);
        }
    }
}

static bool IsBodyRange(RecordedRequest request) => request.Method == "GET" && request.GetHeader("Range") is { } range && range != "bytes=0-0";

static async Task<string> HashAsync(string path)
{
    await using var stream = File.OpenRead(path);
    return Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
}

sealed record BenchEvent(string Name, int Worker, int Segment, double Millis, Dictionary<string, object?> Fields);

sealed class BenchTrace : IDownloadTrace
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    public ConcurrentQueue<BenchEvent> Events { get; } = new();

    public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
    {
        if (ev is "transfer_start" or "connect" or "first_byte" or "close")
            Events.Enqueue(new(ev, worker, segment, _watch.Elapsed.TotalMilliseconds, fields.ToArray().ToDictionary(f => f.Name, f => f.Value)));
    }
}
