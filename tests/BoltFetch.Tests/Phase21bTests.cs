using System.Diagnostics;
using System.Globalization;
using System.Text;
using BoltFetch.Cli;
using BoltFetch.Media.Hls;
using BoltFetch.Models;
using BoltFetch.Tests.TestServer;
using Spectre.Console;

namespace BoltFetch.Tests;

public sealed class Phase21bTests : IDisposable
{
    private static readonly Uri PlaylistUri = new("https://example.test/path/list.m3u8");
    private const string SecretCookie = "session=hls-cookie-secret";
    private const string SecretHeader = "hls-header-secret";
    private readonly string _directory = Directory.CreateTempSubdirectory("boltfetch-hls-").FullName;

    [Fact]
    public void Parser_reads_master_attributes_and_renditions()
    {
        var master = Assert.IsType<HlsMasterPlaylist>(HlsPlaylistParser.Parse("""
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="a",NAME="Stereo, AAC",LANGUAGE="tr",DEFAULT=YES
            #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="s",NAME="Türkçe",URI="../sub.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=800,AVERAGE-BANDWIDTH=500,RESOLUTION=1280x720,CODECS="avc1.100,mp4a.40.2",AUDIO="a",FRAME-RATE=29.970
            variant.m3u8
            """, PlaylistUri));

        var variant = Assert.Single(HlsVariantSelector.ListVariants(master));
        Assert.Equal(variant, HlsVariantSelector.Select(master, 720));
        Assert.Equal(new Uri("https://example.test/path/variant.m3u8"), variant.Uri);
        Assert.Equal(800, variant.Bandwidth);
        Assert.Equal(500, variant.AverageBandwidth);
        Assert.Equal(1280, variant.Width);
        Assert.Equal(720, variant.Height);
        Assert.Equal("avc1.100,mp4a.40.2", variant.Codecs);
        Assert.Equal("a", variant.AudioGroup);
        Assert.Equal(29.970, variant.FrameRate);
        Assert.Equal(new HlsRendition(HlsRenditionType.Audio, "a", "Stereo, AAC", "tr", true, null), master.Renditions[0]);
        Assert.Equal(new Uri("https://example.test/sub.m3u8"), master.Renditions[1].Uri);
    }

    [Fact]
    public void Parser_resolves_ranges_keys_maps_and_discontinuities()
    {
        var media = Assert.IsType<HlsMediaPlaylist>(HlsPlaylistParser.Parse("""
            #EXTM3U
            #EXT-X-TARGETDURATION:8
            #EXT-X-PLAYLIST-TYPE:VOD
            #EXT-X-MEDIA-SEQUENCE:123
            #EXT-X-MAP:URI="../init",BYTERANGE="10@1"
            #EXT-X-KEY:METHOD=AES-128,URI="../key",IV=0xAbC,KEYFORMAT="identity"
            #EXTINF:4.25,
            #EXT-X-BYTERANGE:8@14
            media
            #EXT-X-DISCONTINUITY
            #EXT-X-KEY:METHOD=NONE
            #EXTINF:4,
            #EXT-X-BYTERANGE:5
            media
            #EXT-X-ENDLIST
            """, PlaylistUri));

        Assert.Equal("VOD", media.PlaylistType);
        Assert.Equal(8, media.TargetDuration);
        Assert.Empty(HlsVariantSelector.ListVariants(media));
        var first = media.Segments[0];
        var second = media.Segments[1];
        Assert.Equal(4.25, first.Duration);
        Assert.Equal(123UL, first.Sequence);
        Assert.Equal(124UL, second.Sequence);
        Assert.Equal(new HlsByteRange(14, 8), first.ByteRange);
        Assert.Equal(new HlsByteRange(22, 5), second.ByteRange);
        Assert.Equal(new Uri("https://example.test/path/media"), first.Uri);
        Assert.Equal(new HlsKey(new Uri("https://example.test/key"), new string('0', 29) + "ABC"), first.Key);
        Assert.Null(second.Key);
        Assert.True(second.Discontinuity);
        Assert.Equal(new HlsMap(new Uri("https://example.test/init"), new HlsByteRange(1, 10), null), second.Map);
        Assert.Equal(".mp4", HlsDownloader.SuggestExtension(media));
    }

    [Theory]
    [InlineData("hello", HlsErrorCode.NotPlaylist)]
    [InlineData("#EXTM3U\n#EXTINF:1,\nx", HlsErrorCode.LiveStreamNotSupported)]
    [InlineData("#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES-CTR,URI=\"k\"", HlsErrorCode.EncryptionNotSupported)]
    [InlineData("#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\",KEYFORMAT=\"com.example\"", HlsErrorCode.EncryptionNotSupported)]
    [InlineData("#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\",IV=ABC", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\"\n#EXT-X-MAP:URI=\"init\"", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXTINF:1,\nfile:///tmp/x\n#EXT-X-ENDLIST", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXTINF:1,\n#EXT-X-BYTERANGE:2@9223372036854775807\nx", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXTINF:1,\n#EXT-X-BYTERANGE:1@0\na\n#EXTINF:1,\n#EXT-X-BYTERANGE:1\nb", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:18446744073709551615\n#EXTINF:1,\na\n#EXTINF:1,\nb", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=999999999999999999999\nx", HlsErrorCode.Malformed)]
    [InlineData("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=5,CODECS=\"abc\nx", HlsErrorCode.Malformed)]
    public void Parser_reports_typed_errors(string playlist, HlsErrorCode expected)
    {
        Assert.Equal(expected, Assert.Throws<HlsException>(() => HlsPlaylistParser.Parse(playlist, PlaylistUri)).Code);
    }

    [Fact]
    public void Parser_limits_playlist_bytes_lines_and_segment_count()
    {
        var many = new StringBuilder("#EXTM3U\n");
        for (var i = 0; i <= HlsPlaylistParser.MaxSegments; i++)
        {
            many.Append("#EXTINF:1,\nx\n");
        }

        foreach (var playlist in new[]
        {
            "#EXTM3U\n" + new string('ö', HlsPlaylistParser.MaxPlaylistBytes / 2),
            "#EXTM3U\n#" + new string('x', HlsPlaylistParser.MaxLineLength),
            many.Append("#EXT-X-ENDLIST").ToString(),
        })
        {
            Assert.Equal(HlsErrorCode.TooLarge,
                Assert.Throws<HlsException>(() => HlsPlaylistParser.Parse(playlist, PlaylistUri)).Code);
        }
    }

    [Theory]
    [InlineData("plain", false)]
    [InlineData("aes", false)]
    [InlineData("explicit", false)]
    [InlineData("range", false)]
    [InlineData("map", true)]
    [InlineData("encrypted-map", true)]
    [InlineData("retry", false)]
    [InlineData("retry429", false)]
    public async Task Downloads_expected_plaintext_and_cleans_up(string profile, bool withMap)
    {
        await using var server = await MockHlsServer.StartAsync();
        var request = Request(server, profile);
        var watch = Stopwatch.StartNew();
        var result = await new HlsDownloader().DownloadAsync(request);

        Assert.Equal(MockHlsServer.SegmentCount, result.SegmentCount);
        Assert.Equal(MockHlsServer.Expected(withInit: withMap), await File.ReadAllBytesAsync(result.OutputPath));
        Assert.Equal(new FileInfo(result.OutputPath).Length, result.BytesWritten);
        Assert.Single(Directory.EnumerateFileSystemEntries(_directory));
        if (profile is "aes" or "explicit" or "encrypted-map")
        {
            Assert.Single(server.Requests, request => request.PathAndQuery == "/key");
        }

        if (profile is "retry" or "retry429")
        {
            Assert.Equal(2, server.Requests.Count(request => request.PathAndQuery.StartsWith($"/{profile}/0?", StringComparison.Ordinal)));
        }

        if (profile == "retry429")
        {
            Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(950));
        }

        if (profile == "range")
        {
            var ranges = server.Requests.Where(request => request.PathAndQuery == "/pack")
                .Select(request => Assert.Single(request.Headers["Range"]));
            var expected = Enumerable.Range(0, MockHlsServer.SegmentCount).Select(index => string.Create(
                CultureInfo.InvariantCulture, $"bytes={index * MockHlsServer.SegmentLength}-{(index + 1) * MockHlsServer.SegmentLength - 1}"));
            Assert.Equal(expected.Order(), ranges.Order());
        }
    }

    [Theory]
    [InlineData("live", HlsErrorCode.LiveStreamNotSupported)]
    [InlineData("drm", HlsErrorCode.EncryptionNotSupported)]
    [InlineData("audio", HlsErrorCode.SeparateAudioRequiresMuxer)]
    [InlineData("short-key", HlsErrorCode.InvalidEncryption)]
    [InlineData("ignores-range", HlsErrorCode.RangeNotHonored)]
    [InlineData("wrong-range", HlsErrorCode.RangeNotHonored)]
    [InlineData("short-range", HlsErrorCode.RangeNotHonored)]
    [InlineData("map-change", HlsErrorCode.UnsupportedMapChange)]
    public async Task Rejects_unsupported_or_incorrect_responses(string profile, HlsErrorCode expected)
    {
        await using var server = await MockHlsServer.StartAsync();
        var request = Request(server, profile);
        var error = await Assert.ThrowsAsync<HlsException>(() => new HlsDownloader(findFfmpeg: _ => null).DownloadAsync(request)); // ffmpeg bulunamaz: gerçek ffmpeg asla çalışmaz
        Assert.Equal(expected, error.Code);
        Assert.False(File.Exists(request.OutputPath));
    }

    [Fact]
    public async Task Selects_max_bandwidth_by_default_and_honors_height_limit()
    {
        await using var server = await MockHlsServer.StartAsync();
        var downloader = new HlsDownloader();
        var request = Request(server, "master");
        var variants = await downloader.ListVariantsAsync(request);
        Assert.Equal(new int?[] { 1080, 720 }, variants.Select(variant => variant.Height));
        Assert.Single(server.Requests, hit => hit.PathAndQuery == "/master.m3u8");
        Assert.Single(server.Requests);

        var high = await downloader.DownloadAsync(request);
        Assert.Equal(server.Playlist("hi"), high.VariantUri);
        Assert.Equal(MockHlsServer.Expected(revision: 1), await File.ReadAllBytesAsync(high.OutputPath));

        var low = await downloader.DownloadAsync(request with { MaxHeight = 720, OutputPath = Path.Combine(_directory, "lo.ts") });
        Assert.Equal(server.Playlist("lo"), low.VariantUri);
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(low.OutputPath));

        var error = await Assert.ThrowsAsync<HlsException>(() => downloader.DownloadAsync(request with { MaxHeight = 240 }));
        Assert.Equal(HlsErrorCode.NoMatchingVariant, error.Code);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Cancellation_resumes_only_matching_parts(bool changedPlaylist, bool damagedPart)
    {
        await using var server = await MockHlsServer.StartAsync();
        using var cancel = new CancellationTokenSource();
        var request = Request(server, "aes") with { Connections = 1 };
        const int finished = 2;
        var firstProgress = new InlineProgress(value =>
        {
            if (value.SegmentsDone == finished)
            {
                cancel.Cancel();
            }
        });

        var downloader = new HlsDownloader();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.DownloadAsync(request, firstProgress, cancel.Token));
        Assert.Equal(finished, CountSegments(server));
        Assert.False(File.Exists(request.OutputPath));
        var stateFile = request.OutputPath + ".hls.json";
        var stateText = await File.ReadAllTextAsync(stateFile);
        Assert.DoesNotContain(SecretCookie, stateText);
        Assert.DoesNotContain(SecretHeader, stateText);
        Assert.DoesNotContain("Cookie", stateText);
        Assert.DoesNotContain("X-Secret", stateText);
        Assert.DoesNotContain(Encoding.UTF8.GetString(MockHlsServer.Key), stateText);
        Assert.DoesNotContain(Convert.ToHexString(MockHlsServer.Key), stateText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(MockHlsServer.Key), stateText);
        Assert.DoesNotContain("/key", stateText);

        var partPath = Path.Combine(request.OutputPath + ".hlsparts", "00001.seg");
        Assert.Equal(MockHlsServer.Segment(0), await File.ReadAllBytesAsync(partPath));
        if (damagedPart)
        {
            await File.WriteAllBytesAsync(partPath, [0]);
        }

        if (changedPlaylist)
        {
            server.ChangePlaylist();
        }

        var progress = new List<HlsProgress>();
        var result = await downloader.DownloadAsync(request, new InlineProgress(progress.Add));
        var resumed = changedPlaylist ? 0 : finished - (damagedPart ? 1 : 0);
        Assert.Equal(MockHlsServer.SegmentCount + finished - resumed, CountSegments(server));
        Assert.Equal(resumed, progress[0].SegmentsDone);
        Assert.Equal(resumed * MockHlsServer.SegmentLength, progress[0].BytesDownloaded);
        Assert.Equal(MockHlsServer.SegmentCount, progress[^1].SegmentsDone);
        Assert.Equal(result.BytesWritten, progress[^1].EstimatedTotalBytes);
        Assert.Equal(MockHlsServer.Expected(revision: changedPlaylist ? 1 : 0), await File.ReadAllBytesAsync(result.OutputPath));
        Assert.False(File.Exists(stateFile));
        Assert.False(Directory.Exists(request.OutputPath + ".hlsparts"));
    }

    [Theory]
    [InlineData("cdn", false, false)]
    [InlineData("cdn", true, false)]
    [InlineData("redirect", false, false)]
    [InlineData("redirect", true, true)]
    [InlineData("same-redirect", false, true)]
    public async Task Custom_headers_and_cookie_follow_origin_policy(string profile, bool keepOnRedirect, bool expectedOnBody)
    {
        await using var server = await MockHlsServer.StartAsync();
        var request = Request(server, profile) with { KeepHeadersOnRedirect = keepOnRedirect };
        await new HlsDownloader().DownloadAsync(request);
        var playlist = Assert.Single(server.Requests, hit => hit.PathAndQuery.EndsWith(".m3u8", StringComparison.Ordinal));
        Assert.Equal(SecretHeader, Assert.Single(playlist.Headers["X-Secret"]));
        Assert.Equal(SecretCookie, Assert.Single(playlist.Headers["Cookie"]));
        var prefix = profile == "cdn" ? "/cdn/" : "/plain/";
        var bodyRequests = server.Requests.Where(hit => hit.PathAndQuery.StartsWith(prefix, StringComparison.Ordinal) || hit.PathAndQuery == "/key").ToArray();
        Assert.Equal(MockHlsServer.SegmentCount + (profile == "cdn" ? 1 : 0), bodyRequests.Length);
        foreach (var hit in bodyRequests)
        {
            Assert.Equal(expectedOnBody, hit.Headers.ContainsKey("X-Secret"));
            Assert.Equal(expectedOnBody, hit.Headers.ContainsKey("Cookie"));
            Assert.Equal(expectedOnBody ? "HlsTest/1.0" : BoltFetch.Engine.UserAgentPolicy.Default,
                Assert.Single(hit.Headers["User-Agent"]));
        }
    }

    [Fact]
    public async Task Existing_output_is_preserved()
    {
        await using var server = await MockHlsServer.StartAsync();
        var request = Request(server, "plain");
        await File.WriteAllBytesAsync(request.OutputPath, [1, 2, 3]);
        await Assert.ThrowsAsync<IOException>(() => new HlsDownloader().DownloadAsync(request));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(request.OutputPath));
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Cli_lists_selects_and_downloads_with_network_options()
    {
        await using var server = await MockHlsServer.StartAsync();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var ctx = new CliContext(stdout, stderr, AnsiConsole.Console, hookConsole: false);
        var uri = server.Playlist("master").AbsoluteUri;
        Assert.Equal(ExitCodes.Success, await Program.RunAsync(["hls", uri, "--list", "--proxy", "none"], ctx));
        Assert.Contains("1920x1080", stdout.ToString());
        Assert.Contains("1280x720", stdout.ToString());
        Assert.Single(server.Requests);

        var path = Path.Combine(_directory, "cli.ts");
        Assert.Equal(ExitCodes.Success, await Program.RunAsync(
            ["hls", uri, "-o", path, "-c", "2", "--max-height", "720", "-H", "X-Secret: demo", "--cookie", "hello=1"], ctx));
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(path));
        var request = Assert.Single(server.Requests, hit => hit.PathAndQuery == "/lo.m3u8");
        Assert.Equal("demo", Assert.Single(request.Headers["X-Secret"]));
        Assert.Equal("hello=1", Assert.Single(request.Headers["Cookie"]));
        Assert.Equal(ExitCodes.Usage, await Program.RunAsync(["hls", uri, "-c", "17"], ctx));
        Assert.Equal(ExitCodes.Network, await Program.RunAsync(["hls", server.Playlist("live").AbsoluteUri], ctx));
        Assert.Contains("ENDLIST", stderr.ToString());
    }

    private static int CountSegments(MockHlsServer server) =>
        server.Requests.Count(request => request.PathAndQuery.StartsWith("/aes/", StringComparison.Ordinal));

    private HlsDownloadRequest Request(MockHlsServer server, string profile) => new()
    {
        PlaylistUri = server.Playlist(profile),
        OutputPath = Path.Combine(_directory, "video.ts"),
        Proxy = ProxySettings.None,
        UserAgent = "HlsTest/1.0",
        Headers = [new("X-Secret", SecretHeader)],
        Cookie = SecretCookie,
    };

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private sealed class InlineProgress(Action<HlsProgress> report) : IProgress<HlsProgress>
    {
        public void Report(HlsProgress value) => report(value);
    }
}
