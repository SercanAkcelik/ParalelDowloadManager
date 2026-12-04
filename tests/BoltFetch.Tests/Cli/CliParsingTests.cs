using System.CommandLine;
using System.Globalization;
using BoltFetch.Cli;
using BoltFetch.Cli.Commands;
using BoltFetch.Cli.Parsing;
using BoltFetch.Models;
using Spectre.Console;

namespace BoltFetch.Tests.Cli;

public sealed class CliParsingTests
{
    [Theory]
    [InlineData("500K", 512_000L)]
    [InlineData("10M", 10L * 1024 * 1024)]
    [InlineData("1.5MB", 1_572_864L)]
    [InlineData("2GiB", 2L * 1024 * 1024 * 1024)]
    [InlineData("1024", 1024L)]
    [InlineData("10mib", 10L * 1024 * 1024)]
    [InlineData("64kb", 65_536L)]
    public void SizeParser_parses_units(string text, long expected)
    {
        Assert.True(SizeParser.TryParse(text, out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("10X")]
    [InlineData("0")]
    [InlineData("-5M")]
    [InlineData("1.2.3M")]
    [InlineData("10MBB")]
    public void SizeParser_rejects_invalid(string text) => Assert.False(SizeParser.TryParse(text, out _));

    [Fact]
    public void SizeParser_is_culture_independent_under_tr_TR()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.True(SizeParser.TryParse("1.5MB", out var a));
            Assert.Equal(1_572_864L, a);
            Assert.True(SizeParser.TryParse("10mib", out var b));
            Assert.Equal(10L * 1024 * 1024, b);
            Assert.True(SizeParser.TryParse("2kib", out var c));
            Assert.Equal(2048L, c);
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }

    [Fact]
    public void HeaderParser_parses_and_rejects()
    {
        Assert.True(HeaderParser.TryParse("Authorization: Bearer a:b", out var kv, out _));
        Assert.Equal("Authorization", kv.Key);
        Assert.Equal("Bearer a:b", kv.Value);
        Assert.False(HeaderParser.TryParse("NoColon", out _, out var err));
        Assert.Contains("Ad: Değer", err);
        Assert.False(HeaderParser.TryParse(": value", out _, out _));
        Assert.False(HeaderParser.TryParse("Bad Name: v", out _, out _));
        Assert.False(HeaderParser.TryParse("X: a\r\nInjected: b", out _, out _));
        Assert.False(HeaderParser.TryParse("", out _, out _));
    }

    [Fact]
    public void ExitCodes_cover_every_error_code()
    {
        foreach (var code in Enum.GetValues<BoltFetchErrorCode>())
        {
            var exit = ExitCodes.FromErrorCode(code);
            Assert.InRange(exit, 1, 8);
            if (code != BoltFetchErrorCode.Unknown)
            {
                Assert.NotEqual(ExitCodes.Unexpected, exit);
            }
        }

        Assert.Equal(6, ExitCodes.FromErrorCode(BoltFetchErrorCode.HashMismatch));
        Assert.Equal(4, ExitCodes.FromErrorCode(BoltFetchErrorCode.RemoteFileChanged));
        Assert.Equal(7, ExitCodes.FromErrorCode(BoltFetchErrorCode.ResumeNotSafe));
        Assert.Equal(130, ExitCodes.FromException(new OperationCanceledException()));
        Assert.Equal(3, ExitCodes.FromException(new HttpRequestException("x")));
        Assert.Equal(5, ExitCodes.FromException(new IOException("x")));
        Assert.Equal(1, ExitCodes.FromException(new InvalidOperationException("x")));
    }

    private static (RootCommand Root, CliContext Ctx) Root()
    {
        var ctx = new CliContext(new StringWriter(), new StringWriter(), AnsiConsole.Console, hookConsole: false);
        return (Program.BuildRoot(ctx, out _), ctx);
    }

    [Fact]
    public void Download_options_map_to_request()
    {
        var (_, download, net, transfer) = Sub(isResume: false);
        var parse = download.Parse(
        [
            "https://example.com/a.bin", "-o", "C:\\x\\", "-c", "4", "-H", "X-Api-Key: k", "-H", "Authorization: Bearer t",
            "-b", "s=1", "--sha256", new string('A', 64), "--http", "1", "--max-speed", "500K",
            "--keep-headers-on-redirect", "--force-resume", "--no-resume", "--overwrite", "--user-agent", "Foo/1",
        ]);
        Assert.Empty(parse.Errors);

        var url = download.Arguments.OfType<Argument<string>>().Single();
        RequestFactory.TryParseUri(parse.GetValue(url)!, out var uri);
        var req = RequestFactory.Build(parse, net, transfer, uri, isResume: false);

        Assert.Equal("https://example.com/a.bin", req.Uri.AbsoluteUri);
        Assert.Equal("C:\\x\\", req.OutputPath);
        Assert.Equal(4, req.Connections);
        Assert.Equal(2, req.Headers.Count);
        Assert.Equal("X-Api-Key", req.Headers[0].Key);
        Assert.Equal("s=1", req.Cookie);
        Assert.Equal("Foo/1", req.UserAgent);
        Assert.Equal("sha256:" + new string('a', 64), req.ExpectedHash);
        Assert.Equal(HttpVersionPreference.Http11, req.HttpVersion);
        Assert.Equal(512_000L, req.MaxBytesPerSecond);
        Assert.True(req.KeepHeadersOnRedirect);
        Assert.True(req.ForceResume);
        Assert.True(req.OverwriteExisting);
        Assert.Equal(ResumeMode.Never, req.ResumeMode);
    }

    [Fact]
    public void Proxy_option_maps_to_request_and_defaults_to_system()
    {
        var (_, download, net, transfer) = Sub(isResume: false);
        RequestFactory.TryParseUri("http://localhost/f", out var uri);

        var none = RequestFactory.Build(download.Parse(["http://localhost/f", "--proxy", "none"]), net, transfer, uri, isResume: false);
        var manual = RequestFactory.Build(download.Parse(["http://localhost/f", "--proxy", "http://u:pw@proxy.test:8080"]), net, transfer, uri, isResume: false);
        var system = RequestFactory.Build(download.Parse(["http://localhost/f"]), net, transfer, uri, isResume: false);
        var bad = download.Parse(["http://localhost/f", "--proxy", "socks5://x"]);

        Assert.Equal(ProxyMode.None, none.Proxy.Mode);
        Assert.Equal(ProxyMode.Manual, manual.Proxy.Mode);
        Assert.Equal("http://proxy.test:8080/", manual.Proxy.Address!.AbsoluteUri);
        Assert.True(manual.Proxy.HasCredentials);
        Assert.DoesNotContain("pw", manual.Proxy.ToString(), StringComparison.Ordinal);
        Assert.Equal(ProxyMode.System, system.Proxy.Mode);
        Assert.NotEmpty(bad.Errors);
        Assert.DoesNotContain(bad.Errors, e => e.Message.Contains("socks5://x", StringComparison.Ordinal));
    }

    [Fact]
    public void AllStalled_maps_to_network_exit_code_with_resume_hint()
    {
        Assert.Equal(ExitCodes.Network, ExitCodes.FromErrorCode(BoltFetchErrorCode.AllStalled));
        var (message, hint) = ExitCodes.Describe(new BoltFetchException(BoltFetchErrorCode.AllStalled, "Sunucu yanıt vermeyi kesti"));
        Assert.Contains("Sunucu yanıt vermeyi kesti", message, StringComparison.Ordinal);
        Assert.Contains("resume", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Resume_uses_required_mode_and_defaults()
    {
        var (_, cmd, net, transfer) = Sub(isResume: true);
        var parse = cmd.Parse(["http://localhost/f"]);
        Assert.Empty(parse.Errors);
        RequestFactory.TryParseUri("http://localhost/f", out var uri);
        var req = RequestFactory.Build(parse, net, transfer, uri, isResume: true);
        Assert.Equal(ResumeMode.Required, req.ResumeMode);
        Assert.Equal(8, req.Connections);
        Assert.Equal(HttpVersionPreference.Http2, req.HttpVersion);
        Assert.Null(req.MaxBytesPerSecond);
        Assert.Null(req.UserAgent);
        Assert.Null(req.ExpectedHash);
    }

    [Theory]
    [InlineData("download", "http://h/f", "-c", "0")]
    [InlineData("download", "http://h/f", "-c", "33")]
    [InlineData("download", "http://h/f", "-H", "bozuk")]
    [InlineData("download", "http://h/f", "--http", "4")]
    [InlineData("download", "http://h/f", "--max-speed", "hızlı")]
    [InlineData("download", "ftp://h/f")]
    [InlineData("download", "not a url")]
    [InlineData("download", "http://h/f", "--sha256", "aa", "--hash", "bb")]
    [InlineData("benchmark", "http://h/f", "--tools", "wget")]
    public void Invalid_arguments_are_parse_errors(params string[] args)
    {
        var (root, _) = Root();
        Assert.NotEmpty(root.Parse(args).Errors);
    }

    [Fact]
    public void ResolveExpectedHash_validates()
    {
        Assert.Null(RequestFactory.ResolveExpectedHash(null, null));
        Assert.Equal("sha512:" + new string('b', 128), RequestFactory.ResolveExpectedHash(null, "SHA512:" + new string('B', 128)));
        var ex = Assert.Throws<BoltFetchException>(() => RequestFactory.ResolveExpectedHash("zz", null));
        Assert.Equal(BoltFetchErrorCode.InvalidHash, ex.Code);
        Assert.Throws<BoltFetchException>(() => RequestFactory.ResolveExpectedHash("a", "b"));
    }

    [Fact]
    public void Probe_rows_report_resume_safety()
    {
        var strong = new BoltFetch.Engine.ProbeResult(
            new Uri("http://h/f"), 100, true, "\"e\"", false, null, null, "f", null, new Version(1, 1));
        var rows = ProbeCommand.Rows(strong, TimeProvider.System, false).ToDictionary(r => r.Key, r => r.Value);
        Assert.Equal("güvenli", rows["Resume güvenliği"]);

        var weak = strong with { ETag = null, IsWeakETag = true };
        rows = ProbeCommand.Rows(weak, TimeProvider.System, true).ToDictionary(r => r.Key, r => r.Value);
        Assert.StartsWith("güvenli değil", rows["Resume güvenliği"]);
        Assert.Contains("zayıf", rows["ETag"]);
    }

    [Fact]
    public void Benchmark_helpers()
    {
        Assert.Equal(2, BenchmarkRunner.Median([3, 1, 2]));
        Assert.Equal(2.5, BenchmarkRunner.Median([1, 2, 3, 4]));
        Assert.Contains("-x", BenchmarkRunner.Aria2cArgs(new Uri("http://h/f"), 8, "d", "o"));
        Assert.Equal("-f", BenchmarkRunner.CurlArgs(new Uri("http://h/f"), "o")[0]);
        Assert.Null(BenchmarkRunner.FindOnPath("kesinlikle-yok-aracı", Path.GetTempPath(), ".EXE"));
        Assert.Equal(["boltfetch", "curl"], BenchmarkCommand.ParseTools("BoltFetch, curl,curl"));
    }

    private static (CliContext Ctx, Command Command, NetworkOptions Net, TransferOptions Transfer) Sub(bool isResume)
    {
        var ctx = new CliContext(new StringWriter(), new StringWriter(), AnsiConsole.Console, hookConsole: false);
        var net = new NetworkOptions();
        var transfer = new TransferOptions();
        var cmd = DownloadCommand.Create(ctx, new Option<bool>("--verbose"), isResume, net, transfer);
        return (ctx, cmd, net, transfer);
    }
}
