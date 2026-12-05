using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BoltFetch.BenchServer;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests.Bench;

public sealed class BenchServerTests
{
    private const int Size = 200_000;

    private static ScenarioConfig Cfg(string name, Action<ScenarioConfig>? configure = null)
    {
        var c = new ScenarioConfig { Name = name, Size = Size };
        configure?.Invoke(c);
        return c;
    }

    private static Task<BenchHost> Start(params ScenarioConfig[] scenarios) =>
        BenchHost.StartAsync(new BenchOptions { Scenarios = scenarios });

    private static HttpClient Client(bool redirect = true) => new(new SocketsHttpHandler { AllowAutoRedirect = redirect })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static string Url(BenchHost host, string scenario, string run, string file = "f.bin") =>
        $"http://127.0.0.1:{host.ScenarioPorts[scenario]}/s/{scenario}/{run}/{file}";

    private static async Task<JsonElement> Stats(BenchHost host, string query)
    {
        using var http = Client();
        return await http.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{host.AdminPort}/_stats?{query}");
    }

    /// <summary>Ham TCP istemcisi: bağlantı sırasını ve kesmeyi kontrol etmek için.</summary>
    private sealed class Raw : IDisposable
    {
        private readonly TcpClient _tcp = new();
        private NetworkStream _stream = null!;

        public static async Task<Raw> Connect(int port)
        {
            var r = new Raw();
            await r._tcp.ConnectAsync(IPAddress.Loopback, port);
            r._stream = r._tcp.GetStream();
            r._stream.ReadTimeout = 5000;
            return r;
        }

        /// <summary>GET gönderir; (durum satırı, okunan gövde baytı, süre) döner. EOF/reset gövdeyi keser.</summary>
        public async Task<(string Status, long Body, TimeSpan Elapsed)> Get(string path)
        {
            var sw = Stopwatch.StartNew();
            var request = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: x\r\n\r\n");
            try
            {
                await _stream.WriteAsync(request);
            }
            catch (IOException)
            {
                return ("closed", 0, sw.Elapsed);
            }

            var buf = new byte[64 * 1024];
            var head = new MemoryStream();
            long contentLength = -1;
            long body = 0;
            var headerEnd = -1;
            string status = "";
            try
            {
                while (true)
                {
                    var n = await _stream.ReadAsync(buf);
                    if (n == 0)
                    {
                        return (status.Length == 0 ? "closed" : status, body, sw.Elapsed);
                    }

                    if (headerEnd < 0)
                    {
                        head.Write(buf, 0, n);
                        var text = Encoding.ASCII.GetString(head.GetBuffer(), 0, (int)head.Length);
                        var idx = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (idx < 0)
                        {
                            continue;
                        }

                        headerEnd = idx + 4;
                        status = text[..text.IndexOf("\r\n", StringComparison.Ordinal)];
                        foreach (var line in text[..idx].Split("\r\n"))
                        {
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            {
                                contentLength = long.Parse(line[15..].Trim());
                            }
                        }

                        body = head.Length - headerEnd;
                    }
                    else
                    {
                        body += n;
                    }

                    if (contentLength >= 0 && body >= contentLength)
                    {
                        return (status, body, sw.Elapsed);
                    }
                }
            }
            catch (IOException)
            {
                return (status.Length == 0 ? "closed" : status, body, sw.Elapsed);
            }
        }

        public void Dispose() => _tcp.Dispose();
    }

    [Fact]
    public async Task Range_206_content_matches_deterministic_and_headers_present()
    {
        await using var host = await Start(Cfg("a"));
        using var http = Client();
        var expected = DeterministicContent.Create(BenchHost.ContentSeed, Size);

        var req = new HttpRequestMessage(HttpMethod.Get, Url(host, "a", "r1"));
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1000, 4999);
        using var resp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.PartialContent, resp.StatusCode);
        Assert.Equal("bytes 1000-4999/200000", resp.Content.Headers.ContentRange!.ToString().Replace("bytes ", "bytes "));
        Assert.Equal(expected.AsSpan(1000, 4000).ToArray(), await resp.Content.ReadAsByteArrayAsync());
        Assert.Contains("bytes", resp.Headers.AcceptRanges);
        Assert.NotNull(resp.Headers.ETag);
        Assert.NotNull(resp.Content.Headers.LastModified);

        var suffix = new HttpRequestMessage(HttpMethod.Get, Url(host, "a", "r1"));
        suffix.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(null, 100);
        using var sResp = await http.SendAsync(suffix);
        Assert.Equal(expected.AsSpan(Size - 100).ToArray(), await sResp.Content.ReadAsByteArrayAsync());

        var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, Url(host, "a", "r1")));
        Assert.Equal(Size, head.Content.Headers.ContentLength);
    }

    [Fact]
    public async Task Meta_sha256_matches_full_download()
    {
        await using var host = await Start(Cfg("a"));
        using var http = Client();
        var meta = await http.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{host.AdminPort}/_meta");
        var entry = meta.GetProperty("scenarios").EnumerateArray().Single();
        Assert.Equal(host.ScenarioPorts["a"], entry.GetProperty("port").GetInt32());
        var expected = Convert.ToHexString(DeterministicContent.Sha256(BenchHost.ContentSeed, Size)).ToLowerInvariant();
        Assert.Equal(expected, entry.GetProperty("sha256").GetString());

        var body = await http.GetByteArrayAsync(Url(host, "a", "r1"));
        Assert.Equal(expected, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(body)).ToLowerInvariant());
        Assert.Equal("ok", await http.GetStringAsync($"http://127.0.0.1:{host.AdminPort}/_health"));
    }

    [Fact]
    public async Task Norange_ignores_range_and_has_no_accept_ranges()
    {
        await using var host = await Start(Cfg("n", c => c.Range = false));
        using var http = Client();
        var req = new HttpRequestMessage(HttpMethod.Get, Url(host, "n", "r1"));
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(10, 19);
        using var resp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Empty(resp.Headers.AcceptRanges);
        Assert.Equal(Size, (await resp.Content.ReadAsByteArrayAsync()).Length);
    }

    [Fact]
    public async Task Wrong_scenario_name_on_port_is_404()
    {
        await using var host = await Start(Cfg("a"), Cfg("b"));
        using var http = Client();
        var url = $"http://127.0.0.1:{host.ScenarioPorts["a"]}/s/b/r1/f.bin";
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Max_in_flight_429_with_retry_after()
    {
        await using var host = await Start(Cfg("m", c => { c.MaxConcurrent = 2; c.MaxMode = "429"; c.LatencyMs = 600; }));
        using var http = Client();
        var tasks = Enumerable.Range(0, 4).Select(_ => http.GetAsync(Url(host, "m", "r1"))).ToArray();
        var responses = await Task.WhenAll(tasks);
        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var rejected = responses.Where(r => r.StatusCode == HttpStatusCode.TooManyRequests).ToArray();
        Assert.Equal(2, rejected.Length);
        Assert.All(rejected, r => Assert.Equal(TimeSpan.FromSeconds(1), r.Headers.RetryAfter!.Delta));

        var stats = await Stats(host, "run=r1");
        Assert.Equal(2, stats.GetProperty("status").GetProperty("429").GetInt64());
        Assert.Equal(2, stats.GetProperty("status").GetProperty("200").GetInt64());
    }

    [Fact]
    public async Task Max_open_tcp_reject_closes_extra_connection_before_http()
    {
        await using var host = await Start(Cfg("r", c => { c.MaxConcurrent = 2; c.MaxMode = "reject"; }));
        var port = host.ScenarioPorts["r"];
        using var c1 = await Raw.Connect(port);
        using var c2 = await Raw.Connect(port);
        Assert.StartsWith("HTTP/1.1 200", (await c1.Get("/s/r/r1/f")).Status);
        Assert.StartsWith("HTTP/1.1 200", (await c2.Get("/s/r/r1/f")).Status);

        using var c3 = await Raw.Connect(port);
        var third = await c3.Get("/s/r/r1/f");
        Assert.Equal("closed", third.Status);

        var scenario = await Stats(host, "scenario=r");
        Assert.Equal(1, scenario.GetProperty("rejectedConnections").GetInt64());
        Assert.Equal(2, scenario.GetProperty("maxOpenConnections").GetInt64());
        Assert.Equal(2, scenario.GetProperty("requests").GetInt64());

        // Bir bağlantı kapanınca yer açılır.
        c1.Dispose();
        var ok = false;
        for (var i = 0; i < 30 && !ok; i++)
        {
            await Task.Delay(50);
            using var c4 = await Raw.Connect(port);
            ok = (await c4.Get("/s/r/r1/f")).Status.StartsWith("HTTP/1.1 200", StringComparison.Ordinal);
        }

        Assert.True(ok);
    }

    [Fact]
    public async Task Every_kth_connection_is_slow()
    {
        await using var host = await Start(Cfg("s", c => { c.SlowEvery = 2; c.SlowBps = 200_000; c.Size = 100_000; }));
        var port = host.ScenarioPorts["s"];
        using var c1 = await Raw.Connect(port);
        var first = await c1.Get("/s/s/r1/f");
        using var c2 = await Raw.Connect(port);
        var second = await c2.Get("/s/s/r1/f");
        using var c3 = await Raw.Connect(port);
        var third = await c3.Get("/s/s/r1/f");

        Assert.Equal(100_000, first.Body);
        Assert.Equal(100_000, second.Body);
        Assert.True(first.Elapsed < TimeSpan.FromMilliseconds(300), first.Elapsed.ToString());
        Assert.True(second.Elapsed > TimeSpan.FromMilliseconds(350), second.Elapsed.ToString());
        Assert.True(third.Elapsed < TimeSpan.FromMilliseconds(300), third.Elapsed.ToString());
    }

    [Fact]
    public async Task Every_kth_connection_is_cut_after_n_bytes()
    {
        await using var host = await Start(Cfg("d", c => { c.DropEvery = 2; c.DropAfterBytes = 50_000; }));
        var port = host.ScenarioPorts["d"];
        using var c1 = await Raw.Connect(port);
        var first = await c1.Get("/s/d/r1/f");
        using var c2 = await Raw.Connect(port);
        var second = await c2.Get("/s/d/r1/f");

        Assert.Equal(Size, first.Body);
        Assert.Equal(50_000, second.Body);

        var stats = await Stats(host, "run=r1");
        Assert.Equal(1, stats.GetProperty("abortedConnections").GetInt64());
        Assert.Equal(2, stats.GetProperty("connections").GetInt64());
    }

    [Fact]
    public async Task Drop_counts_bytes_across_requests_on_same_connection()
    {
        await using var host = await Start(Cfg("d", c => { c.DropEvery = 1; c.DropAfterBytes = 300_000; }));
        using var c1 = await Raw.Connect(host.ScenarioPorts["d"]);
        var first = await c1.Get("/s/d/r1/f");
        var second = await c1.Get("/s/d/r1/f");
        Assert.Equal(Size, first.Body);
        Assert.Equal(100_000, second.Body);
    }

    [Fact]
    public async Task Signed_redirect_flow_expiry_and_bad_signature()
    {
        await using var host = await Start(Cfg("g", c => c.SignedTtlSeconds = 1));
        using var http = Client(redirect: false);
        var port = host.ScenarioPorts["g"];

        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(Url(host, "g", "r1"))).StatusCode);

        var sign = await http.GetAsync($"http://127.0.0.1:{port}/sign/g/r1/f.bin");
        Assert.Equal(HttpStatusCode.Found, sign.StatusCode);
        var location = new Uri(new Uri($"http://127.0.0.1:{port}"), sign.Headers.Location!);
        Assert.StartsWith("/s/g/r1/f.bin?exp=", location.PathAndQuery);

        var ok = await http.GetAsync(location);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(Size, (await ok.Content.ReadAsByteArrayAsync()).Length);

        var tampered = location.ToString()[..^1] + (location.ToString()[^1] == '0' ? '1' : '0');
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(tampered)).StatusCode);

        await Task.Delay(1200);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(location)).StatusCode);

        var stats = await Stats(host, "run=r1");
        var status = stats.GetProperty("status");
        Assert.Equal(1, status.GetProperty("302").GetInt64());
        Assert.Equal(3, status.GetProperty("403").GetInt64());
    }

    [Fact]
    public async Task Counters_track_requests_connections_bytes_and_times_and_reset()
    {
        await using var host = await Start(Cfg("c"));
        var port = host.ScenarioPorts["c"];
        using var c1 = await Raw.Connect(port);
        await c1.Get("/s/c/runA/f");
        await c1.Get("/s/c/runA/f");
        using var c2 = await Raw.Connect(port);
        await c2.Get("/s/c/runA/f");
        await c2.Get("/s/c/runB/f");

        var a = await Stats(host, "run=runA");
        Assert.Equal(3, a.GetProperty("requests").GetInt64());
        Assert.Equal(2, a.GetProperty("connections").GetInt64());
        Assert.Equal(3L * Size, a.GetProperty("bytesSent").GetInt64());
        Assert.Equal(2, a.GetProperty("maxOpenConnections").GetInt64());
        var first = a.GetProperty("firstRequestMs").GetInt64();
        var firstBody = a.GetProperty("firstBodyByteMs").GetInt64();
        var last = a.GetProperty("lastBodyByteMs").GetInt64();
        Assert.True(first > 1_700_000_000_000L);
        Assert.True(first <= firstBody && firstBody <= last);

        var b = await Stats(host, "run=runB");
        Assert.Equal(1, b.GetProperty("requests").GetInt64());
        Assert.Equal(1, b.GetProperty("connections").GetInt64());

        var sc = await Stats(host, "scenario=c");
        Assert.Equal(4, sc.GetProperty("requests").GetInt64());
        Assert.Equal(2, sc.GetProperty("connections").GetInt64());
        Assert.Equal(4L * Size, sc.GetProperty("bytesSent").GetInt64());

        using var http = Client();
        var reset = await http.PostAsync($"http://127.0.0.1:{host.AdminPort}/_reset", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        sc = await Stats(host, "scenario=c");
        Assert.Equal(0, sc.GetProperty("requests").GetInt64());
        Assert.Equal(0, sc.GetProperty("bytesSent").GetInt64());
    }

    [Fact]
    public async Task Per_connection_rate_limit_is_applied()
    {
        await using var host = await Start(Cfg("p", c => { c.PerConnBps = 300_000; c.Size = 150_000; }));
        using var c1 = await Raw.Connect(host.ScenarioPorts["p"]);
        var r = await c1.Get("/s/p/r1/f");
        Assert.Equal(150_000, r.Body);
        Assert.True(r.Elapsed > TimeSpan.FromMilliseconds(300), r.Elapsed.ToString());
        Assert.True(r.Elapsed < TimeSpan.FromSeconds(2), r.Elapsed.ToString());
    }

    [Fact]
    public async Task Total_rate_limit_is_shared_between_connections()
    {
        await using var host = await Start(Cfg("t", c => { c.TotalBps = 400_000; c.Size = 150_000; }));
        var port = host.ScenarioPorts["t"];
        using var c1 = await Raw.Connect(port);
        using var c2 = await Raw.Connect(port);
        var sw = Stopwatch.StartNew();
        var results = await Task.WhenAll(c1.Get("/s/t/r1/f"), c2.Get("/s/t/r1/f"));
        sw.Stop();
        Assert.All(results, r => Assert.Equal(150_000, r.Body));
        // 300 KB / 400 KB/s = 0.75 sn; 50 ms burst kredisi payıyla alt sınır ~0.65 sn.
        Assert.True(sw.Elapsed > TimeSpan.FromMilliseconds(550), sw.Elapsed.ToString());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), sw.Elapsed.ToString());
    }

    [Fact]
    public async Task Latency_delays_response_headers()
    {
        await using var host = await Start(Cfg("l", c => c.LatencyMs = 250));
        using var http = Client();
        var sw = Stopwatch.StartNew();
        using var resp = await http.GetAsync(Url(host, "l", "r1"), HttpCompletionOption.ResponseHeadersRead);
        Assert.True(sw.Elapsed > TimeSpan.FromMilliseconds(200), sw.Elapsed.ToString());
    }
}
