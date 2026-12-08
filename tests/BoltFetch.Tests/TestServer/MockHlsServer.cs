using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BoltFetch.Tests.TestServer;

internal sealed class MockHlsServer : IAsyncDisposable
{
    public const int SegmentCount = 6;
    public const int SegmentLength = 207;
    public const ulong FirstSequence = 400;
    public static readonly byte[] Key = "hls-test-key-123"u8.ToArray();
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();
    private readonly WebApplication _app;
    private int _revision;
    private int _faults;

    private MockHlsServer(WebApplication app)
    {
        _app = app;
    }

    public Uri BaseUri { get; private set; } = null!;
    public Uri CdnUri => new UriBuilder(BaseUri) { Host = "localhost" }.Uri;
    public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();

    public static async Task<MockHlsServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var server = new MockHlsServer(app);
        app.Run(server.HandleAsync);
        try
        {
            await app.StartAsync();
            server.BaseUri = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            return server;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    public Uri Playlist(string name) => new(BaseUri, $"/{name}.m3u8");

    public void ChangePlaylist() => Interlocked.Increment(ref _revision);

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    public static byte[] Segment(int index, int revision = 0) =>
        DeterministicContent.Create(100 + index + 17 * revision, SegmentLength);

    public static byte[] Init => DeterministicContent.Create(225, 93);

    public static byte[] Expected(int revision = 0, bool withInit = false)
    {
        var segments = Enumerable.Range(0, SegmentCount).SelectMany(index => Segment(index, revision));
        return (withInit ? Init.Concat(segments) : segments).ToArray();
    }

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        var path = request.Path.Value!;
        _requests.Enqueue(new RecordedRequest(request.Method, path + request.QueryString.Value,
            request.Headers.ToDictionary(header => header.Key,
                header => header.Value.Select(value => value ?? string.Empty).ToArray(), StringComparer.OrdinalIgnoreCase)));

        if (path == "/master-stream")
        {
            // Uzantısız ama HLS içerik türü (içerik türüyle algılama testi).
            response.ContentType = "application/vnd.apple.mpegurl";
            await response.WriteAsync(CreatePlaylist("master"));
            return;
        }

        if (path.StartsWith("/status", StringComparison.Ordinal) && path.EndsWith(".m3u8", StringComparison.Ordinal))
        {
            response.StatusCode = int.Parse(path[7..^5], CultureInfo.InvariantCulture); // /status404.m3u8 → liste isteği 404
            return;
        }

        if (path.EndsWith(".m3u8", StringComparison.Ordinal))
        {
            response.ContentType = "application/vnd.apple.mpegurl";
            await response.WriteAsync(CreatePlaylist(path[1..^5]));
            return;
        }

        if (path == "/key" || path == "/short-key")
        {
            await WriteAsync(response, path == "/key" ? Key : Key[..15]);
            return;
        }

        if (path == "/init")
        {
            var init = Init;
            if (request.Headers.Range == $"bytes=0-{init.Length - 1}")
            {
                response.StatusCode = 206;
                response.Headers.ContentRange = $"bytes 0-{init.Length - 1}/{init.Length}";
            }

            await WriteAsync(response, init);
            return;
        }

        if (path == "/encrypted-init")
        {
            using var aes = Aes.Create();
            aes.Key = Key;
            var iv = new byte[16];
            iv[^1] = 2;
            await WriteAsync(response, aes.EncryptCbc(Init, iv, PaddingMode.PKCS7));
            return;
        }

        if (path is "/pack" or "/ignores-range" or "/wrong-range" or "/short-range")
        {
            await WritePackAsync(context, path);
            return;
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !int.TryParse(parts[1], out var index) || index is < 0 or >= SegmentCount)
        {
            response.StatusCode = 404;
            return;
        }

        var profile = parts[0];
        if (profile is "retry" or "retry429" && index == 0 && Interlocked.Increment(ref _faults) == 1)
        {
            response.StatusCode = profile == "retry429" ? 429 : 500;
            if (profile == "retry429")
            {
                response.Headers.RetryAfter = "1";
            }

            return;
        }

        if (profile.StartsWith("http", StringComparison.Ordinal))
        {
            response.StatusCode = int.Parse(profile[4..], CultureInfo.InvariantCulture); // http401/http403/http404/http429: her segment isteği bu durumu döner
            return;
        }

        if (profile == "redirect")
        {
            response.Redirect(new Uri(CdnUri, $"/plain/{index}").AbsoluteUri);
            return;
        }

        if (profile == "same-redirect")
        {
            response.Redirect($"/plain/{index}");
            return;
        }

        var revision = int.TryParse(request.Query["rev"], out var current) ? current : 0;
        var bytes = Segment(index, revision);
        if (profile is "aes" or "explicit" or "cdn" or "encrypted-map")
        {
            using var aes = Aes.Create();
            aes.Key = Key;
            bytes = aes.EncryptCbc(bytes, Iv(index, profile == "explicit"), PaddingMode.PKCS7);
        }

        await WriteAsync(response, bytes);
    }

    private async Task WritePackAsync(HttpContext context, string path)
    {
        var data = Expected();
        var response = context.Response;
        var range = context.Request.Headers.Range.ToString();
        if (path == "/ignores-range" || !range.StartsWith("bytes=", StringComparison.Ordinal))
        {
            await WriteAsync(response, data);
            return;
        }

        var limits = range[6..].Split('-');
        var start = int.Parse(limits[0], CultureInfo.InvariantCulture);
        var end = int.Parse(limits[1], CultureInfo.InvariantCulture);
        response.StatusCode = 206;
        response.Headers.ContentRange = $"bytes {(path == "/wrong-range" ? start + 1 : start)}-{end}/{data.Length}";
        if (path == "/short-range")
        {
            await response.Body.WriteAsync(data.AsMemory(start, end - start));
            return;
        }

        await WriteAsync(response, data[start..(end + 1)]);
    }

    private string CreatePlaylist(string profile)
    {
        if (profile is "master" or "audio")
        {
            var audio = profile == "audio";
            return "#EXTM3U\n" +
                (audio ? "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"Separate audio\",URI=\"audio-only.m3u8\"\n" : "") +
                "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=1920x1080,CODECS=\"avc1.4d401f,mp4a.40.2\"" +
                (audio ? ",AUDIO=\"a\"" : "") + "\nhi.m3u8\n" +
                "#EXT-X-STREAM-INF:BANDWIDTH=400000,RESOLUTION=1280x720\nlo.m3u8\n";
        }

        var text = new StringBuilder("#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXT-X-PLAYLIST-TYPE:VOD\n");
        text.Append(CultureInfo.InvariantCulture, $"#EXT-X-MEDIA-SEQUENCE:{FirstSequence}\n");
        switch (profile)
        {
            case "aes":
                text.Append("#EXT-X-KEY:METHOD=AES-128,URI=\"key\",KEYFORMAT=\"identity\"\n");
                break;
            case "short-key":
                text.Append("#EXT-X-KEY:METHOD=AES-128,URI=\"short-key\"\n");
                break;
            case "cdn":
                text.Append(CultureInfo.InvariantCulture, $"#EXT-X-KEY:METHOD=AES-128,URI=\"{new Uri(CdnUri, "/key")}\"\n");
                break;
            case "drm":
                text.Append("#EXT-X-KEY:METHOD=SAMPLE-AES,URI=\"key\"\n");
                break;
            case "map":
            case "map-change":
                text.Append(CultureInfo.InvariantCulture, $"#EXT-X-MAP:URI=\"init\",BYTERANGE=\"{Init.Length}@0\"\n");
                break;
            case "encrypted-map":
                text.Append("#EXT-X-KEY:METHOD=AES-128,URI=\"key\",IV=0x2\n#EXT-X-MAP:URI=\"encrypted-init\"\n");
                text.Append("#EXT-X-KEY:METHOD=AES-128,URI=\"key\"\n");
                break;
        }

        var revision = Volatile.Read(ref _revision) + (profile == "hi" ? 1 : 0);
        for (var index = 0; index < SegmentCount; index++)
        {
            if (profile == "explicit")
            {
                text.Append(CultureInfo.InvariantCulture, $"#EXT-X-KEY:METHOD=AES-128,URI=\"key\",IV=0x{Convert.ToHexString(Iv(index, true))}\n");
            }

            if (profile == "map-change" && index == 1)
            {
                text.Append("#EXT-X-DISCONTINUITY\n#EXT-X-MAP:URI=\"new-init\"\n");
            }

            text.Append("#EXTINF:4,\n");
            if (profile is "range" or "ignores-range" or "wrong-range" or "short-range")
            {
                var resource = profile == "range" ? "pack" : profile;
                text.Append(CultureInfo.InvariantCulture, $"#EXT-X-BYTERANGE:{SegmentLength}{(index == 0 ? "@0" : "")}\n{resource}\n");
            }
            else
            {
                var resource = profile is "aes" or "explicit" or "cdn" or "encrypted-map" or "retry" or "retry429" or "redirect" or "same-redirect"
                    or "http401" or "http403" or "http404" or "http429"
                    ? profile : "plain";
                var address = $"{resource}/{index}?rev={revision}";
                text.AppendLine(profile == "cdn" ? new Uri(CdnUri, address).AbsoluteUri : address);
            }
        }

        if (profile != "live")
        {
            text.Append("#EXT-X-ENDLIST\n");
        }

        return text.ToString();
    }

    private static byte[] Iv(int index, bool explicitIv)
    {
        var iv = new byte[16];
        iv[0] = explicitIv ? (byte)0xAB : (byte)0;
        BinaryPrimitives.WriteUInt64BigEndian(iv.AsSpan(8), FirstSequence + (ulong)index + (explicitIv ? 17UL : 0UL));
        return iv;
    }

    private static async Task WriteAsync(HttpResponse response, byte[] data)
    {
        response.ContentLength = data.Length;
        await response.Body.WriteAsync(data);
    }
}
