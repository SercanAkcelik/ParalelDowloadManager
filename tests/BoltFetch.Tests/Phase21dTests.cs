using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using BoltFetch.Cli;
using BoltFetch.Media.Tools;
using BoltFetch.Media.YtDlp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace BoltFetch.Tests;

public sealed class Phase21dTests : IDisposable
{
    private static readonly Uri VideoUrl = new("https://video.example.test/watch?v=sample&token=fixture-secret");
    private const string VideoJson = """
        {
          "id": "sample",
          "title": "Örnek kayıt",
          "duration": 93.5,
          "uploader": "Örnek Kanal",
          "is_live": false,
          "ignored": {"arbitrary": [1, 2, 3]},
          "formats": [
            {"format_id":"140","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2","protocol":"https","filesize":1530000},
            {"format_id":"22","ext":"mp4","vcodec":"avc1.64001F","acodec":"mp4a.40.2","width":1280,"height":720,"fps":30,"tbr":1450.5},
            {"format_id":"137","ext":"mp4","vcodec":"avc1.640028","acodec":"none","width":1920,"height":1080,"fps":30,"filesize_approx":27500000,"protocol":"https"}
          ]
        }
        """;
    private readonly string _directory = Directory.CreateTempSubdirectory("BoltFetch-21d-").FullName;

    [Fact]
    public async Task InfoParsesMetadataAndBuildsChoicesFromRankedFormats()
    {
        var runner = new FakeRunner { Stdout = VideoJson.Split('\n') };
        var client = new YtDlpClient("fake-yt-dlp.exe", runner);
        var ffmpeg = Path.Combine(_directory, "ffmpeg dir", "ffmpeg.exe");

        var info = await client.GetInfoAsync(VideoUrl, new(ffmpeg));

        Assert.Equal("sample", info.Id);
        Assert.Equal("Örnek kayıt", info.Title);
        Assert.Equal(93.5, info.Duration);
        Assert.Equal("Örnek Kanal", info.Uploader);
        Assert.False(info.IsLive);
        Assert.Collection(Assert.IsType<YtDlpFormat[]>(info.Formats),
            format => Assert.Equal(new("140", "m4a", "none", "mp4a.40.2", null, null, null, null, 1530000, null, "https"), format),
            format => Assert.Equal(new("22", "mp4", "avc1.64001F", "mp4a.40.2", 1280, 720, 30, 1450.5, null, null, null), format),
            format => Assert.Equal(new("137", "mp4", "avc1.640028", "none", 1920, 1080, 30, null, null, 27500000, "https"), format));
        Assert.Equal(
        [
            new("En iyi (video+ses)", "bv*+ba/b", true),
            new("1080p", "bv*[height<=1080]+ba/b[height<=1080]", true),
            new("720p", "bv*[height<=720]+ba/b[height<=720]", false),
            new("Yalnız ses (m4a)", "ba[ext=m4a]/ba", false),
        ], YtDlpClient.BuildChoices(info));
        Assert.Equal("fake-yt-dlp.exe", runner.Executable);
        Assert.Equal(["-J", "--no-playlist", "--no-warnings", "--ignore-config", "--ffmpeg-location", ffmpeg,
            "--", VideoUrl.AbsoluteUri], Assert.Single(runner.Calls));
    }

    [Fact]
    public async Task InfoRejectsLiveVideo()
    {
        var client = new YtDlpClient("fake.exe", new FakeRunner { Stdout = ["""{"id":"live","is_live":true}"""] });
        var error = await Assert.ThrowsAsync<YtDlpException>(() => client.GetInfoAsync(VideoUrl, new()));
        Assert.Equal(YtDlpErrorCode.LiveNotSupported, error.Code);
    }

    [Fact]
    public async Task InfoCapsUtf8OutputBeforeParsing()
    {
        var output = new string('ü', YtDlpClient.MaxInfoBytes / 2);
        var client = new YtDlpClient("fake.exe", new FakeRunner { Stdout = [output] });
        var error = await Assert.ThrowsAsync<YtDlpException>(() => client.GetInfoAsync(VideoUrl, new()));
        Assert.Equal(YtDlpErrorCode.Failed, error.Code);
        Assert.Contains("boyut sınırını", error.Message);
    }

    [Fact]
    public async Task DownloadReportsProgressAndPreservesArgumentBoundaries()
    {
        var output = Path.Combine(_directory, "50% örnek & video");
        var runner = new FakeRunner
        {
            Stdout = ["BF 128 NA 256 1200.5", "BF 256 256 NA NA", "BF malformed", output + ".mp4"],
        };
        var client = new YtDlpClient("fake.exe", runner);
        var progress = new List<YtDlpProgress>();
        const string selector = "bv*[height<=720]+ba/b";
        var ffmpeg = Path.Combine(_directory, "ffmpeg with spaces.exe");

        var result = await client.DownloadAsync(VideoUrl, selector, output, new(ffmpeg, MergeToMp4: true),
            new InlineProgress<YtDlpProgress>(progress.Add));

        Assert.Equal(output + ".mp4", result);
        Assert.Equal([new(128, null, 256, 1200.5), new(256, 256, null, null)], progress);
        Assert.Equal(["--no-playlist", "--ignore-config", "--newline", "--no-colors", "--progress", "--no-simulate",
            "--progress-template", "download:BF %(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s %(progress.speed)s",
            "--print", "after_move:filepath", "-f", selector, "-o", output.Replace("%", "%%") + ".%(ext)s",
            "--ffmpeg-location", ffmpeg, "--merge-output-format", "mp4", "--", VideoUrl.AbsoluteUri],
            Assert.Single(runner.Calls));
    }

    [Theory]
    [InlineData("--exec=example")]
    [InlineData("file:///C:/example.mp4")]
    [InlineData("ftp://video.example.test/watch")]
    public async Task InvalidUrlNeverStartsRunner(string address)
    {
        var runner = new FakeRunner();
        var client = new YtDlpClient("fake.exe", runner);
        var url = new Uri(address, UriKind.RelativeOrAbsolute);

        await Assert.ThrowsAsync<ArgumentException>("url", () => client.GetInfoAsync(url, new()));
        await Assert.ThrowsAsync<ArgumentException>("url", () => client.DownloadAsync(url, "ba", "sample", new(), null));

        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData("file:///C:/sample.mp4")]
    [InlineData("not-a-url")]
    public async Task CliRejectsInvalidUrlDuringParsing(string address)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error, AnsiConsole.Console, hookConsole: false);

        Assert.Equal(ExitCodes.Usage, await Program.RunAsync(["ytdlp", address], context));
        Assert.Contains("Yalnız HTTP ve HTTPS", error.ToString());
    }

    [Theory]
    [InlineData("Sign in to confirm you’re not a bot", YtDlpErrorCode.SignInRequired)]
    [InlineData("This video is age-restricted", YtDlpErrorCode.SignInRequired)]
    [InlineData("Private video", YtDlpErrorCode.Unavailable)]
    [InlineData("Video unavailable", YtDlpErrorCode.Unavailable)]
    [InlineData("This video is DRM protected", YtDlpErrorCode.DrmProtected)]
    [InlineData("HTTP Error 429: Too Many Requests", YtDlpErrorCode.RateLimited)]
    [InlineData("unexpected failure", YtDlpErrorCode.Failed)]
    public async Task ErrorsAreClassifiedFromStderrTailWithoutLeakingUrls(string reason, YtDlpErrorCode code)
    {
        var stderr = Enumerable.Repeat("Earlier line mentions DRM", 20)
            .Concat(Enumerable.Repeat("diagnostic", 19))
            .Append($"ERROR: {reason} {VideoUrl}");
        var client = new YtDlpClient("fake.exe", new FakeRunner { ExitCode = 1, Stderr = stderr });

        var error = await Assert.ThrowsAsync<YtDlpException>(() => client.GetInfoAsync(VideoUrl, new()));

        Assert.Equal(code, error.Code);
        Assert.DoesNotContain(VideoUrl.Host, error.ToString());
        Assert.DoesNotContain("fixture-secret", error.ToString());
    }

    [Fact]
    public async Task CancellationReachesRunnerAndRepeatedDownloadUsesSameArguments()
    {
        var runner = new FakeRunner { WaitForCancellation = true };
        var client = new YtDlpClient("fake.exe", runner);
        var output = Path.Combine(_directory, "paused video");
        var part = output + ".mp4.part";
        await File.WriteAllTextAsync(part, "partial fixture");
        using var cancel = new CancellationTokenSource();

        var download = client.DownloadAsync(VideoUrl, "ba", output, new(), null, cancel.Token);
        Assert.False(download.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
        Assert.Equal(cancel.Token, runner.Token);
        Assert.True(File.Exists(part));

        runner.WaitForCancellation = false;
        runner.Stdout = [output + ".mp4"];
        Assert.Equal(output + ".mp4", await client.DownloadAsync(VideoUrl, "ba", output, new(), null));
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(runner.Calls[0], runner.Calls[1]);
    }

    [Fact]
    public async Task VersionUsesInjectedRunnerAndConfiguredExecutableTakesPrecedence()
    {
        var executable = Path.Combine(_directory, "configured.exe");
        await File.WriteAllTextAsync(executable, "fixture");
        Assert.Equal(executable, YtDlpLocator.Find(executable));
        Assert.Equal("2026.10.01", await YtDlpLocator.GetVersionAsync(executable, new VersionRunner(executable)));
    }

    [Theory]
    [InlineData("2026.10.08", true)]
    [InlineData("2026.10.09", false)]
    [InlineData("2026.10.10", false)]
    [InlineData("2026.12.09", false)]
    [InlineData("2026.02.30", false)]
    [InlineData("unknown", false)]
    [InlineData(null, false)]
    public void StaleVersionRequiresMoreThanSixtyDays(string? version, bool expected) =>
        Assert.Equal(expected, YtDlpLocator.IsStale(version, new DateOnly(2026, 12, 8)));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallerAndUpdaterMakeNoRequestWithoutConsent(bool update)
    {
        var (app, source, requests) = await StartToolSourceAsync(false);
        await using var server = app;
        var installer = new YtDlpInstaller(source, _directory);
        var consent = new Consent(false);

        Assert.Null(update ? await installer.UpdateAsync(consent) : await installer.InstallAsync(consent));
        Assert.Empty(requests);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_directory));
        var info = Assert.IsType<ToolInstallInfo>(consent.Info);
        Assert.Equal("yt-dlp", info.Name);
        Assert.Equal(source.ArchiveUri, info.SourceUrl);
        Assert.True(info.ApproxSizeBytes > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MismatchedHashLeavesDestinationUntouched(bool update)
    {
        var (app, source, requests) = await StartToolSourceAsync(true);
        await using var server = app;
        var installer = new YtDlpInstaller(source, _directory);
        var destination = Path.Combine(_directory, "yt-dlp.exe");
        if (update)
        {
            await File.WriteAllTextAsync(destination, "old fixture");
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => update
            ? installer.UpdateAsync(new Consent(true)) : installer.InstallAsync(new Consent(true)));

        Assert.Equal(["/SHA2-256SUMS", "/yt-dlp.exe"], requests);
        if (update)
        {
            Assert.Equal("old fixture", await File.ReadAllTextAsync(destination));
            Assert.Equal(destination, Assert.Single(Directory.EnumerateFileSystemEntries(_directory)));
        }
        else
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(_directory));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidatedInstallAndUpdatePublishOnlyTheExecutable(bool update)
    {
        var (app, source, requests) = await StartToolSourceAsync(false);
        await using var server = app;
        var installer = new YtDlpInstaller(source, _directory);
        var destination = Path.Combine(_directory, "yt-dlp.exe");
        if (update)
        {
            await File.WriteAllTextAsync(destination, "old fixture");
        }

        var progress = new List<ToolInstallProgress>();
        var reporter = new InlineProgress<ToolInstallProgress>(progress.Add);
        var result = update ? await installer.UpdateAsync(new Consent(true), reporter) : await installer.InstallAsync(new Consent(true), reporter);

        Assert.Equal(["/SHA2-256SUMS", "/yt-dlp.exe"], requests);
        Assert.Equal(destination, result);
        Assert.Equal("synthetic tool contents", await File.ReadAllTextAsync(destination));
        Assert.Equal(destination, Assert.Single(Directory.EnumerateFileSystemEntries(_directory)));
        Assert.Equal((long)"synthetic tool contents"u8.Length, progress[^1].BytesDownloaded);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static async Task<(WebApplication App, ToolSource Source, ConcurrentQueue<string> Requests)> StartToolSourceAsync(bool mismatch)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var requests = new ConcurrentQueue<string>();
        var executable = "synthetic tool contents"u8.ToArray();
        var hash = Convert.ToHexString(mismatch ? new byte[32] : SHA256.HashData(executable));
        app.Run(async context =>
        {
            var path = context.Request.Path.Value!;
            requests.Enqueue(path);
            switch (path)
            {
                case "/SHA2-256SUMS":
                    await context.Response.WriteAsync($"{hash}  other.exe\n{hash}  yt-dlp.exe\n");
                    break;
                case "/yt-dlp.exe":
                    context.Response.ContentLength = executable.Length;
                    await context.Response.Body.WriteAsync(executable);
                    break;
                default:
                    context.Response.StatusCode = 404;
                    break;
            }
        });
        try
        {
            await app.StartAsync();
            var address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
            return (app, new ToolSource(new(address, "yt-dlp.exe"), new(address, "SHA2-256SUMS")), requests);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private sealed class FakeRunner : IStreamingProcessRunner
    {
        public IEnumerable<string> Stdout { get; set; } = [];
        public IEnumerable<string> Stderr { get; init; } = [];
        public int ExitCode { get; init; }
        public bool WaitForCancellation { get; set; }
        public string? Executable { get; private set; }
        public List<string[]> Calls { get; } = [];
        public CancellationToken Token { get; private set; }

        public async Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string> stdoutLine,
            Action<string> stderrLine, CancellationToken cancellationToken)
        {
            Executable = exe;
            Calls.Add(args.ToArray());
            Token = cancellationToken;
            if (WaitForCancellation)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            foreach (var line in Stdout)
            {
                stdoutLine(line);
            }

            foreach (var line in Stderr)
            {
                stderrLine(line);
            }

            return new ProcessResult(ExitCode);
        }
    }

    private sealed class VersionRunner(string expectedExecutable) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken cancellationToken)
        {
            Assert.Equal(expectedExecutable, exe);
            Assert.Equal(["--version"], args);
            return Task.FromResult(new ProcessResult(0, "2026.10.01"));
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

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
