using System.Net;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public class SecurityTests
{
    private static readonly KeyValuePair<string, string>[] SecretHeaders =
    [
        new("Authorization", "Bearer secret"),
        new("X-Api-Key", "k-123"),
    ];

    private static DownloadRequest MakeRequest(Uri uri, bool keep = false, int maxRedirects = 10) => new()
    {
        Uri = uri,
        Headers = SecretHeaders,
        Cookie = "sid=abc",
        KeepHeadersOnRedirect = keep,
        MaxRedirects = maxRedirects,
        HttpVersion = HttpVersionPreference.Http11,
    };

    private static async Task<ProbeResult> ProbeAsync(DownloadRequest request)
    {
        using var client = ConnectionFactory.CreateClient(request);
        return await new HttpProbe(client).ProbeAsync(request);
    }

    private static void AssertNoSecrets(IEnumerable<RecordedRequest> requests)
    {
        foreach (var r in requests)
        {
            Assert.False(r.HasHeader("Authorization"), $"{r.Method} {r.PathAndQuery} Authorization sızdı");
            Assert.False(r.HasHeader("Cookie"), $"{r.Method} {r.PathAndQuery} Cookie sızdı");
            Assert.False(r.HasHeader("X-Api-Key"), $"{r.Method} {r.PathAndQuery} X-Api-Key sızdı");
        }
    }

    private static void AssertAllSecrets(IEnumerable<RecordedRequest> requests)
    {
        foreach (var r in requests)
        {
            Assert.Equal("Bearer secret", r.GetHeader("Authorization"));
            Assert.Equal("sid=abc", r.GetHeader("Cookie"));
            Assert.Equal("k-123", r.GetHeader("X-Api-Key"));
        }
    }

    // ---- Sunucu entegrasyonu ----

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task CrossHost_redirect_drops_secret_headers(int status)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = status,
            CrossHost = true,
        });

        var result = await ProbeAsync(MakeRequest(server.FileUri));

        Assert.Equal(server.SecondaryBaseUri!.Port, result.FinalUri.Port);
        Assert.NotEmpty(server.SecondaryRequests);
        AssertNoSecrets(server.SecondaryRequests);
        AssertAllSecrets(server.Requests); // ilk istek (/file) başlıkları taşır
    }

    [Fact]
    public async Task SameHost_redirect_keeps_secret_headers()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            RedirectHops = 2,
        });

        var result = await ProbeAsync(MakeRequest(server.FileUri));

        Assert.StartsWith("/signed/", result.FinalUri.AbsolutePath, StringComparison.Ordinal);
        Assert.True(server.Requests.Count >= 3);
        AssertAllSecrets(server.Requests);
    }

    [Fact]
    public async Task KeepHeadersOnRedirect_keeps_headers_cross_host()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            CrossHost = true,
        });

        await ProbeAsync(MakeRequest(server.FileUri, keep: true));

        Assert.NotEmpty(server.SecondaryRequests);
        AssertAllSecrets(server.SecondaryRequests);
    }

    [Fact]
    public async Task Range_header_survives_redirect_and_headers_stay_dropped_for_get_fallback()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 307,
            CrossHost = true,
            HeadStatusCode = 405,
        });

        var result = await ProbeAsync(MakeRequest(server.FileUri));

        Assert.True(result.SupportsRanges);
        AssertNoSecrets(server.SecondaryRequests);
        var get = Assert.Single(server.SecondaryRequests, r => r.Method == "GET");
        Assert.Equal("bytes=0-0", get.GetHeader("Range"));
    }

    [Fact]
    public async Task Redirect_303_after_HEAD_stays_HEAD_and_get_fallback_stays_GET()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RedirectStatusCode = 303 });
        await ProbeAsync(MakeRequest(server.FileUri));
        Assert.Contains(server.Requests, r => r.Method == "HEAD" && r.PathAndQuery.StartsWith("/signed/", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Requests, r => r.Method == "POST");

        await using var server2 = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 303,
            HeadStatusCode = 405,
        });
        await ProbeAsync(MakeRequest(server2.FileUri));
        Assert.Contains(server2.Requests, r => r.Method == "GET" && r.PathAndQuery.StartsWith("/signed/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MaxRedirects_exceeded_throws()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            RedirectHops = 4,
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => ProbeAsync(MakeRequest(server.FileUri, maxRedirects: 3)));
        Assert.Equal(BoltFetchErrorCode.TooManyRedirects, ex.Code);

        // Sınırın tam üstünde (4 hop, limit 4) çalışır.
        var ok = await ProbeAsync(MakeRequest(server.FileUri, maxRedirects: 4));
        Assert.NotNull(ok.FinalUri);
    }

    // ---- RedirectPolicy birim testleri ----

    [Theory]
    [InlineData("https://a.example/x", "https://a.example/y", false, true)]
    [InlineData("https://a.example/x", "https://A.EXAMPLE:443/y", false, true)]
    [InlineData("https://a.example/x", "https://b.example/y", false, false)]
    [InlineData("https://a.example/x", "https://a.example:8443/y", false, false)]
    [InlineData("http://a.example/x", "http://a.example:8080/y", false, false)]
    [InlineData("https://a.example/x", "http://a.example/y", false, false)] // downgrade
    [InlineData("http://a.example/x", "https://a.example/y", false, false)] // scheme/port değişti
    [InlineData("https://a.example/x", "https://b.example/y", true, true)] // opt-in
    [InlineData("https://a.example/x", "http://a.example/y", true, true)] // opt-in downgrade'de de korur
    public void ShouldKeepHeaders(string from, string to, bool optIn, bool expected) =>
        Assert.Equal(expected, RedirectPolicy.ShouldKeepHeaders(new Uri(from), new Uri(to), optIn));

    [Fact]
    public void NextMethod_rules()
    {
        Assert.Equal(HttpMethod.Get, RedirectPolicy.NextMethod(HttpStatusCode.SeeOther, HttpMethod.Post));
        Assert.Equal(HttpMethod.Get, RedirectPolicy.NextMethod(HttpStatusCode.SeeOther, HttpMethod.Get));
        Assert.Equal(HttpMethod.Head, RedirectPolicy.NextMethod(HttpStatusCode.SeeOther, HttpMethod.Head));
        Assert.Equal(HttpMethod.Head, RedirectPolicy.NextMethod(HttpStatusCode.Found, HttpMethod.Head));
        Assert.Equal(HttpMethod.Get, RedirectPolicy.NextMethod(HttpStatusCode.MovedPermanently, HttpMethod.Post));
        Assert.Equal(HttpMethod.Post, RedirectPolicy.NextMethod(HttpStatusCode.TemporaryRedirect, HttpMethod.Post));
        Assert.Equal(HttpMethod.Post, RedirectPolicy.NextMethod(HttpStatusCode.PermanentRedirect, HttpMethod.Post));
        Assert.Equal(HttpMethod.Get, RedirectPolicy.NextMethod(HttpStatusCode.TemporaryRedirect, HttpMethod.Get));
    }

    [Fact]
    public void ResolveLocation_handles_relative_absolute_and_errors()
    {
        var cur = new Uri("https://a.example/dir/file?x=1");
        Assert.Equal("https://a.example/other", RedirectPolicy.ResolveLocation(cur, "/other").AbsoluteUri);
        Assert.Equal("https://a.example/dir/rel", RedirectPolicy.ResolveLocation(cur, "rel").AbsoluteUri);
        Assert.Equal("https://b.example/z", RedirectPolicy.ResolveLocation(cur, "https://b.example/z").AbsoluteUri);

        Assert.Equal(BoltFetchErrorCode.InvalidRedirect,
            Assert.Throws<BoltFetchException>(() => RedirectPolicy.ResolveLocation(cur, null)).Code);
        Assert.Equal(BoltFetchErrorCode.InvalidRedirect,
            Assert.Throws<BoltFetchException>(() => RedirectPolicy.ResolveLocation(cur, "ftp://x/y")).Code);
    }

    [Fact]
    public void Http3_unsupported_gives_meaningful_error()
    {
        if (ConnectionFactory.IsHttp3Supported())
        {
            ConnectionFactory.EnsureHttpVersionSupported(HttpVersionPreference.Http3);
            return;
        }

        var ex = Assert.Throws<BoltFetchException>(() => ConnectionFactory.EnsureHttpVersionSupported(HttpVersionPreference.Http3));
        Assert.Equal(BoltFetchErrorCode.Http3NotSupported, ex.Code);
    }

    // ---- FilenameSanitizer ----

    private static readonly Uri Url = new("https://x.example/files/report%20final.pdf?token=1");

    [Fact]
    public void Filename_star_wins_over_filename()
    {
        var name = FilenameSanitizer.Resolve("attachment; filename=\"fallback.txt\"; filename*=UTF-8''real%20name.txt", Url);
        Assert.Equal("real name.txt", name);
    }

    [Fact]
    public void Filename_star_decodes_turkish_utf8_and_latin1()
    {
        Assert.Equal("güneş_şişe.txt",
            FilenameSanitizer.Resolve("attachment; filename*=UTF-8''g%C3%BCne%C5%9F_%C5%9Fi%C5%9Fe.txt", Url));
        Assert.Equal("ü.txt",
            FilenameSanitizer.Resolve("attachment; filename*=ISO-8859-1''%FC.txt", Url));
    }

    [Fact]
    public void Unsupported_charset_falls_back_to_plain_filename()
    {
        Assert.Equal("plain.txt",
            FilenameSanitizer.Resolve("attachment; filename=\"plain.txt\"; filename*=KOI8-R''x.txt", Url));
    }

    [Fact]
    public void Quoted_filename_with_semicolon_and_escape()
    {
        Assert.Equal("a;b_c.txt", FilenameSanitizer.Resolve("attachment; filename=\"a;b\\\"c.txt\"", Url));
    }

    [Fact]
    public void Falls_back_to_url_segment_then_default()
    {
        Assert.Equal("report final.pdf", FilenameSanitizer.Resolve(null, Url));
        Assert.Equal("report final.pdf", FilenameSanitizer.Resolve("inline", Url));
        Assert.Equal("download", FilenameSanitizer.Resolve(null, new Uri("https://x.example/")));
        Assert.Equal("ü.bin", FilenameSanitizer.Resolve(null, new Uri("https://x.example/%C3%BC.bin")));
    }

    [Theory]
    [InlineData("../../x", "x")]
    [InlineData("..\\..\\x.txt", "x.txt")]
    [InlineData("C:\\Windows\\x", "x")]
    [InlineData("/etc/passwd", "passwd")]
    [InlineData("\\\\server\\share", "share")]
    [InlineData("..", "download")]
    [InlineData("", "download")]
    [InlineData("...", "download")]
    [InlineData("  ", "download")]
    [InlineData("a<b>c:d\"e|f?g*h.txt", "a_b_c_d_e_f_g_h.txt")]
    [InlineData("a\u0001b\n.txt", "a_b_.txt")]
    [InlineData("name.txt. . ", "name.txt")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("nul", "_nul")]
    [InlineData("Com1", "_Com1")]
    [InlineData("lpt9.tar.gz", "_lpt9.tar.gz")]
    [InlineData("console.txt", "console.txt")]
    [InlineData("COM0", "COM0")]
    public void Sanitize_cases(string input, string expected) =>
        Assert.Equal(expected, FilenameSanitizer.Sanitize(input));

    [Fact]
    public void Sanitize_truncates_long_names_keeping_extension()
    {
        var result = FilenameSanitizer.Sanitize(new string('a', 400) + ".tar.gz");
        Assert.Equal(255, result.Length);
        Assert.EndsWith(".gz", result);

        var noExt = FilenameSanitizer.Sanitize(new string('b', 400));
        Assert.Equal(255, noExt.Length);
    }

    [Fact]
    public void Traversal_in_content_disposition_is_neutralized()
    {
        var name = FilenameSanitizer.Resolve("attachment; filename=\"../../evil.sh\"", Url);
        Assert.Equal("evil.sh", name);
        var star = FilenameSanitizer.Resolve("attachment; filename*=UTF-8''..%2F..%2Fevil.sh", Url);
        Assert.Equal("evil.sh", star);
    }

    // ---- PathHelper ----

    [Fact]
    public void ToLongPath_behaviour()
    {
        var shortPath = OperatingSystem.IsWindows() ? @"C:\temp\a.txt" : "/tmp/a.txt";
        Assert.Equal(shortPath, PathHelper.ToLongPath(shortPath));

        if (!OperatingSystem.IsWindows())
        {
            var longUnix = "/" + new string('a', 300);
            Assert.Equal(longUnix, PathHelper.ToLongPath(longUnix));
            return;
        }

        var longPath = @"C:\" + new string('a', 150) + @"\" + new string('b', 150) + ".txt";
        Assert.Equal(@"\\?\" + longPath, PathHelper.ToLongPath(longPath));
        Assert.Equal(@"\\?\" + longPath, PathHelper.ToLongPath(@"\\?\" + longPath));

        var unc = @"\\server\share\" + new string('a', 300);
        Assert.Equal(@"\\?\UNC\server\share\" + new string('a', 300), PathHelper.ToLongPath(unc));
        Assert.Equal(@"\\?\UNC\x", PathHelper.ToLongPath(@"\\?\UNC\x"));
    }

    [Fact]
    public void CombineSafe_allows_children_and_rejects_escapes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bf-combine");
        var ok = PathHelper.CombineSafe(dir, "file.bin");
        Assert.Equal(Path.Combine(Path.GetFullPath(dir), "file.bin"), ok);

        foreach (var bad in new[] { "../x", "..\\x", "sub/../../x", OperatingSystem.IsWindows() ? @"C:\Windows\x" : "/etc/passwd", "." })
        {
            var ex = Assert.Throws<BoltFetchException>(() => PathHelper.CombineSafe(dir, bad));
            Assert.Equal(BoltFetchErrorCode.UnsafePath, ex.Code);
        }
    }
}
