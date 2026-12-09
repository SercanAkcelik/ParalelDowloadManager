using System.Net;
using System.Text;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.NativeMessaging;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public sealed class Phase22aTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase22a-tests", Guid.NewGuid().ToString("N"));

    public Phase22aTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private CaptureConfirmViewModel NewVm(Uri url, CaptureOptions capture) =>
        new(new AddUrlViewModel(new DownloadEngine(), new Dialogs(), new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false },
            url.AbsoluteUri, capture, url), capture);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    [Fact]
    public async Task Probe_success_shows_size_and_name_stays_editable()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2 * 1024 * 1024 });
        using var vm = NewVm(server.FileUri, new CaptureOptions { Referer = new Uri("https://example.test/") });
        Assert.Equal("Boyut alınıyor…", vm.SizeText);

        await WaitForAsync(() => !vm.Inner.IsProbing);
        Assert.Equal(Formatting.Bytes(2 * 1024 * 1024), vm.SizeText);
        Assert.Null(vm.ResumeNote);
        Assert.NotEmpty(vm.FileName);

        vm.FileName = "benim.bin";
        vm.DownloadCommand.Execute(null);
        Assert.Equal("benim.bin", Assert.Single(vm.Result).FileName);
    }

    [Fact]
    public async Task Probe_success_notes_when_not_resumable()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { AcceptRanges = false });
        using var vm = NewVm(server.FileUri, new CaptureOptions());
        await WaitForAsync(() => !vm.Inner.IsProbing);
        Assert.Equal("Devam ettirilemez", vm.ResumeNote);
    }

    [Fact]
    public async Task Probe_failure_shows_unknown_size_but_download_stays_enabled()
    {
        var url = new Uri("http://127.0.0.1:1/dosya.bin");
        using var vm = NewVm(url, new CaptureOptions { FileName = "yakalanan.zip" });
        Assert.Equal("yakalanan.zip", vm.FileName);
        await WaitForAsync(() => !vm.Inner.IsProbing);
        Assert.Equal("Boyut bilinmiyor", vm.SizeText);
        Assert.True(vm.DownloadCommand.CanExecute(null));
        Assert.True(vm.LaterCommand.CanExecute(null));
        vm.DownloadCommand.Execute(null);
        var request = Assert.Single(vm.Result);
        Assert.True(request.StartImmediately);
        Assert.Equal("yakalanan.zip", request.FileName);
    }

    [Fact]
    public async Task Download_adds_and_starts_with_capture_credentials()
    {
        var url = new Uri("http://127.0.0.1:1/a.bin");
        using var vm = NewVm(url, new CaptureOptions { Cookie = "s=1", Referer = new Uri("http://127.0.0.1:1/page") });
        bool? closed = null;
        vm.CloseRequested += accepted => closed = accepted;
        await WaitForAsync(() => !vm.Inner.IsProbing);
        vm.DownloadCommand.Execute(null);
        Assert.True(closed);
        var request = Assert.Single(vm.Result);
        Assert.True(request.StartImmediately);
        Assert.Equal(_dir, request.TargetFolder);
        Assert.Equal("s=1", request.Cookie);
        Assert.Contains(request.Headers, h => h.Key == "Referer");
    }

    [Fact]
    public async Task Later_adds_without_starting()
    {
        using var vm = NewVm(new Uri("http://127.0.0.1:1/a.bin"), new CaptureOptions());
        await WaitForAsync(() => !vm.Inner.IsProbing);
        vm.LaterCommand.Execute(null);
        Assert.False(Assert.Single(vm.Result).StartImmediately);
    }

    [Fact]
    public async Task Cancel_while_waiting_for_probe_adds_nothing()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions());
        var vm = NewVm(server.FileUri, new CaptureOptions());
        var closed = false;
        vm.CloseRequested += _ => closed = true;
        vm.DownloadCommand.Execute(null); // ön izleme sürüyor: karar bekletilir
        Assert.True(vm.IsWaitingForProbe);
        vm.Dispose(); // İptal/Esc: pencere kapanır, VM atılır
        await Task.Delay(1200); // ön izleme (debounce dahil) bitmiş olurdu
        Assert.False(closed);
        Assert.Empty(vm.Result);
    }

    [Fact]
    public async Task Early_decision_is_held_until_probe_finishes_then_applied()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 * 1024 });
        using var vm = NewVm(server.FileUri, new CaptureOptions());
        vm.LaterCommand.Execute(null);
        Assert.True(vm.IsWaitingForProbe);
        Assert.Empty(vm.Result);
        Assert.False(vm.DownloadCommand.CanExecute(null));
        await WaitForAsync(() => vm.Result.Count > 0);
        Assert.False(Assert.Single(vm.Result).StartImmediately);
        Assert.Equal(Formatting.Bytes(1024 * 1024), vm.SizeText);
    }

    [Fact]
    public async Task Probe_sends_only_referer_origin_cross_origin_but_request_keeps_full_referer()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions());
        var full = new Uri("https://example.test/private/page?token=secret");
        using var vm = NewVm(server.FileUri, new CaptureOptions { Referer = full });
        await WaitForAsync(() => !vm.Inner.IsProbing);
        var probe = server.Requests.First(r => r.Method == "HEAD" || r.Method == "GET");
        Assert.Equal("https://example.test/", probe.GetHeader("Referer"));
        vm.DownloadCommand.Execute(null);
        Assert.Contains(Assert.Single(vm.Result).Headers, h => h.Key == "Referer" && h.Value == full.AbsoluteUri);
    }

    [Fact]
    public async Task Hls_with_separate_audio_offers_ffmpeg_when_missing()
    {
        using var listener = new HttpListener();
        var port = new Random().Next(20000, 40000);
        var prefix = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        var serve = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                var ctx = await listener.GetContextAsync();
                var body = Encoding.UTF8.GetBytes(
                    "#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"en\",DEFAULT=YES,URI=\"audio.m3u8\"\n" +
                    "#EXT-X-STREAM-INF:BANDWIDTH=1000000,RESOLUTION=1280x720,AUDIO=\"a\"\nv720.m3u8\n");
                ctx.Response.ContentType = "application/vnd.apple.mpegurl";
                await ctx.Response.OutputStream.WriteAsync(body);
                ctx.Response.Close();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException)
                {
                    // dinleyici kapandı ya da istemci koptu: sunucu iş parçacığı sessizce biter/devam eder
                }
            }
        });
        try
        {
            var url = new Uri(prefix + "master.m3u8");
            var capture = new CaptureOptions { Media = MediaKind.Hls };
            using var missing = new CaptureConfirmViewModel(new AddUrlViewModel(new DownloadEngine(), new Dialogs(),
                new AppSettings { DefaultFolder = _dir }, url.AbsoluteUri, capture, url,
                new YouTubeServices { FindFfmpeg = _ => null }), capture);
            await WaitForAsync(() => !missing.Inner.IsProbing);
            Assert.True(missing.Inner.FfmpegMissing);

            using var present = new CaptureConfirmViewModel(new AddUrlViewModel(new DownloadEngine(), new Dialogs(),
                new AppSettings { DefaultFolder = _dir }, url.AbsoluteUri, capture, url,
                new YouTubeServices { FindFfmpeg = _ => "ffmpeg.exe" }), capture);
            await WaitForAsync(() => !present.Inner.IsProbing);
            Assert.False(present.Inner.FfmpegMissing);
        }
        finally
        {
            listener.Stop();
            try { await serve; } catch (Exception) { /* dinleyici kapandı */ }
        }
    }

    [Fact]
    public async Task Browser_origin_survives_ipc_even_without_metadata()
    {
        var ms = new MemoryStream();
        var request = new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/a.zip"), true,
            Capture: CaptureValidator.MarkFromBrowser(null));
        await IpcProtocol.WriteMessageAsync(ms, request);
        ms.Position = 0;
        var read = await IpcProtocol.ReadMessageAsync(ms);
        Assert.True(CaptureConfirmViewModel.Applies(read.Capture)); // start=true olsa da sorulur

        ms = new MemoryStream();
        await IpcProtocol.WriteMessageAsync(ms, new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/a.zip"), true));
        ms.Position = 0;
        Assert.Null((await IpcProtocol.ReadMessageAsync(ms)).Capture); // komut satırı: sormadan

        foreach (var start in new[] { "true", "false" })
        {
            var native = NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes($"{{\"v\":1,\"url\":\"https://example.com/a.zip\",\"start\":{start}}}"));
            Assert.True(CaptureConfirmViewModel.Applies(native.Capture));
        }
    }

    [Fact]
    public async Task Media_capture_exposes_quality_list()
    {
        using var vm = NewVm(new Uri("http://127.0.0.1:1/video/master"), new CaptureOptions { Media = MediaKind.Hls });
        await WaitForAsync(() => !vm.Inner.IsProbing);
        Assert.True(vm.IsMedia);
        Assert.True(vm.Inner.IsHeightStream);
        Assert.NotEmpty(vm.Inner.Variants);
        Assert.Equal("En yüksek kalite", vm.Inner.SelectedVariant!.Label);
        Assert.Contains("akış", vm.SizeText);
        vm.DownloadCommand.Execute(null);
        Assert.Equal(MediaKind.Hls, Assert.Single(vm.Result).Media);
    }

    [Fact]
    public void Only_non_refresh_captures_need_confirmation()
    {
        Assert.True(CaptureConfirmViewModel.Applies(new CaptureOptions()));
        Assert.True(CaptureConfirmViewModel.Applies(new CaptureOptions { FileName = "a.bin" }));
        Assert.False(CaptureConfirmViewModel.Applies(new CaptureOptions { Refresh = true }));
        Assert.False(CaptureConfirmViewModel.Applies(null)); // --add --start: sormadan
    }

    private sealed class Dialogs : IDialogService
    {
        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => throw new NotSupportedException();
        public string? PickFolder(string? initial) => throw new NotSupportedException();
    }
}
