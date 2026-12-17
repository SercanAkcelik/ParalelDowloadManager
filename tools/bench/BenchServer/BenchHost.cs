using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace BoltFetch.BenchServer;

public sealed class BenchOptions
{
    public required IReadOnlyList<ScenarioConfig> Scenarios { get; init; }
    /// <summary>Senaryo i için port = BasePort + i. 0 = rastgele boş portlar.</summary>
    public int BasePort { get; init; }
    /// <summary>0 ve BasePort 0 değilse BasePort-1; BasePort 0 ise rastgele.</summary>
    public int AdminPort { get; init; }
}

/// <summary>Bench sunucusu: senaryo başına bir Kestrel portu + yönetim portu. Yalnız 127.0.0.1.</summary>
public sealed class BenchHost : IAsyncDisposable
{
    private static readonly DateTimeOffset LastModified = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private sealed class Scenario(ScenarioConfig cfg0, int port, string sha)
    {
        public ScenarioConfig Config { get; } = cfg0;
        public int Port { get; } = port;
        public string Sha { get; } = sha;
        public string ETag { get; } = "\"" + sha[..16] + "\"";
        public StatBlock Stats { get; } = new();
        public RateLimiter? Total { get; } = cfg0.TotalBps > 0 ? new RateLimiter(cfg0.TotalBps) : null;
        public int ConnCounter;
        public int Open;
        public bool Reject => Config.MaxConcurrent > 0 && Config.MaxMode == "reject";
        public bool Limit429 => Config.MaxConcurrent > 0 && Config.MaxMode == "429";
    }

    private readonly WebApplication _app;
    private readonly byte[] _content;
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly Dictionary<int, Scenario> _byPort = [];
    private readonly Dictionary<string, Scenario> _byName = [];
    private readonly ConcurrentDictionary<string, ConnState> _connections = new();
    private readonly ConcurrentDictionary<string, StatBlock> _runs = new();
    private readonly ContentStore _store;

    public int AdminPort { get; }
    public IReadOnlyDictionary<string, int> ScenarioPorts { get; }
    internal ContentStore Content => _store;
    public static int ContentSeed => ContentStore.Seed;
    public double SingleThreadFillMBps => _store.SingleThreadFillMBps;
    public double ContentPrepareSeconds => _store.TotalFillSeconds;

    private BenchHost(BenchOptions options, ContentStore store, int[] ports, int adminPort)
    {
        _store = store;
        _content = store.Buffer;
        AdminPort = adminPort;
        var map = new Dictionary<string, int>();
        for (var i = 0; i < options.Scenarios.Count; i++)
        {
            var cfg = options.Scenarios[i];
            var sc = new Scenario(cfg, ports[i], store.Sha256BySize[cfg.Size]);
            _byPort[sc.Port] = sc;
            _byName[cfg.Name] = sc;
            map[cfg.Name] = sc.Port;
        }

        ScenarioPorts = map;

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MinResponseDataRate = null;
            k.Limits.MaxConcurrentConnections = null;
            k.Listen(IPAddress.Loopback, adminPort, lo => lo.Protocols = HttpProtocols.Http1);
            foreach (var sc in _byPort.Values)
            {
                var scenario = sc;
                k.Listen(IPAddress.Loopback, scenario.Port, lo =>
                {
                    lo.Protocols = HttpProtocols.Http1;
                    lo.Use(next => ctx => OnConnectionAsync(scenario, next, ctx));
                });
            }
        });

        _app = builder.Build();
        _app.Run(HandleAsync);
    }

    public static async Task<BenchHost> StartAsync(BenchOptions options)
    {
        if (options.Scenarios.Count == 0)
        {
            throw new ArgumentException("En az bir senaryo gerekli.", nameof(options));
        }

        var store = await Task.Run(() => new ContentStore(options.Scenarios.Select(s => s.Size)));
        var ports = new int[options.Scenarios.Count];
        int admin;
        if (options.BasePort == 0)
        {
            var picks = FreePorts(ports.Length + 1);
            Array.Copy(picks, ports, ports.Length);
            admin = options.AdminPort != 0 ? options.AdminPort : picks[^1];
        }
        else
        {
            for (var i = 0; i < ports.Length; i++)
            {
                ports[i] = options.BasePort + i;
            }

            admin = options.AdminPort != 0 ? options.AdminPort : options.BasePort - 1;
        }

        var host = new BenchHost(options, store, ports, admin);
        try
        {
            await host._app.StartAsync();
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }

        return host;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _app.StopAsync();
        }
        catch (OperationCanceledException)
        {
        }

        await _app.DisposeAsync();
    }

    private static int[] FreePorts(int count)
    {
        var listeners = new List<TcpListener>();
        try
        {
            for (var i = 0; i < count; i++)
            {
                var l = new TcpListener(IPAddress.Loopback, 0);
                l.Start();
                listeners.Add(l);
            }

            return listeners.Select(l => ((IPEndPoint)l.LocalEndpoint).Port).ToArray();
        }
        finally
        {
            foreach (var l in listeners)
            {
                l.Stop();
            }
        }
    }

    // ---- TCP bağlantı katmanı: sıra numarası, reject, bağlantı başı kurallar ----

    private async Task OnConnectionAsync(Scenario sc, ConnectionDelegate next, ConnectionContext ctx)
    {
        var index = Interlocked.Increment(ref sc.ConnCounter);
        var open = Interlocked.Increment(ref sc.Open);
        if (sc.Reject && open > sc.Config.MaxConcurrent)
        {
            Interlocked.Decrement(ref sc.Open);
            sc.Stats.Rejected();
            ctx.Abort();
            return;
        }

        var cfg = sc.Config;
        var slow = cfg.SlowEvery > 0 && cfg.SlowBps > 0 && index % cfg.SlowEvery == 0;
        var rate = slow ? cfg.SlowBps : cfg.PerConnBps;
        var state = new ConnState(ctx.ConnectionId, index)
        {
            Limiter = rate > 0 ? new RateLimiter(rate) : null,
            DropAfter = cfg.DropEvery > 0 && cfg.DropAfterBytes > 0 && index % cfg.DropEvery == 0 ? cfg.DropAfterBytes : 0,
        };
        _connections[ctx.ConnectionId] = state;
        sc.Stats.ConnectionOpened();
        try
        {
            await next(ctx);
        }
        finally
        {
            _connections.TryRemove(ctx.ConnectionId, out _);
            Interlocked.Decrement(ref sc.Open);
            sc.Stats.ConnectionClosed();
            foreach (var run in state.TakeRuns())
            {
                run.ConnectionClosed();
            }
        }
    }

    // ---- HTTP ----

    private Task HandleAsync(HttpContext ctx)
    {
        var port = ctx.Connection.LocalPort;
        if (port == AdminPort)
        {
            return HandleAdminAsync(ctx);
        }

        return _byPort.TryGetValue(port, out var sc) ? HandleScenarioAsync(ctx, sc) : Respond(ctx, 404);
    }

    private static Task Respond(HttpContext ctx, int status)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentLength = 0;
        return Task.CompletedTask;
    }

    private async Task HandleAdminAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value ?? "";
        var query = ctx.Request.Query;
        switch (path)
        {
            case "/_health":
                ctx.Response.ContentType = "text/plain";
                await ctx.Response.WriteAsync("ok");
                return;
            case "/_meta":
                await WriteJson(ctx, new
                {
                    adminPort = AdminPort,
                    scenarios = _byName.Values.OrderBy(s => s.Port).Select(s => new
                    {
                        name = s.Config.Name,
                        port = s.Port,
                        size = s.Config.Size,
                        sha256 = s.Sha,
                        rules = s.Config,
                    }),
                });
                return;
            case "/_stats":
                if (query.TryGetValue("run", out var run))
                {
                    var dict = new Dictionary<string, object?> { ["run"] = run.ToString() };
                    if (_runs.TryGetValue(run.ToString(), out var block))
                    {
                        block.Snapshot(dict);
                    }
                    else
                    {
                        new StatBlock().Snapshot(dict);
                    }

                    await WriteJson(ctx, dict);
                }
                else if (query.TryGetValue("scenario", out var name) && _byName.TryGetValue(name.ToString(), out var sc))
                {
                    var dict = new Dictionary<string, object?> { ["scenario"] = sc.Config.Name, ["port"] = sc.Port };
                    sc.Stats.Snapshot(dict);
                    await WriteJson(ctx, dict);
                }
                else
                {
                    await Respond(ctx, 404);
                }

                return;
            case "/_reset":
                if (!HttpMethods.IsPost(ctx.Request.Method))
                {
                    await Respond(ctx, 405);
                    return;
                }

                foreach (var sc in _byName.Values)
                {
                    sc.Stats.Reset();
                }

                await Respond(ctx, 204);
                return;
            default:
                await Respond(ctx, 404);
                return;
        }
    }

    private static Task WriteJson(HttpContext ctx, object value)
    {
        ctx.Response.ContentType = "application/json";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(value, ScenarioConfig.JsonOptions));
    }

    private static bool ValidRun(string run) =>
        run.Length is > 0 and <= 64 && run.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private async Task HandleScenarioAsync(HttpContext ctx, Scenario sc)
    {
        var segments = (ctx.Request.Path.Value ?? "").Split('/');
        // "", s|sign, senaryo, run, ad
        if (segments.Length != 5 || segments[0].Length != 0 || segments[4].Length == 0
            || segments[2] != sc.Config.Name || !ValidRun(segments[3])
            || (segments[1] != "s" && segments[1] != "sign"))
        {
            await Respond(ctx, 404);
            return;
        }

        var isSign = segments[1] == "sign";
        var runId = segments[3];
        var name = segments[4];
        var cfg = sc.Config;
        var signed = cfg.SignedTtlSeconds > 0;
        if (isSign && !signed)
        {
            await Respond(ctx, 404);
            return;
        }

        _connections.TryGetValue(ctx.Connection.Id, out var conn);
        var run = _runs.GetOrAdd(runId, _ => new StatBlock());
        run.RequestStart(conn);
        var inflight = sc.Stats.RequestStart(null);
        try
        {
            var status = await ServeAsync(ctx, sc, conn, isSign, runId, name, inflight);
            if (status > 0)
            {
                run.Status(status);
                sc.Stats.Status(status);
            }
        }
        finally
        {
            run.RequestEnd();
            sc.Stats.RequestEnd();
        }
    }

    private string Sign(string scenario, string run, string name, long expMs)
    {
        var mac = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{scenario}/{run}/{name}\n{expMs}"));
        return Convert.ToHexString(mac).ToLowerInvariant();
    }

    private bool SignatureValid(HttpContext ctx, string scenario, string run, string name)
    {
        var q = ctx.Request.Query;
        if (!q.TryGetValue("exp", out var expText) || !q.TryGetValue("sig", out var sigText)
            || !long.TryParse(expText, NumberStyles.None, CultureInfo.InvariantCulture, out var exp))
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Sign(scenario, run, name, exp));
        var given = Encoding.ASCII.GetBytes(sigText.ToString().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, given)
               && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() <= exp;
    }

    /// <summary>Yanıtı üretir; sayaçlara işlenecek durum kodunu döner (0 = yok, bağlantı koptu).</summary>
    private async Task<int> ServeAsync(HttpContext ctx, Scenario sc, ConnState? conn, bool isSign, string runId, string name, int inflight)
    {
        var cfg = sc.Config;
        var response = ctx.Response;

        if (conn is { DropAfter: > 0 } && Interlocked.Read(ref conn.BytesSent) >= conn.DropAfter)
        {
            AbortConnection(ctx, sc, runId);
            return 0;
        }

        if (sc.Limit429 && inflight > cfg.MaxConcurrent)
        {
            response.StatusCode = 429;
            response.Headers.RetryAfter = "1";
            response.ContentLength = 0;
            return 429;
        }

        if (cfg.LatencyMs > 0)
        {
            try
            {
                await Task.Delay(cfg.LatencyMs, ctx.RequestAborted);
            }
            catch (OperationCanceledException)
            {
                return 0;
            }
        }

        if (isSign)
        {
            var exp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (long)(cfg.SignedTtlSeconds * 1000);
            response.StatusCode = 302;
            response.Headers.Location =
                $"/s/{cfg.Name}/{runId}/{Uri.EscapeDataString(name)}?exp={exp}&sig={Sign(cfg.Name, runId, name, exp)}";
            response.ContentLength = 0;
            return 302;
        }

        var method = ctx.Request.Method;
        var head = HttpMethods.IsHead(method);
        if (!head && !HttpMethods.IsGet(method))
        {
            response.StatusCode = 405;
            response.ContentLength = 0;
            return 405;
        }

        if (cfg.SignedTtlSeconds > 0 && !SignatureValid(ctx, cfg.Name, runId, name))
        {
            response.StatusCode = 403;
            response.ContentLength = 0;
            return 403;
        }

        var size = cfg.Size;
        long start = 0, length = size;
        var status = 200;
        response.Headers.ETag = sc.ETag;
        response.Headers.LastModified = LastModified.ToString("R", CultureInfo.InvariantCulture);
        response.ContentType = "application/octet-stream";
        if (cfg.Range)
        {
            response.Headers.AcceptRanges = "bytes";
            var ifRange = ctx.Request.Headers.IfRange.ToString();
            var honor = ifRange.Length == 0 || ifRange == sc.ETag
                        || ifRange == LastModified.ToString("R", CultureInfo.InvariantCulture);
            if (honor && ctx.Request.Headers.TryGetValue("Range", out var rangeHeader))
            {
                switch (ParseRange(rangeHeader.ToString(), size, out start, out length))
                {
                    case RangeResult.Ok:
                        status = 206;
                        response.Headers.ContentRange = $"bytes {start}-{start + length - 1}/{size}";
                        break;
                    case RangeResult.Unsatisfiable:
                        response.StatusCode = 416;
                        response.Headers.ContentRange = $"bytes */{size}";
                        response.ContentLength = 0;
                        return 416;
                    default:
                        start = 0;
                        length = size;
                        break;
                }
            }
        }

        response.StatusCode = status;
        response.ContentLength = length;
        if (head)
        {
            return status;
        }

        await response.StartAsync(ctx.RequestAborted);
        await WriteBodyAsync(ctx, sc, conn, runId, start, length);
        return status;
    }

    private async Task WriteBodyAsync(HttpContext ctx, Scenario sc, ConnState? conn, string runId, long start, long length)
    {
        var run = _runs[runId];
        var ct = ctx.RequestAborted;
        var perConn = conn?.Limiter;
        var total = sc.Total;
        var minRate = new[] { perConn?.BytesPerSecond ?? 0, total?.BytesPerSecond ?? 0 }.Where(r => r > 0).DefaultIfEmpty(0).Min();
        var chunk = minRate == 0 ? 256 * 1024 : (int)Math.Clamp(minRate / 50, 1024, 64 * 1024);
        var pos = start;
        var remaining = length;
        try
        {
            while (remaining > 0)
            {
                var n = (int)Math.Min(chunk, remaining);
                var drop = false;
                if (conn is { DropAfter: > 0 })
                {
                    var allowed = conn.DropAfter - Interlocked.Read(ref conn.BytesSent);
                    if (allowed <= n)
                    {
                        n = (int)Math.Max(allowed, 0);
                        drop = n < remaining;
                    }
                }

                if (n > 0)
                {
                    var wait = TimeSpan.Zero;
                    if (perConn is not null)
                    {
                        wait = perConn.Take(n);
                    }

                    if (total is not null)
                    {
                        var w2 = total.Take(n);
                        if (w2 > wait)
                        {
                            wait = w2;
                        }
                    }

                    if (wait > TimeSpan.Zero)
                    {
                        await Task.Delay(wait, ct);
                    }

                    await ctx.Response.Body.WriteAsync(_content.AsMemory((int)pos, n), ct);
                    if (conn is not null)
                    {
                        Interlocked.Add(ref conn.BytesSent, n);
                    }

                    run.BodyWritten(n);
                    sc.Stats.BodyWritten(n);
                    pos += n;
                    remaining -= n;
                }

                if (drop)
                {
                    await ctx.Response.Body.FlushAsync(ct);
                    await Task.Delay(20, ct); // Abort'tan önce son baytların sokete yazılmasına fırsat ver.
                    AbortConnection(ctx, sc, runId);
                    return;
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or Microsoft.AspNetCore.Http.BadHttpRequestException)
        {
            // istemci bıraktı
        }
    }

    private void AbortConnection(HttpContext ctx, Scenario sc, string runId)
    {
        sc.Stats.Aborted();
        if (_runs.TryGetValue(runId, out var run))
        {
            run.Aborted();
        }

        ctx.Abort();
    }

    private enum RangeResult { Ignore, Ok, Unsatisfiable }

    private static RangeResult ParseRange(string header, long size, out long start, out long length)
    {
        start = 0;
        length = size;
        if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) || header.Contains(','))
        {
            return RangeResult.Ignore;
        }

        var spec = header[6..].Trim();
        var dash = spec.IndexOf('-');
        if (dash < 0)
        {
            return RangeResult.Ignore;
        }

        var first = spec[..dash];
        var second = spec[(dash + 1)..];
        if (first.Length == 0)
        {
            if (!long.TryParse(second, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix))
            {
                return RangeResult.Ignore;
            }

            if (suffix == 0)
            {
                return RangeResult.Unsatisfiable;
            }

            start = Math.Max(0, size - suffix);
            length = size - start;
            return RangeResult.Ok;
        }

        if (!long.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out start))
        {
            return RangeResult.Ignore;
        }

        long end;
        if (second.Length == 0)
        {
            end = size - 1;
        }
        else if (!long.TryParse(second, NumberStyles.None, CultureInfo.InvariantCulture, out end))
        {
            return RangeResult.Ignore;
        }

        if (start >= size)
        {
            return RangeResult.Unsatisfiable;
        }

        end = Math.Min(end, size - 1);
        if (end < start)
        {
            start = 0;
            return RangeResult.Ignore;
        }

        length = end - start + 1;
        return RangeResult.Ok;
    }
}
