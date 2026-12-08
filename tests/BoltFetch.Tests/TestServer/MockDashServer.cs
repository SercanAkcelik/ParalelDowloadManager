using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BoltFetch.Tests.TestServer;

internal sealed class MockDashServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();
    private int _faults;

    private MockDashServer(WebApplication app) => _app = app;

    public Uri BaseUri { get; private set; } = null!;
    public Uri ManifestUri => new(BaseUri, "manifest.mpd?token=manifest-secret");
    public IReadOnlyList<RecordedRequest> Requests => _requests.ToArray();
    public IReadOnlyList<RecordedRequest> SegmentRequests => Requests.Where(r =>
        r.Path.StartsWith("/tracks/", StringComparison.Ordinal) || r.Path.StartsWith("/media/tracks/", StringComparison.Ordinal)).ToArray();
    public bool VideoOnly { get; set; }
    public bool AudioOnly { get; set; }
    public bool CrossOriginAudio { get; set; }
    public bool FailFirstSegment { get; set; }
    public string? CustomManifest { get; set; }
    public byte[] Archive { get; set; } = [];
    public string Checksums { get; set; } = string.Empty;

    public static async Task<MockDashServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var server = new MockDashServer(app);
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

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    public static byte[] ExpectedTrack(string id) => Enumerable.Range(0, 4).SelectMany(index => Segment(id, index)).ToArray();

    private static byte[] Segment(string id, int index) => DeterministicContent.Create(id[0] + index * 13, 31 + index);

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        var response = context.Response;
        var path = request.Path.Value!;
        _requests.Enqueue(new RecordedRequest(path, request.QueryString.Value,
            request.Headers.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase)));

        switch (path)
        {
            case "/stream-dash": // uzantısız ama DASH içerik türü (içerik türüyle algılama testi)
                response.ContentType = "application/dash+xml";
                await response.WriteAsync(CustomManifest ?? CreateManifest());
                return;
            case "/redirect":
                response.Redirect("/media/manifest.mpd");
                return;
            case "/manifest.mpd":
            case "/media/manifest.mpd":
                await response.WriteAsync(CustomManifest ?? CreateManifest());
                return;
            case "/checksums.sha256":
                await response.WriteAsync(Checksums);
                return;
            case "/test-ffmpeg.zip":
                await response.Body.WriteAsync(Archive);
                return;
            case "/single.mp4":
                var data = "initSEG1seg2"u8.ToArray();
                if (request.Headers.Range.ToString() is { Length: > 0 } value)
                {
                    var limits = value[6..].Split('-');
                    var start = int.Parse(limits[0], System.Globalization.CultureInfo.InvariantCulture);
                    var end = int.Parse(limits[1], System.Globalization.CultureInfo.InvariantCulture);
                    response.StatusCode = 206;
                    response.Headers.ContentRange = $"bytes {start}-{end}/{data.Length}";
                    data = data[start..(end + 1)];
                }

                response.ContentLength = data.Length;
                await response.Body.WriteAsync(data);
                return;
        }

        var parts = path.Split('/');
        if (parts.Length >= 4 && parts[^3] == "tracks")
        {
            if (FailFirstSegment && Interlocked.Increment(ref _faults) == 1)
            {
                response.StatusCode = 429;
                response.Headers.RetryAfter = "0";
                return;
            }

            var index = parts[^1] == "init" ? 0 : int.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture);
            var segment = Segment(parts[^2], index);
            response.ContentLength = segment.Length;
            await response.Body.WriteAsync(segment);
            return;
        }

        response.StatusCode = 404;
    }

    private string CreateManifest()
    {
        var video = AudioOnly ? "" : """
            <AdaptationSet contentType="video">
              <SegmentTemplate duration="1" initialization="tracks/$RepresentationID$/init?secret=init-secret"
                media="tracks/$RepresentationID$/$Number$?secret=segment-secret"/>
              <Representation id="h" bandwidth="3000" width="1920" height="1080" codecs="avc1"/>
              <Representation id="l" bandwidth="2000" width="1280" height="720" codecs="avc1"/>
            </AdaptationSet>
            """;
        var audioBase = CrossOriginAudio ? new UriBuilder(BaseUri) { Host = "localhost" }.Uri.AbsoluteUri : "";
        var audio = VideoOnly ? "" : $"""
            <AdaptationSet mimeType="audio/mp4">
              <SegmentTemplate duration="1" initialization="{audioBase}tracks/$RepresentationID$/init"
                media="{audioBase}tracks/$RepresentationID$/$Number$"/>
              <Representation id="a" bandwidth="200" codecs="mp4a"/>
              <Representation id="s" bandwidth="100" codecs="mp4a"/>
            </AdaptationSet>
            """;
        return $"""
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT3S">
              <Period>{video}{audio}</Period>
            </MPD>
            """;
    }

    public sealed record RecordedRequest(string Path, string? Query, IReadOnlyDictionary<string, string> Headers);
}
