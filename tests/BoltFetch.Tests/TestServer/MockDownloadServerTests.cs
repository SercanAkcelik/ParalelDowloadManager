using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;

namespace BoltFetch.Tests.TestServer;

public sealed class MockDownloadServerTests
{
    private static HttpClient CreateClient() =>
        new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
        })
        { Timeout = TimeSpan.FromSeconds(30) };

    private static HttpRequestMessage Get(Uri uri, long? from = null, long? to = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (from is not null)
        {
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
        }

        return request;
    }

    [Fact]
    public async Task Normal_ServesFullContentWithExpectedHash()
    {
        await using var server = await MockDownloadServer.StartAsync();
        using var client = CreateClient();

        var bytes = await client.GetByteArrayAsync(server.FileUri);

        Assert.Equal(server.Options.Size, bytes.Length);
        Assert.Equal(server.ExpectedSha256, SHA256.HashData(bytes));
        Assert.Equal(server.GetExpectedBytes(0, 100), bytes[..100]);
    }

    [Fact]
    public async Task Normal_UsesRandomLoopbackPort_AndInstancesAreIndependent()
    {
        await using var a = await MockDownloadServer.StartAsync();
        await using var b = await MockDownloadServer.StartAsync();

        Assert.Equal("127.0.0.1", a.BaseUri.Host);
        Assert.NotEqual(0, a.BaseUri.Port);
        Assert.NotEqual(a.BaseUri.Port, b.BaseUri.Port);
    }

    [Fact]
    public async Task Normal_HeadReturnsMetadataWithoutBody()
    {
        await using var server = await MockDownloadServer.StartAsync();
        using var client = CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, server.FileUri));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(server.Options.Size, response.Content.Headers.ContentLength);
        Assert.Equal("bytes", Assert.Single(response.Headers.AcceptRanges));
        Assert.Equal("\"mock-etag-v1\"", response.Headers.ETag?.ToString());
        Assert.False(response.Headers.ETag!.IsWeak);
        Assert.Equal(server.Options.LastModified, response.Content.Headers.LastModified);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Normal_ClosedRange_Returns206WithContentRange()
    {
        await using var server = await MockDownloadServer.StartAsync();
        using var client = CreateClient();

        using var response = await client.SendAsync(Get(server.FileUri, 100, 199));

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal($"bytes 100-199/{server.Options.Size}", response.Content.Headers.ContentRange?.ToString());
        Assert.Equal(server.GetExpectedBytes(100, 100), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Normal_OpenEndedRange_ReturnsTail()
    {
        await using var server = await MockDownloadServer.StartAsync();
        using var client = CreateClient();
        var total = server.Options.Size;

        using var response = await client.SendAsync(Get(server.FileUri, total - 10));

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal($"bytes {total - 10}-{total - 1}/{total}", response.Content.Headers.ContentRange?.ToString());
        Assert.Equal(server.GetExpectedBytes(total - 10, 10), await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Normal_RangeBeyondEnd_Returns416()
    {
        await using var server = await MockDownloadServer.StartAsync();
        using var client = CreateClient();

        using var response = await client.SendAsync(Get(server.FileUri, server.Options.Size + 5));

        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, response.StatusCode);
        Assert.Equal($"bytes */{server.Options.Size}", response.Content.Headers.ContentRange?.ToString());
    }

    [Fact]
    public async Task Normal_InvertedRange_Returns416()
    {
        await using var server = await MockDownloadServer.StartAsync();
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, server.FileUri);
        request.Headers.TryAddWithoutValidation("Range", "bytes=200-100");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, response.StatusCode);
    }

    [Fact]
    public async Task Normal_WeakETagOption_SendsWeakValidator()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { WeakETag = true });
        using var client = CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, server.FileUri));

        Assert.True(response.Headers.ETag!.IsWeak);
    }

    [Fact]
    public async Task Normal_DateMinusLastModified_IsConfigurable()
    {
        var lastModified = new DateTimeOffset(2025, 3, 1, 12, 0, 0, TimeSpan.Zero);
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            LastModified = lastModified,
            DateMinusLastModified = TimeSpan.FromSeconds(10),
        });
        using var client = CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, server.FileUri));

        Assert.Equal(lastModified, response.Content.Headers.LastModified);
        Assert.Equal(lastModified.AddSeconds(10), response.Headers.Date);
    }

    [Fact]
    public async Task IgnoreRange_Returns200WithFullContent()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { IgnoreRange = true });
        using var client = CreateClient();

        using var response = await client.SendAsync(Get(server.FileUri, 100, 199));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentRange);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(server.ExpectedSha256, SHA256.HashData(bytes));
    }

    [Fact]
    public async Task SizeChangesAfter_TotalChangesAfterNRequests()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1000,
            ChangedSize = 2000,
            SizeChangesAfterRequests = 2,
        });
        using var client = CreateClient();

        var totals = new List<long?>();
        for (var i = 0; i < 4; i++)
        {
            using var response = await client.SendAsync(Get(server.FileUri, 0, 9));
            totals.Add(response.Content.Headers.ContentRange?.Length);
        }

        Assert.Equal([1000L, 1000L, 2000L, 2000L], totals);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    public async Task ExpiringUrl_RedirectsWithConfiguredStatusToSignedUrl(int status)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RedirectStatusCode = status });
        using var client = CreateClient();

        using var redirect = await client.GetAsync(server.FileUri);

        Assert.Equal(status, (int)redirect.StatusCode);
        var location = redirect.Headers.Location!;
        Assert.StartsWith("/signed/", location.AbsolutePath);

        var bytes = await client.GetByteArrayAsync(location);
        Assert.Equal(server.ExpectedSha256, SHA256.HashData(bytes));
    }

    [Fact]
    public async Task ExpiringUrl_RedirectChainHasConfiguredLength()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            RedirectHops = 3,
        });
        using var client = CreateClient();

        var hops = 0;
        var uri = server.FileUri;
        while (true)
        {
            using var response = await client.GetAsync(uri);
            if ((int)response.StatusCode / 100 != 3)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                break;
            }

            hops++;
            uri = response.Headers.Location!;
        }

        Assert.Equal(3, hops);
    }

    [Theory]
    [InlineData(403)]
    [InlineData(410)]
    public async Task ExpiringUrl_TokenExpiresAfterNRequests_AndFileIssuesFreshToken(int expiredStatus)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            TokenValidRequests = 2,
            ExpiredStatusCode = expiredStatus,
        });
        using var client = CreateClient();

        using var first = await client.GetAsync(server.FileUri);
        var signed = first.Headers.Location!;

        using var ok1 = await client.GetAsync(signed);
        using var ok2 = await client.GetAsync(signed);
        using var expired = await client.GetAsync(signed);

        Assert.Equal(HttpStatusCode.OK, ok1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ok2.StatusCode);
        Assert.Equal(expiredStatus, (int)expired.StatusCode);

        using var second = await client.GetAsync(server.FileUri);
        var freshSigned = second.Headers.Location!;
        Assert.NotEqual(signed, freshSigned);
        Assert.Equal(2, server.TokensIssued);

        using var fresh = await client.GetAsync(freshSigned);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task CrossHost_RedirectsToSecondListenerWhichRecordsHeaders()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 307,
            CrossHost = true,
        });
        using var client = CreateClient();

        using var redirect = await client.GetAsync(server.FileUri);
        var target = redirect.Headers.Location!;

        Assert.NotNull(server.SecondaryBaseUri);
        Assert.NotEqual(server.BaseUri.Port, server.SecondaryBaseUri.Port);
        Assert.Equal(server.SecondaryBaseUri.Port, target.Port);

        using var request = new HttpRequestMessage(HttpMethod.Get, target);
        request.Headers.TryAddWithoutValidation("X-Api-Key", "secret");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var recorded = Assert.Single(server.SecondaryRequests);
        Assert.Equal("secret", recorded.GetHeader("x-api-key"));
        Assert.DoesNotContain(server.Requests, r => r.PathAndQuery.StartsWith("/signed/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Slow_ThrottlesBodyToConfiguredRate()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 20_000,
            BytesPerSecond = 40_000,
        });
        using var client = CreateClient();

        var stopwatch = Stopwatch.StartNew();
        var bytes = await client.GetByteArrayAsync(server.FileUri);
        stopwatch.Stop();

        Assert.Equal(server.ExpectedSha256, SHA256.HashData(bytes));
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(300), $"Çok hızlı: {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task DropAfterBytes_AbortsConnectionMidBody()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 100_000,
            DropAfterBytes = 10_000,
        });
        using var client = CreateClient();

        long read = 0;
        var dropped = false;
        try
        {
            using var response = await client.GetAsync(server.FileUri, HttpCompletionOption.ResponseHeadersRead);
            Assert.Equal(100_000, response.Content.Headers.ContentLength);
            await using var stream = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[4096];
            int n;
            while ((n = await stream.ReadAsync(buffer)) > 0)
            {
                read += n;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            dropped = true; // RST yüzünden başlıklar bile görünmeyebilir; bağlantı koptu sayılır
        }

        Assert.True(dropped, "bağlantı kopması beklenirdi");
        Assert.True(read <= 10_000, $"Beklenenden fazla bayt: {read}");
    }

    [Fact]
    public async Task Gzip_ServesCompressedBodyWithContentEncoding()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Gzip = true, Size = 50_000 });
        using var client = CreateClient();

        using var response = await client.GetAsync(server.FileUri);

        Assert.Equal("gzip", Assert.Single(response.Content.Headers.ContentEncoding));
        var raw = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(server.GzipBytes, raw);

        await using var gz = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress);
        var decompressed = new MemoryStream();
        await gz.CopyToAsync(decompressed);
        Assert.Equal(server.ExpectedSha256, SHA256.HashData(decompressed.ToArray()));
    }

    [Fact]
    public async Task Requests_AreRecordedThreadSafelyWithMethodPathAndHeaders()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1000 });
        using var client = CreateClient();

        await Task.WhenAll(Enumerable.Range(0, 40).Select(async i =>
        {
            using var request = new HttpRequestMessage(i % 2 == 0 ? HttpMethod.Get : HttpMethod.Head, server.FileUri);
            request.Headers.TryAddWithoutValidation("X-Test", i.ToString());
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
        }));

        var requests = server.Requests;
        Assert.Equal(40, requests.Count);
        Assert.All(requests, r => Assert.Equal("/file", r.PathAndQuery));
        Assert.Equal(20, requests.Count(r => r.Method == "HEAD"));
        Assert.Equal(40, requests.Select(r => r.GetHeader("X-Test")).Distinct().Count());
    }
}
