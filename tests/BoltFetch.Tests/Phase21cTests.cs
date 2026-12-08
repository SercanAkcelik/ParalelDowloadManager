using System.IO.Compression;
using System.Security.Cryptography;
using BoltFetch.Cli;
using BoltFetch.Media.Dash;
using BoltFetch.Media.Tools;
using BoltFetch.Models;
using BoltFetch.Tests.TestServer;
using Spectre.Console;

namespace BoltFetch.Tests;

public sealed class Phase21cTests : IDisposable
{
    private static readonly Uri ManifestUri = new("https://example.test/root/manifest.mpd");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "boltfetch-dash-tests", Guid.NewGuid().ToString("N"));

    public Phase21cTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public void ResolvesLayeredBaseUrlsAndInheritedNumberTemplate()
    {
        var manifest = Parse("""
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT2.5S">
              <BaseURL>../top/</BaseURL>
              <Period><BaseURL>period/</BaseURL>
                <AdaptationSet mimeType="video/mp4"><BaseURL>video/</BaseURL>
                  <SegmentTemplate initialization="$RepresentationID$-$$-init" media="$Number%05d$-$Bandwidth$"
                      startNumber="7" timescale="1000" duration="1000"/>
                  <Representation id="v" bandwidth="2500" width="1280" height="720" codecs="avc1">
                    <BaseURL>h264/</BaseURL><SegmentTemplate startNumber="9"/>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """);
        Assert.Equal(TimeSpan.FromSeconds(2.5), manifest.MediaPresentationDuration);
        var video = Assert.Single(manifest.VideoRepresentations);
        Assert.Equal(("v", 2500L, 1280, 720, "avc1"), (video.Id, video.Bandwidth, video.Width, video.Height, video.Codecs));
        Assert.Equal(new[] { "v-$-init", "00009-2500", "00010-2500", "00011-2500" }.Select(
            name => "/top/period/video/h264/" + name), video.Segments.Select(s => s.Uri.AbsolutePath));
    }

    [Fact]
    public void RepeatsTimelineToNextExplicitStartAndPeriodEnd()
    {
        var manifest = Parse("""
            <MPD mediaPresentationDuration="PT10S"><Period start="PT1S" duration="PT5.5S">
              <AdaptationSet contentType="audio">
                <SegmentTemplate timescale="10" presentationTimeOffset="100" startNumber="4" media="$Time$-$Number$">
                  <SegmentTimeline><S t="100" d="10" r="1"/><S d="10" r="-1"/><S t="140" d="5" r="-1"/></SegmentTimeline>
                </SegmentTemplate>
                <Representation id="a" bandwidth="192000"/>
              </AdaptationSet>
            </Period></MPD>
            """);
        Assert.Equal(new[] { "100-4", "110-5", "120-6", "130-7", "140-8", "145-9", "150-10" },
            Assert.Single(manifest.AudioRepresentations).Segments.Select(s => s.Uri.Segments[^1]));
    }

    [Fact]
    public void ParsesListRangesAndSingleFileWithoutIndexRange()
    {
        var manifest = Parse("""
            <MPD><Period>
              <AdaptationSet contentType="video"><Representation id="v"><BaseURL>/single.mp4</BaseURL>
                <SegmentList><Initialization range="0-3"/><SegmentURL media="/single.mp4" mediaRange="4-7"/>
                  <SegmentURL mediaRange="8-11"/></SegmentList>
              </Representation></AdaptationSet>
              <AdaptationSet contentType="audio"><Representation id="a"><BaseURL>whole.m4a</BaseURL>
                <SegmentBase indexRange="20-99"/>
              </Representation></AdaptationSet>
            </Period></MPD>
            """);
        var video = Assert.Single(manifest.VideoRepresentations);
        Assert.Equal(new DashByteRange?[] { new(0, 4), new(4, 4), new(8, 4) }, video.Segments.Select(s => s.ByteRange));
        Assert.All(video.Segments, s => Assert.Equal("/single.mp4", s.Uri.AbsolutePath));
        Assert.Equal(new DashSegment(new Uri(ManifestUri, "whole.m4a")), Assert.Single(Assert.Single(manifest.AudioRepresentations).Segments));
    }

    [Theory]
    [InlineData("<MPD type='dynamic'/>", DashErrorCode.LiveNotSupported)]
    [InlineData("<MPD><Period/><Period/></MPD>", DashErrorCode.MultiPeriodNotSupported)]
    [InlineData("<MPD><Period><AdaptationSet><ContentProtection/></AdaptationSet></Period></MPD>", DashErrorCode.EncryptionNotSupported)]
    [InlineData("<MPD><Period><AdaptationSet><Representation><ContentProtection/></Representation></AdaptationSet></Period></MPD>", DashErrorCode.EncryptionNotSupported)]
    [InlineData("<!DOCTYPE MPD [<!ENTITY x SYSTEM 'file:///missing'>]><MPD>&x;</MPD>", DashErrorCode.Malformed)]
    [InlineData("<MPD><Period><AdaptationSet contentType='video'><Representation><BaseURL>file:///missing</BaseURL></Representation></AdaptationSet></Period></MPD>", DashErrorCode.Malformed)]
    public void RejectsUnsupportedOrUnsafeManifests(string xml, DashErrorCode code) =>
        Assert.Equal(code, Assert.Throws<DashException>(() => Parse(xml)).Code);

    [Fact]
    public void LimitsUtf8BytesAndExpandedSegments()
    {
        Assert.Equal(DashErrorCode.TooLarge, Assert.Throws<DashException>(() => Parse(new string('ç', 4 * 1024 * 1024 + 1))).Code);
        Assert.Equal(DashErrorCode.TooLarge, Assert.Throws<DashException>(() => Parse("""
            <MPD><Period><AdaptationSet contentType="video"><Representation>
              <SegmentTemplate media="$Number$"><SegmentTimeline><S d="1" r="100000"/></SegmentTimeline></SegmentTemplate>
            </Representation></AdaptationSet></Period></MPD>
            """)).Code);
    }

    [Fact]
    public async Task SelectsTracksAndMuxesOrderedBytesWithExpectedArguments()
    {
        await using var server = await MockDashServer.StartAsync();
        server.FailFirstSegment = true;
        var runner = new FakeRunner();
        var request = Request(server) with { MaxHeight = 720 };
        var updates = new List<DashProgress>();
        var result = await Downloader(runner).DownloadAsync(request, new InlineProgress<DashProgress>(updates.Add));
        Assert.Equal(1, runner.Calls);
        Assert.Equal("mock-ffmpeg.exe", runner.Executable);
        var parts = request.OutputPath + ".dashparts";
        Assert.Equal(new[] { "-hide_banner", "-nostdin", "-y", "-i", Path.Combine(parts, "video.mp4.track"),
            "-i", Path.Combine(parts, "audio.m4a.track"), "-map", "0:v:0", "-map", "1:a:0", "-c", "copy",
            "-movflags", "+faststart", Path.ChangeExtension(request.OutputPath, ".part.mp4") }, runner.Args);
        Assert.Equal(MockDashServer.ExpectedTrack("l"), runner.Video);
        Assert.Equal(MockDashServer.ExpectedTrack("a"), runner.Audio);
        Assert.Equal(runner.Video!.Concat(runner.Audio!), await File.ReadAllBytesAsync(result.OutputPath));
        Assert.Equal(8, result.SegmentCount);
        Assert.Equal(9, server.SegmentRequests.Count);
        Assert.Equal((8, 8, result.BytesWritten), (updates[^1].SegmentsDone, updates[^1].SegmentsTotal, updates[^1].BytesDownloaded));
        Assert.False(Directory.Exists(parts));
        Assert.False(File.Exists(result.OutputPath + ".dash.json"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishesSingleTrackWithoutFfmpeg(bool videoOnly)
    {
        await using var server = await MockDashServer.StartAsync();
        server.VideoOnly = videoOnly;
        server.AudioOnly = !videoOnly;
        var runner = new FakeRunner();
        var result = await new DashDownloader(runner, _ => throw new InvalidOperationException()).DownloadAsync(Request(server));
        Assert.Equal(MockDashServer.ExpectedTrack(videoOnly ? "h" : "a"), await File.ReadAllBytesAsync(result.OutputPath));
        Assert.Equal(0, runner.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DownloadsListRangesOrWholeSegmentBase(bool list)
    {
        await using var server = await MockDashServer.StartAsync();
        server.CustomManifest = "<MPD><Period><AdaptationSet contentType='video'><Representation><BaseURL>/single.mp4</BaseURL>" +
            (list ? "<SegmentList><Initialization range='0-3'/><SegmentURL mediaRange='4-7'/><SegmentURL mediaRange='8-11'/></SegmentList>"
                : "<SegmentBase indexRange='4-7'/>") + "</Representation></AdaptationSet></Period></MPD>";
        var result = await new DashDownloader().DownloadAsync(Request(server));
        Assert.Equal("initSEG1seg2"u8.ToArray(), await File.ReadAllBytesAsync(result.OutputPath));
        var resourceRequests = server.Requests.Where(r => r.Path == "/single.mp4").ToArray();
        if (list)
        {
            Assert.Equal(new[] { "bytes=0-3", "bytes=4-7", "bytes=8-11" }, resourceRequests.Select(r => r.Headers["Range"]));
        }
        else
        {
            Assert.False(Assert.Single(resourceRequests).Headers.ContainsKey("Range"));
        }
    }

    [Fact]
    public async Task RequiresFfmpegBeforeRequestingSegments()
    {
        await using var server = await MockDashServer.StartAsync();
        var runner = new FakeRunner();
        var error = await Assert.ThrowsAsync<DashException>(() => new DashDownloader(runner, _ => null).DownloadAsync(Request(server)));
        Assert.Equal(DashErrorCode.MuxerRequired, error.Code);
        Assert.Empty(server.SegmentRequests);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_directory));
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task MuxFailureCleansPartAndReportsRedactedStderrTail()
    {
        await using var server = await MockDashServer.StartAsync();
        var request = Request(server);
        var error = await Assert.ThrowsAsync<DashException>(() => Downloader(new FakeRunner(1)).DownloadAsync(request));
        Assert.Equal(DashErrorCode.MediaMuxFailed, error.Code);
        Assert.DoesNotContain("line-00", error.Message, StringComparison.Ordinal);
        Assert.Contains("line-05", error.Message, StringComparison.Ordinal);
        Assert.Contains("line-24", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("https://", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("fake-secret", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_directory, error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.ChangeExtension(request.OutputPath, ".part.mp4")));
        Assert.False(File.Exists(request.OutputPath));
        Assert.True(File.Exists(request.OutputPath + ".dash.json"));
    }

    [Fact]
    public async Task ResumeUsesPerTrackCheckpointWithoutStoringUrisOrHeaders()
    {
        await using var server = await MockDashServer.StartAsync();
        var runner = new FakeRunner();
        var request = Request(server) with
        {
            OwnerId = Guid.NewGuid(), Headers = [new("X-Test", "header-secret")], Cookie = "cookie-secret",
        };
        using var cancel = new CancellationTokenSource();
        var downloader = Downloader(runner);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.DownloadAsync(request,
            new InlineProgress<DashProgress>(p => { if (p.SegmentsDone == 5) cancel.Cancel(); }), cancel.Token));
        var before = server.SegmentRequests.Select(r => r.Path).ToArray();
        var json = await File.ReadAllTextAsync(request.OutputPath + ".dash.json");
        Assert.Equal(5, before.Length);
        Assert.Contains(request.OwnerId.Value.ToString(), json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("http", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, runner.Calls);

        var conflict = await Assert.ThrowsAsync<DashException>(() => downloader.DownloadAsync(request with { OwnerId = Guid.NewGuid() }));
        Assert.Equal(DashErrorCode.ResumeConflict, conflict.Code);
        Assert.Equal(before.Length, server.SegmentRequests.Count);
        Assert.Equal(json, await File.ReadAllTextAsync(request.OutputPath + ".dash.json"));

        var result = await downloader.DownloadAsync(request);
        var added = server.SegmentRequests.Skip(before.Length).ToArray();
        Assert.Equal(3, added.Length);
        Assert.All(added, r => Assert.DoesNotContain(r.Path, before));
        Assert.Equal(MockDashServer.ExpectedTrack("h").Concat(MockDashServer.ExpectedTrack("a")),
            await File.ReadAllBytesAsync(result.OutputPath));
    }

    [Fact]
    public async Task CliListsRepresentationsAndDownloadsSelectedVideo()
    {
        await using var server = await MockDashServer.StartAsync();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var context = new CliContext(stdout, stderr, AnsiConsole.Console, hookConsole: false);
        var uri = server.ManifestUri.AbsoluteUri;
        Assert.Equal(ExitCodes.Success, await Program.RunAsync(["dash", uri, "--list", "--proxy", "none"], context));
        Assert.Contains("1920x1080", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("mp4a", stdout.ToString(), StringComparison.Ordinal);
        Assert.Empty(server.SegmentRequests);

        server.VideoOnly = true;
        var path = Path.Combine(_directory, "cli.mp4");
        Assert.Equal(ExitCodes.Success, await Program.RunAsync(
            ["dash", uri, "-o", path, "-c", "2", "--max-height", "720", "--proxy", "none"], context));
        Assert.Equal(MockDashServer.ExpectedTrack("l"), await File.ReadAllBytesAsync(path));
        Assert.Equal(ExitCodes.Usage, await Program.RunAsync(["dash", uri, "-c", "17"], context));
        server.CustomManifest = "<MPD type='dynamic'/>";
        Assert.Equal(ExitCodes.Usage, await Program.RunAsync(["dash", uri, "--list", "--proxy", "none"], context));
        Assert.Contains("Canlı DASH", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DoesNotLeakCustomHeadersToCrossOriginSegmentsAndResolvesRedirectedManifest()
    {
        await using var server = await MockDashServer.StartAsync();
        server.CrossOriginAudio = true;
        var request = Request(server) with
        {
            ManifestUri = new Uri(server.BaseUri, "redirect"),
            Headers = [new("Authorization", "Bearer test"), new("X-Key", "header")], Cookie = "id=test", UserAgent = "TokenUA",
            KeepHeadersOnRedirect = true,
        };
        await Downloader(new FakeRunner()).DownloadAsync(request);
        Assert.Equal(8, server.SegmentRequests.Count);
        Assert.All(server.SegmentRequests.Where(r => r.Path.Contains("/h/", StringComparison.Ordinal)), r =>
        {
            Assert.StartsWith("/media/tracks/", r.Path, StringComparison.Ordinal);
            Assert.Equal("Bearer test", r.Headers["Authorization"]);
            Assert.Equal("id=test", r.Headers["Cookie"]);
            Assert.Equal("header", r.Headers["X-Key"]);
            Assert.Equal("TokenUA", r.Headers["User-Agent"]);
        });
        Assert.All(server.SegmentRequests.Where(r => r.Path.Contains("/a/", StringComparison.Ordinal)), r =>
        {
            Assert.False(r.Headers.ContainsKey("Authorization"));
            Assert.False(r.Headers.ContainsKey("Cookie"));
            Assert.False(r.Headers.ContainsKey("X-Key"));
            Assert.NotEqual("TokenUA", r.Headers["User-Agent"]);
        });
    }

    [Theory]
    [InlineData("declined")]
    [InlineData("checksum")]
    [InlineData("zip-slip")]
    [InlineData("success")]
    public async Task InstallerRequiresConsentAndExtractsOnlyCheckedExecutable(string scenario)
    {
        await using var server = await MockDashServer.StartAsync();
        var executable = "fake local ffmpeg test bytes"u8.ToArray();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "release/bin/ffmpeg.exe", executable);
            WriteEntry(archive, "release/bin/ffprobe.exe", [123]);
            if (scenario == "zip-slip")
            {
                WriteEntry(archive, "release\\..\\..\\escape.txt", [123]);
            }
        }

        var source = new ToolSource(new Uri(server.BaseUri, "test-ffmpeg.zip"), new Uri(server.BaseUri, "checksums.sha256"));
        server.Archive = zip.ToArray();
        var hash = scenario == "checksum" ? new byte[32] : SHA256.HashData(server.Archive);
        server.Checksums = $"{Convert.ToHexString(hash)} *test-ffmpeg.zip\n";
        var installer = new FfmpegInstaller(source, _directory);
        var observed = new Consent(scenario != "declined");
        if (scenario == "declined")
        {
            Assert.Null(await installer.InstallAsync(observed));
            Assert.Empty(server.Requests);
        }
        else if (scenario is "checksum" or "zip-slip")
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => installer.InstallAsync(observed));
            Assert.Equal(2, server.Requests.Count);
        }
        else
        {
            var updates = new List<ToolInstallProgress>();
            var installed = await installer.InstallAsync(observed, new InlineProgress<ToolInstallProgress>(updates.Add));
            Assert.Equal(2, server.Requests.Count);
            Assert.Equal(Path.Combine(_directory, "ffmpeg.exe"), installed);
            Assert.Equal(executable, await File.ReadAllBytesAsync(installed!));
            Assert.Equal(installed, Assert.Single(Directory.EnumerateFileSystemEntries(_directory)));
            Assert.Equal(server.Archive.Length, updates[^1].BytesDownloaded);
        }

        Assert.Equal(source.ArchiveUri, observed.Info!.SourceUrl);
        Assert.Equal("GPL", observed.Info.License);
        Assert.True(observed.Info.ApproxSizeBytes > 0);
        if (scenario != "success")
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(_directory));
        }
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static DashManifest Parse(string xml) => DashManifestParser.Parse(xml, ManifestUri);

    private DashDownloadRequest Request(MockDashServer server) => new()
    {
        ManifestUri = server.ManifestUri, OutputPath = Path.Combine(_directory, "output space.mp4"), Connections = 1, Proxy = ProxySettings.None,
    };

    private static DashDownloader Downloader(FakeRunner runner) => new(runner, _ => "mock-ffmpeg.exe");

    private static void WriteEntry(ZipArchive archive, string name, byte[] bytes)
    {
        using var output = archive.CreateEntry(name).Open();
        output.Write(bytes);
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class FakeRunner(int exitCode = 0) : IProcessRunner
    {
        public int Calls { get; private set; }
        public string? Executable { get; private set; }
        public string[]? Args { get; private set; }
        public byte[]? Video { get; private set; }
        public byte[]? Audio { get; private set; }

        public async Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken token)
        {
            Calls++;
            Executable = exe;
            Args = args.ToArray();
            Video = await File.ReadAllBytesAsync(args[4], token);
            Audio = await File.ReadAllBytesAsync(args[6], token);
            await File.WriteAllBytesAsync(args[^1], Video.Concat(Audio).ToArray(), token);
            for (var i = 0; i < 25; i++)
            {
                stderrLine?.Invoke($"line-{i:D2} {args[4]} https://example.test/example?token=fake-secret");
            }

            return new ProcessResult(exitCode);
        }
    }

    private sealed record ToolSource(Uri ArchiveUri, Uri ChecksumsUri) : IToolSource;

    private sealed class Consent(bool approved) : IToolInstallConsent
    {
        public ToolInstallInfo? Info { get; private set; }

        public Task<bool> ConfirmAsync(ToolInstallInfo info, CancellationToken cancellationToken)
        {
            Info = info;
            return Task.FromResult(approved);
        }
    }
}
