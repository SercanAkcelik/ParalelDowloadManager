using System.Net;
using System.Security.Cryptography;
using BoltFetch.Cli.Commands;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 7: proxy modları (System/None/Manual), yerel test proxy'si ve kimlik bilgisi sızıntısı.</summary>
public sealed class ProxyTests : IDisposable
{
    private const string User = "proxyuser";
    private const string Secret = "s3cretPass-9f2";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public ProxyTests() => Directory.CreateDirectory(_dir);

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

    private static DownloadEngineOptions Opts() => new()
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(40),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
        ConfigureHandler = static handler =>
            handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => true, // yalnız test: self-signed
    };

    private DownloadRequest Req(MockDownloadServer server, ProxySettings? proxy, int connections = 2, HttpVersionPreference http = HttpVersionPreference.Http11) => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        OutputPath = Out(),
        HttpVersion = http,
        Proxy = proxy ?? ProxySettings.System,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    // ---- Handler yapılandırması (sistem proxy'sine dokunmadan) ----

    [Fact]
    public void Default_is_system_proxy_and_unchanged_handler_behavior()
    {
        var request = new DownloadRequest { Uri = new Uri("http://example.test/f") };
        Assert.Equal(ProxyMode.System, request.Proxy.Mode);

        using var handler = ConnectionFactory.CreateHandler(request);

        Assert.True(handler.UseProxy);
        Assert.Null(handler.Proxy); // HttpClient.DefaultProxy (sistem/ortam) kullanılır
    }

    [Fact]
    public void None_mode_disables_proxy_use_entirely()
    {
        var request = new DownloadRequest { Uri = new Uri("http://example.test/f"), Proxy = ProxySettings.None };

        using var handler = ConnectionFactory.CreateHandler(request);

        Assert.False(handler.UseProxy); // sistem proxy'si yok sayılır
        Assert.Null(handler.Proxy);
    }

    [Fact]
    public void Manual_mode_routes_every_destination_including_loopback_to_the_proxy()
    {
        var proxy = ProxySettings.Manual(new Uri("http://proxy.test:3128"), User, Secret);
        var request = new DownloadRequest { Uri = new Uri("http://example.test/f"), Proxy = proxy };

        using var handler = ConnectionFactory.CreateHandler(request);

        Assert.True(handler.UseProxy);
        Assert.NotNull(handler.Proxy);
        Assert.Equal(new Uri("http://proxy.test:3128/"), handler.Proxy.GetProxy(new Uri("http://127.0.0.1:9/x")));
        Assert.False(handler.Proxy.IsBypassed(new Uri("http://127.0.0.1:9/x")));
        var credential = handler.Proxy.Credentials!.GetCredential(new Uri("http://proxy.test:3128"), "Basic");
        Assert.Equal(User, credential!.UserName);
        Assert.Equal(Secret, credential.Password);
    }

    [Fact]
    public void Credentials_in_url_are_moved_out_of_the_address_and_never_printed()
    {
        var proxy = ProxySettings.Manual(new Uri($"http://{User}:{Secret}@proxy.test:3128"));

        Assert.True(proxy.HasCredentials);
        Assert.Equal(string.Empty, proxy.Address!.UserInfo);
        Assert.DoesNotContain(Secret, proxy.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(User, proxy.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, proxy.Address.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, new DownloadRequest { Uri = new Uri("http://a.test/"), Proxy = proxy }.Proxy.ToString(), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => ProxySettings.Manual(new Uri("ftp://proxy.test")));
    }

    // ---- Uçtan uca: yerel test proxy'si ----

    [Fact]
    public async Task Manual_mode_sends_requests_through_the_proxy()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 * 1024 });
        await using var proxy = TestHttpProxy.Start();

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, ProxySettings.Manual(proxy.Address)));

        Assert.True(proxy.ForwardedRequests >= 1, $"proxy {proxy.ForwardedRequests} istek gördü");
        Assert.Contains(proxy.RequestLines, l => l.StartsWith("HEAD ", StringComparison.Ordinal)); // probe de proxy'den geçti
        Assert.All(proxy.RequestLines, l => Assert.Matches(@"^(GET|HEAD) http://127\.0\.0\.1:\d+/file HTTP/1\.1$", l));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        Assert.Empty(proxy.AuthorizationHeaders);
    }

    [Fact]
    public async Task ProbeAsync_also_uses_the_manual_proxy()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 100_000 });
        await using var proxy = TestHttpProxy.Start();

        var preview = await new DownloadEngine(Opts()).ProbeAsync(Req(server, ProxySettings.Manual(proxy.Address)));

        Assert.Equal(100_000, preview.TotalBytes);
        Assert.True(proxy.ForwardedRequests >= 1);
    }

    [Fact]
    public async Task Manual_mode_with_credentials_answers_407_and_keeps_secrets_out_of_journal()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 16L * 1024 * 1024,
            BytesPerSecond = 2 * 1024 * 1024,
        });
        await using var proxy = TestHttpProxy.Start($"{User}:{Secret}");
        var request = Req(server, ProxySettings.Manual(proxy.Address, User, Secret), connections: 2);
        var progress = new RecordingProgress();
        using var cts = new CancellationTokenSource();

        var task = new DownloadEngine(Opts()).DownloadAsync(request, progress, cts.Token);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (progress.Persisted < 1024 * 1024 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);

        Assert.True(proxy.ForwardedRequests >= 1); // 407'den sonra kimlik bilgisiyle geçti
        Assert.NotEmpty(proxy.AuthorizationHeaders);
        var metaPath = Out() + ResumeJournal.MetaSuffix;
        Assert.True(File.Exists(metaPath), "iptal sonrası journal kalmalı");
        foreach (var file in Directory.GetFiles(_dir))
        {
            if (file.EndsWith(".part", StringComparison.Ordinal))
            {
                continue; // veri dosyası
            }

            var text = await File.ReadAllTextAsync(file);
            Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
            Assert.DoesNotContain(User, text, StringComparison.Ordinal);
            Assert.DoesNotContain("Proxy", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Proxy_failure_message_does_not_leak_credentials()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 10_000 });
        // 127.0.0.1:1 dinlenmiyor: bağlantı reddedilir.
        var proxy = ProxySettings.Manual(new Uri($"http://{User}:{Secret}@127.0.0.1:1"));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server, proxy)));

        Assert.DoesNotContain(Secret, ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Connect_tunnel_works_for_https_targets()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Http2 = true, Size = 500_000 });
        await using var proxy = TestHttpProxy.Start();

        var result = await new DownloadEngine(Opts()).DownloadAsync(
            Req(server, ProxySettings.Manual(proxy.Address), http: HttpVersionPreference.Http2));

        Assert.Contains(proxy.RequestLines, l => l.StartsWith("CONNECT 127.0.0.1:", StringComparison.Ordinal));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    // ---- CLI ayrıştırma ----

    [Theory]
    [InlineData("none", ProxyMode.None)]
    [InlineData("NONE", ProxyMode.None)]
    [InlineData("http://proxy.test:8080", ProxyMode.Manual)]
    [InlineData("https://proxy.test", ProxyMode.Manual)]
    public void Cli_proxy_value_parses(string text, ProxyMode expected)
    {
        Assert.True(NetworkOptions.TryParseProxy(text, out var proxy, out var error));
        Assert.Null(error);
        Assert.Equal(expected, proxy.Mode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("proxy.test:8080")]
    [InlineData("socks5://proxy.test:1080")]
    public void Cli_proxy_value_rejects_garbage_without_echoing_it(string text)
    {
        Assert.False(NetworkOptions.TryParseProxy(text, out _, out var error));
        Assert.NotNull(error);
    }

    private sealed class RecordingProgress : IProgress<DownloadProgress>
    {
        private long _persisted;

        public long Persisted => Interlocked.Read(ref _persisted);

        public void Report(DownloadProgress value) => Interlocked.Exchange(ref _persisted, value.PersistedBytes);
    }
}
