using System.Net;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public class RangeValidationTests
{
    // İstek: [100, 200) => Range: bytes=100-199
    private static RangeValidationResult V(int status, string? enc, string? cr, long? total = 1000) =>
        RangeResponseValidator.Validate(status, enc, cr, 100, 200, total);

    [Fact]
    public void Ok_cases()
    {
        Assert.Equal(RangeValidationResult.Ok, V(206, null, "bytes 100-199/1000"));
        Assert.Equal(RangeValidationResult.Ok, V(206, "identity", "bytes 100-199/1000"));
        Assert.Equal(RangeValidationResult.Ok, V(206, "", "bytes 100-199/1000"));
        Assert.Equal(RangeValidationResult.Ok, V(206, null, "bytes 100-199/*", total: null));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(416)]
    [InlineData(403)]
    public void NotPartial(int status) =>
        Assert.Equal(RangeValidationResult.NotPartial, V(status, null, "bytes 100-199/1000"));

    [Theory]
    [InlineData("gzip")]
    [InlineData("br")]
    [InlineData("gzip, identity")]
    public void EncodingNotIdentity(string enc) =>
        Assert.Equal(RangeValidationResult.EncodingNotIdentity, V(206, enc, "bytes 100-199/1000"));

    [Theory]
    [InlineData("bytes 101-199/1000")] // başlangıç uyumsuz
    [InlineData("bytes 100-198/1000")] // kısa aralık
    [InlineData("bytes 100-200/1000")] // uzun aralık
    [InlineData("bytes 100-199/*")] // toplam bilinmiyor ama beklenen var
    [InlineData("bytes 100-199")] // total yok
    [InlineData("bytes */1000")]
    [InlineData("items 100-199/1000")]
    [InlineData("bytes 199-100/1000")]
    [InlineData("bytes a-b/1000")]
    [InlineData("bytes 100-199/50")] // son bayt toplamı aşıyor
    [InlineData("")]
    [InlineData(null)]
    public void RangeMismatch(string? cr) =>
        Assert.Equal(RangeValidationResult.RangeMismatch, V(206, null, cr));

    [Fact]
    public void TotalChanged()
    {
        Assert.Equal(RangeValidationResult.TotalChanged, V(206, null, "bytes 100-199/2000"));
        // Toplam değişmiş ve aralık da farklıysa "dosya değişti" öncelikli.
        Assert.Equal(RangeValidationResult.TotalChanged, V(206, null, "bytes 0-9/2000"));
    }

    [Fact]
    public void Unknown_expected_total_accepts_any_total()
    {
        Assert.Equal(RangeValidationResult.Ok, V(206, null, "bytes 100-199/5000", total: null));
        Assert.Equal(RangeValidationResult.Ok, V(206, null, "bytes 100-199/1000", total: null));
    }

    // ---- Sunucu entegrasyonu ----

    private static DownloadRequest Req(Uri uri) => new() { Uri = uri, HttpVersion = HttpVersionPreference.Http11 };

    private static async Task<RangeValidationResult> RangeGetAsync(Uri uri, long start, long endExclusive, long? total)
    {
        var request = Req(uri);
        using var client = ConnectionFactory.CreateClient(request);
        using var message = new HttpRequestMessage(HttpMethod.Get, uri);
        message.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, endExclusive - 1);
        using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead);
        return RangeResponseValidator.Validate(response, start, endExclusive, total);
    }

    [Fact]
    public async Task Normal_server_range_is_ok()
    {
        await using var server = await MockDownloadServer.StartAsync();
        Assert.Equal(RangeValidationResult.Ok, await RangeGetAsync(server.FileUri, 1000, 5000, server.Options.Size));
    }

    [Fact]
    public async Task IgnoreRange_server_is_NotPartial()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { IgnoreRange = true });
        Assert.Equal(RangeValidationResult.NotPartial, await RangeGetAsync(server.FileUri, 1000, 5000, server.Options.Size));
    }

    [Fact]
    public async Task Gzip_server_is_EncodingNotIdentity()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Gzip = true });
        Assert.Equal(RangeValidationResult.EncodingNotIdentity, await RangeGetAsync(server.FileUri, 0, 100, null));
    }

    [Fact]
    public async Task Size_change_is_TotalChanged()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { SizeChangesAfterRequests = 1 });
        var first = await RangeGetAsync(server.FileUri, 0, 100, server.Options.Size);
        Assert.Equal(RangeValidationResult.Ok, first);
        Assert.Equal(RangeValidationResult.TotalChanged, await RangeGetAsync(server.FileUri, 0, 100, server.Options.Size));
    }

    private static async Task<ProbeResult> ProbeAsync(DownloadRequest request)
    {
        using var client = ConnectionFactory.CreateClient(request);
        return await new HttpProbe(client).ProbeAsync(request);
    }

    [Fact]
    public async Task Probe_normal_server()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            ContentDisposition = "attachment; filename*=UTF-8''g%C3%BCn.bin",
        });

        var r = await ProbeAsync(Req(server.FileUri));

        Assert.Equal(server.Options.Size, r.TotalBytes);
        Assert.True(r.SupportsRanges);
        Assert.Equal(server.Options.ETag, r.ETag);
        Assert.False(r.IsWeakETag);
        Assert.Equal(server.Options.LastModified, r.LastModified);
        Assert.NotNull(r.Date);
        Assert.Equal("gün.bin", r.FileName);
        Assert.Null(r.ContentEncoding);
        Assert.Equal(server.FileUri, r.FinalUri);
        Assert.Equal(["HEAD"], server.Requests.Select(x => x.Method));
    }

    [Fact]
    public async Task Probe_falls_back_to_range_get_when_head_not_allowed()
    {
        foreach (var headStatus in new[] { 405, 501 })
        {
            await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { HeadStatusCode = headStatus });

            var r = await ProbeAsync(Req(server.FileUri));

            Assert.Equal(server.Options.Size, r.TotalBytes);
            Assert.True(r.SupportsRanges);
            Assert.Equal(server.Options.ETag, r.ETag);
            Assert.Equal("file", r.FileName);
            var get = Assert.Single(server.Requests, x => x.Method == "GET");
            Assert.Equal("bytes=0-0", get.GetHeader("Range"));
        }
    }

    [Fact]
    public async Task Probe_without_accept_ranges_header_checks_with_range_get()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { AcceptRanges = false });

        var r = await ProbeAsync(Req(server.FileUri));

        Assert.False(r.SupportsRanges);
        Assert.Equal(server.Options.Size, r.TotalBytes);
    }

    [Fact]
    public async Task Probe_server_ignoring_range_reports_length_from_200()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            IgnoreRange = true,
            AcceptRanges = false,
            HeadStatusCode = 405,
        });

        var r = await ProbeAsync(Req(server.FileUri));

        Assert.False(r.SupportsRanges);
        Assert.Equal(server.Options.Size, r.TotalBytes);
    }

    [Fact]
    public async Task Probe_weak_etag_is_not_returned_as_strong()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { WeakETag = true });

        var r = await ProbeAsync(Req(server.FileUri));

        Assert.Null(r.ETag);
        Assert.True(r.IsWeakETag);
    }

    [Fact]
    public async Task Probe_gzip_reports_content_encoding()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Gzip = true });
        var r = await ProbeAsync(Req(server.FileUri));
        Assert.Equal("gzip", r.ContentEncoding);
    }

    [Fact]
    public async Task Probe_follows_expiring_url_chain_to_signed_url()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            RedirectHops = 3,
            TokenValidRequests = 5,
        });

        var r = await ProbeAsync(Req(server.FileUri));

        Assert.StartsWith("/signed/", r.FinalUri.AbsolutePath, StringComparison.Ordinal);
        Assert.Equal(server.Options.Size, r.TotalBytes);
        // İmzalı CDN URL'sinin son segmenti (token) değil, orijinal istek URL'sinin adı kullanılır.
        Assert.Equal("file", r.FileName);
        Assert.NotEqual(r.FinalUri.Segments[^1], r.FileName);
    }

    [Fact]
    public async Task Probe_expired_url_throws_http_status()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            TokenValidRequests = 0,
            ExpiredStatusCode = 410,
        });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => ProbeAsync(Req(server.FileUri)));
        Assert.Equal(BoltFetchErrorCode.HttpStatus, ex.Code);
        Assert.Equal(HttpStatusCode.Gone, ex.StatusCode);
    }
}
