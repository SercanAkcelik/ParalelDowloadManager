using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.Media.Dash;
using BoltFetch.Media.Hls;
using BoltFetch.Media.Tools;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>
/// Faz 21c-2: DASH ve HLS ayrı ses akışının kuyruğa/masaüstüne bağlanması, ffmpeg ayarı ve onaylı kurulum.
/// Hiçbir testte gerçek ffmpeg bulunmaz/çalıştırılmaz: bulucu ve süreç çalıştırıcısı sahtedir; kurulum yerel sahte kaynaktan.
/// </summary>
[Collection("Queue")]
public sealed class Phase21c2Tests : IDisposable
{
    private const string FakeFfmpeg = "mock-ffmpeg.exe";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "dash-queue-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public Phase21c2Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var manager in _managers)
        {
            try
            {
                manager.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
            }
            catch (Exception)
            {
            }
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string QueuePath => Path.Combine(_dir, "state", "queue.json");

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, "dl", name);
        Directory.CreateDirectory(path);
        return path;
    }

    private DownloadManager NewManager(FakeRunner? runner = null, bool ffmpeg = true)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = QueuePath,
            DisableDefaultSecretProtector = true,
            ProgressPersistInterval = TimeSpan.FromMilliseconds(50),
            ProcessRunner = runner,
            FindFfmpeg = ffmpeg ? _ => FakeFfmpeg : _ => null,
        });
        _managers.Add(manager);
        return manager;
    }

    private static AddDownloadRequest Req(Uri uri, string folder, MediaKind media, bool start = true, int? maxHeight = null, string? fileName = null) => new()
    {
        Uri = uri,
        TargetFolder = folder,
        Connections = 1, // tek işçi: duraklatma noktası belirli
        Media = media,
        MaxHeight = maxHeight,
        StartImmediately = start,
        ApplyCategory = false,
        FileName = fileName,
        HttpVersion = HttpVersionPreference.Http11,
        Proxy = ProxySettings.None,
    };

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30))
            {
                throw new TimeoutException($"Zaman aşımı: {what}");
            }

            await Task.Delay(10);
        }
    }

    private static Task WaitStateAsync(DownloadManager manager, Guid id, DownloadState state) =>
        WaitUntilAsync(() => manager.Get(id)?.State == state, state.ToString());

    private static void PauseAfterSegments(DownloadManager manager, Guid id, int count)
    {
        var fired = 0;
        manager.ItemProgress += args =>
        {
            if (args.Id == id && args.Progress.Segments.Completed >= count && Interlocked.Exchange(ref fired, 1) == 0)
            {
                _ = manager.PauseAsync(id);
            }
        };
    }

    private static int HlsSegmentRequests(MockHlsServer server) =>
        server.Requests.Count(request => request.PathAndQuery.StartsWith("/plain/", StringComparison.Ordinal));

    // ---- DASH kuyruğu ----

    [Fact]
    public async Task Dash_item_completes_muxes_once_and_cleans_up()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-complete");
        var runner = new FakeRunner();
        var manager = NewManager(runner);
        var progress = new List<BoltFetch.Telemetry.DownloadProgress>();
        manager.ItemProgress += args => progress.Add(args.Progress);
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Completed);
        var item = manager.Get(id)!;
        Assert.Equal(MediaKind.Dash, item.Media);
        Assert.Equal(Path.Combine(folder, "manifest.mp4"), item.FinalPath);
        Assert.Equal(MockDashServer.ExpectedTrack("h").Concat(MockDashServer.ExpectedTrack("a")), await File.ReadAllBytesAsync(item.FinalPath!));
        Assert.Equal(1, runner.Calls);
        Assert.Equal(FakeFfmpeg, runner.Executable);
        Assert.Equal(8, server.SegmentRequests.Count);
        Assert.True(item.CanResume);
        Assert.Equal(["manifest.mp4"], Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)!).ToArray());
        Assert.Contains(progress, p => p.Segments.Total == 8 && p.Segments.Completed == 8);
    }

    [Fact]
    public async Task Dash_single_track_needs_no_ffmpeg()
    {
        await using var server = await MockDashServer.StartAsync();
        server.VideoOnly = true;
        var folder = Folder("dash-video-only");
        var runner = new FakeRunner();
        var manager = NewManager(runner, ffmpeg: false);
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash, maxHeight: 720)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(MockDashServer.ExpectedTrack("l"), await File.ReadAllBytesAsync(manager.Get(id)!.FinalPath!));
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Dash_pause_then_resume_requests_only_remaining_segments_and_close_reopen_keeps_kind()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-pause");
        var first = NewManager(new FakeRunner());
        var id = first.Add(Req(server.ManifestUri, folder, MediaKind.Dash, maxHeight: 720)).Id;
        PauseAfterSegments(first, id, 3);
        first.Start();

        await WaitStateAsync(first, id, DownloadState.Paused);
        var paused = first.Get(id)!;
        Assert.NotNull(paused.FinalPath);
        Assert.True(File.Exists(paused.FinalPath + ".dash.json"));
        Assert.False(File.Exists(paused.FinalPath));
        Assert.Equal(3, server.SegmentRequests.Count);
        await first.DisposeAsync();

        var runner = new FakeRunner();
        var second = NewManager(runner);
        var restored = Assert.Single(second.Items);
        Assert.Equal(MediaKind.Dash, restored.Media);
        Assert.Equal(720, restored.MaxHeight);
        Assert.Equal(DownloadState.Paused, restored.State);
        second.Start();
        Assert.True(second.Resume(id));
        await WaitStateAsync(second, id, DownloadState.Completed);

        Assert.Equal(8, server.SegmentRequests.Count);
        Assert.Equal(MockDashServer.ExpectedTrack("l").Concat(MockDashServer.ExpectedTrack("a")), await File.ReadAllBytesAsync(second.Get(id)!.FinalPath!));
        Assert.Equal(1, runner.Calls);
        Assert.False(File.Exists(paused.FinalPath + ".dash.json"));
        Assert.False(Directory.Exists(paused.FinalPath + ".dashparts"));
    }

    [Fact]
    public async Task Dash_remove_with_files_deletes_only_own_part_names()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-remove");
        var manager = NewManager(new FakeRunner());
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;
        var foreign = Path.Combine(path + ".dashparts", "backup.seg");
        await File.WriteAllTextAsync(foreign, "başkasının");
        var bystander = Path.Combine(folder, "manifest.mp4.dashbackup");
        await File.WriteAllTextAsync(bystander, "başkasının");

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.Empty(result.FailedPaths);
        Assert.Equal(path + ".dashparts", Assert.Single(result.SkippedPaths));
        Assert.Equal(["backup.seg"], Directory.EnumerateFiles(path + ".dashparts").Select(p => Path.GetFileName(p)!).ToArray());
        Assert.False(File.Exists(path + ".dash.json"));
        Assert.True(File.Exists(bystander));
    }

    [Fact]
    public async Task Dash_remove_leaves_state_that_belongs_to_another_owner()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-owner");
        var manager = NewManager(new FakeRunner());
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;

        var stolen = DashCheckpoint.ReadState(path)! with { OwnerId = Guid.NewGuid() };
        stolen.ManifestHash = "OTHER";
        await File.WriteAllTextAsync(path + ".dash.json", JsonSerializer.Serialize(stolen, DashJsonContext.Default.DashDownloadState));

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.NotEmpty(result.SkippedPaths);
        Assert.True(File.Exists(path + ".dash.json"));
        Assert.True(Directory.EnumerateFiles(path + ".dashparts").Any());
    }

    [Fact]
    public async Task Dash_without_ffmpeg_fails_before_any_segment_request_with_install_action()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-no-ffmpeg");
        var manager = NewManager(new FakeRunner(), ffmpeg: false);
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Failed);
        var item = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.MediaMuxerRequired, item.ErrorCode);
        Assert.Empty(server.SegmentRequests);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        var info = ErrorCatalog.Get(item.ErrorCode!.Value);
        Assert.Equal(SuggestedAction.InstallTool, info.Action);
        Assert.Equal("ffmpeg'i kur", info.ActionLabel);
    }

    [Fact]
    public async Task Dash_mux_failure_maps_to_catalog_code_and_keeps_parts_for_retry()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-mux-fail");
        var manager = NewManager(new FakeRunner(exitCode: 1));
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Failed);
        var item = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.MediaMuxFailed, item.ErrorCode);
        Assert.False(File.Exists(item.FinalPath));
        Assert.True(File.Exists(item.FinalPath + ".dash.json"));
        Assert.Equal(8, server.SegmentRequests.Count);
    }

    [Theory]
    [InlineData("<MPD type='dynamic'/>", BoltFetchErrorCode.MediaLiveStreamNotSupported)]
    [InlineData("<MPD><Period><AdaptationSet contentType='video'><ContentProtection/></AdaptationSet></Period></MPD>", BoltFetchErrorCode.MediaEncrypted)]
    [InlineData("<MPD><Period/><Period/></MPD>", BoltFetchErrorCode.MediaMalformed)]
    public async Task Dash_unsupported_manifests_fail_with_catalog_codes(string manifest, BoltFetchErrorCode expected)
    {
        await using var server = await MockDashServer.StartAsync();
        server.CustomManifest = manifest;
        var folder = Folder("dash-bad");
        var manager = NewManager(new FakeRunner());
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.Equal(expected, manager.Get(id)!.ErrorCode);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Dash_published_output_is_recovered_without_requesting_segments()
    {
        await using var server = await MockDashServer.StartAsync();
        var output = Path.Combine(_dir, "recover.mp4");
        var owner = Guid.NewGuid();
        var request = new DashDownloadRequest
        {
            ManifestUri = server.ManifestUri, OutputPath = output, Connections = 1, Proxy = ProxySettings.None, OwnerId = owner,
        };
        var downloader = new DashDownloader(new FakeRunner(), _ => FakeFfmpeg);
        var first = await downloader.DownloadAsync(request);
        var segmentRequestsAfterFirst = server.SegmentRequests.Count;

        // Yayımdan sonra, temizlikten önce kesinti: durum dosyası "Assembling" + beklenen uzunlukla geride kalmış gibi.
        Directory.CreateDirectory(output + ".dashparts");
        var state = new DashDownloadState(1, owner, "x", [], []) { ManifestHash = DashCheckpoint.Hash(server.ManifestUri), Assembling = true, ExpectedLength = first.BytesWritten };
        await File.WriteAllTextAsync(output + ".dash.json", JsonSerializer.Serialize(state, DashJsonContext.Default.DashDownloadState));

        var recovered = await downloader.DownloadAsync(request);
        Assert.Equal(output, recovered.OutputPath);
        Assert.Equal(first.BytesWritten, recovered.BytesWritten);
        Assert.Equal(segmentRequestsAfterFirst, server.SegmentRequests.Count); // yalnız bildirim yeniden okunur
        Assert.False(File.Exists(output + ".dash.json"));
        Assert.False(Directory.Exists(output + ".dashparts"));
    }

    [Fact]
    public async Task Dash_resolver_skips_taken_names_and_foreign_state()
    {
        await using var server = await MockDashServer.StartAsync();
        server.VideoOnly = true;
        var folder = Folder("dash-names");
        await File.WriteAllTextAsync(Path.Combine(folder, "manifest.mp4"), "mevcut");
        var downloader = new DashDownloader(new FakeRunner(), _ => FakeFfmpeg);
        var selected = new List<string>();
        var result = await downloader.DownloadAsync(new DashDownloadRequest
        {
            ManifestUri = server.ManifestUri, Connections = 1, Proxy = ProxySettings.None, OwnerId = Guid.NewGuid(),
            ResolveOutputBase = suggested => Path.Combine(folder, suggested), OutputSelected = selected.Add,
        });
        Assert.Equal(Path.Combine(folder, "manifest (1).mp4"), result.OutputPath);
        Assert.Equal([result.OutputPath], selected);
        Assert.Equal("mevcut", await File.ReadAllTextAsync(Path.Combine(folder, "manifest.mp4")));
    }

    // ---- HLS ayrı ses ----

    [Fact]
    public async Task Hls_separate_audio_downloads_both_tracks_and_muxes_to_mp4()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("hls-audio");
        var runner = new FakeRunner();
        var manager = NewManager(runner);
        var progress = new List<BoltFetch.Telemetry.DownloadProgress>();
        manager.ItemProgress += args => progress.Add(args.Progress);
        var id = manager.Add(Req(server.Playlist("audio"), folder, MediaKind.Hls, fileName: "Film Example")).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Completed);
        var item = manager.Get(id)!;
        Assert.Equal(Path.Combine(folder, "Film Example.mp4"), item.FinalPath);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(MockHlsServer.Expected(revision: 1).Concat(MockHlsServer.Expected()), await File.ReadAllBytesAsync(item.FinalPath!));
        Assert.Equal(MockHlsServer.Expected(revision: 1), runner.Video);
        Assert.Equal(MockHlsServer.Expected(), runner.Audio);
        Assert.Equal(2 * MockHlsServer.SegmentCount, HlsSegmentRequests(server));
        Assert.Equal(["Film Example.mp4"], Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)!).ToArray());
        Assert.Contains(progress, p => p.Segments.Total == 2 * MockHlsServer.SegmentCount && p.Segments.Completed == 2 * MockHlsServer.SegmentCount);
        Assert.Equal(progress.Select(p => p.Segments.Completed).Order(), progress.Select(p => p.Segments.Completed)); // geriye gitmez
    }

    [Fact]
    public async Task Hls_without_separate_audio_keeps_single_track_path_and_ts_extension()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("hls-single");
        var runner = new FakeRunner();
        var manager = NewManager(runner, ffmpeg: false);
        var id = manager.Add(Req(server.Playlist("audio"), folder, MediaKind.Hls, maxHeight: 720)).Id; // 720p varyantında ayrı ses grubu yok
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(Path.Combine(folder, "audio.ts"), manager.Get(id)!.FinalPath);
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(manager.Get(id)!.FinalPath!));
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Stream_names_without_media_extension_get_the_suggested_one()
    {
        await using var hls = await MockHlsServer.StartAsync();
        await using var dash = await MockDashServer.StartAsync();
        dash.VideoOnly = true;
        var folder = Folder("stream-names");
        var manager = NewManager(new FakeRunner());
        var a = manager.Add(Req(hls.Playlist("plain"), folder, MediaKind.Hls, fileName: "Film Example")).Id;
        var b = manager.Add(Req(dash.ManifestUri, folder, MediaKind.Dash, fileName: "Film Example")).Id;
        manager.Start();
        await WaitStateAsync(manager, a, DownloadState.Completed);
        await WaitStateAsync(manager, b, DownloadState.Completed);

        Assert.Equal(Path.Combine(folder, "Film Example.ts"), manager.Get(a)!.FinalPath);
        Assert.Equal(Path.Combine(folder, "Film Example.mp4"), manager.Get(b)!.FinalPath);
        Assert.Equal("keep.mkv", DownloadManager.StreamFileName("keep.mkv", "x.ts"));
    }

    [Fact]
    public async Task Hls_separate_audio_without_ffmpeg_fails_before_any_segment_request()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("hls-audio-no-ffmpeg");
        var manager = NewManager(new FakeRunner(), ffmpeg: false);
        var id = manager.Add(Req(server.Playlist("audio"), folder, MediaKind.Hls)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Failed);
        var item = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.MediaMuxerRequired, item.ErrorCode);
        Assert.Equal(SuggestedAction.InstallTool, ErrorCatalog.Get(item.ErrorCode!.Value).Action);
        Assert.Equal(0, HlsSegmentRequests(server));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Hls_separate_audio_forces_mp4_name_and_remove_cleans_audio_parts()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("hls-audio-remove");
        var manager = NewManager(new FakeRunner());
        var id = manager.Add(Req(server.Playlist("audio"), folder, MediaKind.Hls, fileName: "movie.ts")).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;
        Assert.Equal(Path.Combine(folder, "movie.mp4"), path);
        Assert.True(Directory.Exists(path + ".hlsaudio.hlsparts"));

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.Empty(result.FailedPaths);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Hls_separate_audio_pause_resume_requests_each_segment_once()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("hls-audio-pause");
        var runner = new FakeRunner();
        var manager = NewManager(runner);
        var id = manager.Add(Req(server.Playlist("audio"), folder, MediaKind.Hls)).Id;
        PauseAfterSegments(manager, id, MockHlsServer.SegmentCount + 2); // ses bitti, görüntü yarıda
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        Assert.Equal(MockHlsServer.SegmentCount + 2, HlsSegmentRequests(server));

        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(2 * MockHlsServer.SegmentCount, HlsSegmentRequests(server));
        Assert.Equal(1, runner.Calls);
    }

    [Fact]
    public async Task Hls_downloader_selects_default_audio_rendition_and_mux_failure_is_not_published()
    {
        await using var server = await MockHlsServer.StartAsync();
        var output = Path.Combine(_dir, "hls-direct.mp4");
        var request = new HlsDownloadRequest
        {
            PlaylistUri = server.Playlist("audio"), OutputPath = output, Connections = 2, Proxy = ProxySettings.None,
        };
        var error = await Assert.ThrowsAsync<DashException>(() => new HlsDownloader(new FakeRunner(1), _ => FakeFfmpeg).DownloadAsync(request));
        Assert.Equal(DashErrorCode.MediaMuxFailed, error.Code);
        Assert.False(File.Exists(output));
        Assert.False(File.Exists(Path.ChangeExtension(output, ".part.mp4")));

        var ok = await new HlsDownloader(new FakeRunner(), _ => FakeFfmpeg).DownloadAsync(request); // kalan parçalar yeniden istenmez
        Assert.Equal(output, ok.OutputPath);
        Assert.Equal(2 * MockHlsServer.SegmentCount, ok.SegmentCount);
        Assert.Equal(2 * MockHlsServer.SegmentCount, HlsSegmentRequests(server));
    }

    [Fact]
    public void Hls_selector_prefers_default_rendition_and_ignores_embedded_audio()
    {
        var master = (HlsMasterPlaylist)HlsPlaylistParser.Parse(
            "#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"one\",URI=\"one.m3u8\"\n"
            + "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"two\",DEFAULT=YES,URI=\"two.m3u8\"\n"
            + "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"b\",NAME=\"muxed\",DEFAULT=YES\n"
            + "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=1280x720,AUDIO=\"a\"\nv.m3u8\n"
            + "#EXT-X-STREAM-INF:BANDWIDTH=400000,RESOLUTION=640x360,AUDIO=\"b\"\nw.m3u8\n",
            new Uri("https://example.test/master.m3u8"));
        var high = HlsVariantSelector.Select(master);
        Assert.Equal("two.m3u8", HlsVariantSelector.SelectSeparateAudio(master, high)!.Uri!.Segments[^1]);
        Assert.Null(HlsVariantSelector.SelectSeparateAudio(master, HlsVariantSelector.Select(master, 360)));
    }

    // ---- revize 1 ----

    [Fact]
    public async Task Mux_staging_lives_in_the_items_parts_directory_and_foreign_part_names_survive()
    {
        await using var dash = await MockDashServer.StartAsync();
        await using var hls = await MockHlsServer.StartAsync();
        var folder = Folder("staging");
        var foreignDash = Path.Combine(folder, "manifest.part.mp4"); // başka bir indirmenin olası hedefi: "manifest" adlı
        var foreignHls = Path.Combine(folder, "Film Example.part.mp4");
        await File.WriteAllTextAsync(foreignDash, "başkasının");
        await File.WriteAllTextAsync(foreignHls, "başkasının");
        var runner = new FakeRunner();
        var manager = NewManager(runner);
        var a = manager.Add(Req(dash.ManifestUri, folder, MediaKind.Dash)).Id;
        manager.Start();
        await WaitStateAsync(manager, a, DownloadState.Completed);
        var dashPath = manager.Get(a)!.FinalPath!;
        Assert.Equal(Path.Combine(dashPath + ".dashparts", "mux.part.mp4"), runner.Staging);

        var b = manager.Add(Req(hls.Playlist("audio"), folder, MediaKind.Hls, fileName: "Film Example")).Id;
        await WaitStateAsync(manager, b, DownloadState.Completed);
        Assert.Equal(Path.Combine(manager.Get(b)!.FinalPath! + ".hlsparts", "mux.part.mp4"), runner.Staging);
        Assert.Equal("başkasının", await File.ReadAllTextAsync(foreignDash));
        Assert.Equal("başkasının", await File.ReadAllTextAsync(foreignHls));

        Assert.True((await manager.RemoveWithResultAsync(a, deleteFiles: true)).Removed);
        Assert.True((await manager.RemoveWithResultAsync(b, deleteFiles: true)).Removed);
        Assert.True(File.Exists(foreignDash));
        Assert.True(File.Exists(foreignHls));
    }

    [Fact]
    public async Task Dash_queue_item_does_not_adopt_ownerless_cli_checkpoint_and_remove_leaves_it()
    {
        await using var server = await MockDashServer.StartAsync();
        var folder = Folder("dash-cli-state");
        var cli = Path.Combine(folder, "manifest.mp4");
        Directory.CreateDirectory(cli + ".dashparts");
        var state = new DashDownloadState(1, null, "x", [], []) { ManifestHash = DashCheckpoint.Hash(server.ManifestUri) };
        var json = JsonSerializer.Serialize(state, DashJsonContext.Default.DashDownloadState);
        await File.WriteAllTextAsync(cli + ".dash.json", json);

        var manager = NewManager(new FakeRunner());
        var id = manager.Add(Req(server.ManifestUri, folder, MediaKind.Dash)).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(Path.Combine(folder, "manifest (1).mp4"), manager.Get(id)!.FinalPath);
        Assert.Equal(json, await File.ReadAllTextAsync(cli + ".dash.json"));

        // Silme: sahipsiz durum bu öğenin değil; dokunulmaz (yalnız kendi çıktısı silinir).
        var path = manager.Get(id)!.FinalPath!;
        await File.WriteAllTextAsync(path + ".dash.json", json);
        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.NotEmpty(result.SkippedPaths);
        Assert.True(File.Exists(path + ".dash.json"));
        Assert.True(File.Exists(path)); // tamamlanmış çıktı da bırakılır: durum başkasına ait olabilir
    }

    [Fact]
    public async Task Dash_owned_reset_writes_new_state_before_deleting_old_parts()
    {
        await using var server = await MockDashServer.StartAsync();
        var output = Path.Combine(_dir, "reset.mp4");
        var owner = Guid.NewGuid();
        var request = new DashDownloadRequest
        {
            ManifestUri = server.ManifestUri, OutputPath = output, Connections = 1, Proxy = ProxySettings.None, OwnerId = owner,
        };
        var downloader = new DashDownloader(new FakeRunner(), _ => FakeFfmpeg);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => downloader.DownloadAsync(request,
            new InlineProgress(p => { if (p.SegmentsDone == 3) { cancel.Cancel(); } }), cancel.Token));
        var before = DashCheckpoint.ReadState(output)!;
        Assert.NotEmpty(before.Video);

        // MPD değişti (başka kalite → başka parmak izi) ve eski parçalardan biri silinemiyor: sıfırlama yarıda kesilir.
        var stale = Path.Combine(output + ".dashparts", "video.00000.seg");
        var changed = request with { MaxHeight = 720 };
        await using (new FileStream(stale, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => downloader.DownloadAsync(changed));
        }

        var mid = DashCheckpoint.ReadState(output)!;
        Assert.Equal(owner, mid.OwnerId);
        Assert.NotEqual(before.Fingerprint, mid.Fingerprint);
        Assert.Empty(mid.Video);
        Assert.Empty(mid.Audio);

        var result = await downloader.DownloadAsync(changed); // kesintiden sonra aynı sahiple devam eder
        Assert.Equal(MockDashServer.ExpectedTrack("l").Concat(MockDashServer.ExpectedTrack("a")), await File.ReadAllBytesAsync(result.OutputPath));
    }

    [Fact]
    public async Task Hls_audio_state_of_another_owner_is_never_overwritten_or_deleted()
    {
        await using var server = await MockHlsServer.StartAsync();
        var output = Path.Combine(_dir, "hls-owner.mp4");
        var owner = Guid.NewGuid().ToString("N");
        var playlist = server.Playlist("audio");
        var foreign = new HlsDownloadState(HlsCheckpoint.Hash(playlist), null, 6, 1UL, []) { OwnerId = Guid.NewGuid().ToString("N") };
        var json = JsonSerializer.Serialize(foreign, HlsJsonContext.Default.HlsDownloadState);
        await File.WriteAllTextAsync(output + ".hlsaudio.hls.json", json);
        var request = new HlsDownloadRequest { PlaylistUri = playlist, OutputPath = output, Connections = 1, Proxy = ProxySettings.None, OwnerId = owner };
        var downloader = new HlsDownloader(new FakeRunner(), _ => FakeFfmpeg);

        var error = await Assert.ThrowsAsync<BoltFetchException>(() => downloader.DownloadAsync(request));
        Assert.Equal(BoltFetchErrorCode.DownloadInProgress, error.Code);
        Assert.Equal(json, await File.ReadAllTextAsync(output + ".hlsaudio.hls.json"));
        Assert.Equal(0, HlsSegmentRequests(server));

        // Yayımlanmış çıktı kurtarılırken de yabancı ses durumuna dokunulmaz.
        Directory.CreateDirectory(output + ".hlsparts");
        await File.WriteAllBytesAsync(output, [1, 2, 3, 4]);
        var video = new HlsDownloadState(HlsCheckpoint.Hash(playlist), null, 6, 1UL, []) { OwnerId = owner, Assembling = true, ExpectedLength = 4 };
        await File.WriteAllTextAsync(output + ".hls.json", JsonSerializer.Serialize(video, HlsJsonContext.Default.HlsDownloadState));
        var result = await downloader.DownloadAsync(request);
        Assert.Equal(4, result.BytesWritten);
        Assert.False(File.Exists(output + ".hls.json"));
        Assert.Equal(json, await File.ReadAllTextAsync(output + ".hlsaudio.hls.json"));
        Assert.Equal(0, HlsSegmentRequests(server));
    }

    [Fact]
    public async Task Ffmpeg_locator_accepts_only_full_paths_and_verified_version_output()
    {
        var fake = Path.Combine(_dir, "bin", "ffmpeg.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        await File.WriteAllTextAsync(fake, "x");
        Assert.NotEqual("ffmpeg.exe", FfmpegLocator.Find("ffmpeg.exe") is { } relative ? Path.GetFileName(relative) + "!" : "ffmpeg.exe");
        Assert.NotEqual(Path.GetFullPath(fake), FfmpegLocator.Find(Path.GetRelativePath(Environment.CurrentDirectory, fake)));
        Assert.Equal(Path.GetFullPath(fake), FfmpegLocator.Find(fake));

        Assert.Equal(Path.GetFullPath(fake), await FfmpegLocator.FindVerifiedAsync(fake, new VersionRunner("ffmpeg version 7.1 Copyright")));
        Assert.NotEqual(Path.GetFullPath(fake), await FfmpegLocator.FindVerifiedAsync(fake, new VersionRunner("Not a tool 1.0")));
        Assert.NotEqual(Path.GetFullPath(fake), await FfmpegLocator.FindVerifiedAsync(fake, new VersionRunner(null)));

        Assert.True(AppSettings.IsValidFfmpegPath(fake));
        Assert.False(AppSettings.IsValidFfmpegPath(@"bin\ffmpeg.exe"));
        var store = new SettingsStore(Path.Combine(_dir, "settings2", "settings.json"), disableDefaultProtector: true);
        store.Save(new AppSettings { FfmpegPath = @"bin\ffmpeg.exe" });
        Assert.Null(store.Load().Settings.FfmpegPath);
    }

    [Fact]
    public async Task Ipc_frames_reject_unknown_and_numeric_media()
    {
        static byte[] Frame(string json)
        {
            var body = System.Text.Encoding.UTF8.GetBytes(json);
            var frame = new byte[4 + body.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
            body.CopyTo(frame, 4);
            return frame;
        }

        foreach (var media in new[] { "\"bogus\"", "\"DASH\"", "\"\"", "1", "true", "{}" })
        {
            await Assert.ThrowsAsync<IpcProtocolException>(() => IpcProtocol.ReadMessageAsync(new MemoryStream(Frame(
                "{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.test/a\",\"start\":true,\"media\":" + media + "}"))));
        }

        var ok = await IpcProtocol.ReadMessageAsync(new MemoryStream(Frame(
            "{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.test/a\",\"start\":true,\"media\":\"dash\"}")));
        Assert.Equal(MediaKind.Dash, ok.Capture?.Media);
    }

    // ---- ipucu, algılama, IPC ----

    [Fact]
    public void Dash_detection_by_path_and_content_type()
    {
        Assert.True(MediaDetector.IsDashUrl(new Uri("https://example.test/a/Manifest.MPD?token=1")));
        Assert.False(MediaDetector.IsDashUrl(new Uri("https://example.test/a.mp4?x=.mpd")));
        Assert.False(MediaDetector.IsDashUrl(null));
        Assert.True(MediaDetector.IsDashContentType("application/dash+xml; charset=utf-8"));
        Assert.False(MediaDetector.IsDashContentType("application/xml"));
        Assert.False(MediaDetector.IsDashContentType(null));
        Assert.Equal("manifest.mp4", MediaDetector.SuggestDashFileName(new Uri("https://example.test/x/manifest.mpd?a=1")));
    }

    [Fact]
    public async Task Capture_media_hint_dash_round_trips_through_ipc_and_native_metadata()
    {
        var url = new Uri("https://example.test/stream");
        using var stream = new MemoryStream();
        await IpcProtocol.WriteMessageAsync(stream, new CommandLineRequest(CommandKind.Add, url, true, Capture: new CaptureOptions { Media = MediaKind.Dash }));
        stream.Position = 0;
        Assert.Equal(MediaKind.Dash, (await IpcProtocol.ReadMessageAsync(stream)).Capture?.Media);

        Assert.True(NativeCaptureMetadata.TryParse("{\"media\":\"dash\"}"u8.ToArray(), out var dash, out _));
        Assert.Equal(MediaKind.Dash, dash.Media);
        Assert.True(CaptureValidator.TryValidate(null, null, null, out var options, out _, media: "dash"));
        Assert.Equal(MediaKind.Dash, options!.Media);
        Assert.False(CaptureValidator.TryValidate(null, null, null, out _, out var error, media: "file"));
        Assert.DoesNotContain("file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_view_model_detects_dash_lists_heights_and_requests_dash()
    {
        await using var server = await MockDashServer.StartAsync();
        using var vm = new AddUrlViewModel(new DownloadEngine(), new Dialogs(),
            new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false }, server.ManifestUri.AbsoluteUri);
        Assert.True(vm.IsDash);
        Assert.False(vm.IsHls);
        Assert.True(vm.IsStream);
        Assert.Equal("DASH akışı", vm.StreamLabel);
        await WaitUntilAsync(() => !vm.IsProbing && vm.Variants.Count > 1, "DASH kaliteleri");

        Assert.Equal(["En yüksek kalite", "1080p", "720p"], vm.Variants.Select(v => v.Label));
        Assert.Contains("DASH", vm.PreviewText, StringComparison.Ordinal);
        Assert.Contains("ffmpeg", vm.PreviewText, StringComparison.Ordinal);
        vm.SelectedVariant = vm.Variants.Single(v => v.MaxHeight == 720);
        vm.AddCommand.Execute(null);
        var request = Assert.Single(vm.Result);
        Assert.Equal(MediaKind.Dash, request.Media);
        Assert.Equal(720, request.MaxHeight);
        Assert.Null(request.FileName);
    }

    [Fact]
    public async Task Add_view_model_detects_dash_by_content_type_without_extension()
    {
        await using var server = await MockDashServer.StartAsync();
        var url = new Uri(server.BaseUri, "/stream-dash");
        using var vm = new AddUrlViewModel(new DownloadEngine(), new Dialogs(),
            new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false }, url.AbsoluteUri);
        Assert.False(vm.IsDash);
        await WaitUntilAsync(() => vm.IsDash && !vm.IsProbing && vm.Variants.Count > 1, "içerik türüyle DASH algılama");
        vm.AddCommand.Execute(null);
        Assert.Equal(MediaKind.Dash, Assert.Single(vm.Result).Media);
    }

    // ---- ayar ve ffmpeg onayı ----

    [Fact]
    public void Ffmpeg_path_is_validated_normalized_and_persisted()
    {
        var path = Path.Combine(_dir, "tools", "ffmpeg.exe");
        Assert.Empty(new AppSettings { FfmpegPath = path }.Validate());
        Assert.Empty(new AppSettings { FfmpegPath = "  " }.Validate());
        Assert.Single(new AppSettings { FfmpegPath = Path.Combine(_dir, "tools", "ffprobe.exe") }.Validate());
        Assert.Single(new AppSettings { FfmpegPath = "ffmpeg.exe" }.Validate());
        Assert.Null(new AppSettings { FfmpegPath = " " }.Normalize().FfmpegPath);
        Assert.Equal(path, new AppSettings { FfmpegPath = $" \"{path}\" " }.Normalize().FfmpegPath);

        var store = new SettingsStore(Path.Combine(_dir, "settings", "settings.json"), disableDefaultProtector: true);
        store.Save(new AppSettings { FfmpegPath = path });
        Assert.Equal(path, store.Load().Settings.FfmpegPath);
    }

    [Fact]
    public async Task Declined_consent_makes_no_network_request_and_nothing_is_installed()
    {
        await using var server = await MockDashServer.StartAsync();
        var install = Path.Combine(_dir, "tools-declined");
        var setup = NewSetup(server, install);
        var dialogs = new SetupDialogs { Approve = false };

        Assert.Null(await setup.InstallAsync(dialogs));
        Assert.Empty(server.Requests);
        Assert.False(Directory.Exists(install));
        Assert.Equal(1, dialogs.ConsentAsked);
        Assert.Equal(0, dialogs.ProgressShown);
    }

    [Fact]
    public async Task Consent_message_names_source_size_license_and_publisher()
    {
        await using var server = await MockDashServer.StartAsync();
        var setup = NewSetup(server, Path.Combine(_dir, "tools-message"));
        var dialogs = new SetupDialogs { Approve = false };
        await setup.InstallAsync(dialogs);

        var message = FfmpegSetupService.BuildConsentMessage(dialogs.Info!);
        Assert.Contains(dialogs.Info!.SourceUrl.AbsoluteUri, message, StringComparison.Ordinal);
        Assert.Contains("GPL", message, StringComparison.Ordinal);
        Assert.Contains("~", message, StringComparison.Ordinal);
        Assert.Contains("BoltFetch bu dosyayı GitHub'daki BtbN/FFmpeg-Builds sürümünden indirir", message, StringComparison.Ordinal);
        Assert.True(dialogs.Info.ApproxSizeBytes > 0);
    }

    [Fact]
    public async Task Approved_consent_installs_only_checked_executable_into_given_directory()
    {
        await using var server = await MockDashServer.StartAsync();
        var executable = "fake local ffmpeg test bytes"u8.ToArray();
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var entry = archive.CreateEntry("release/bin/ffmpeg.exe").Open())
            {
                entry.Write(executable);
            }

            using var other = archive.CreateEntry("release/bin/ffprobe.exe").Open();
            other.Write([1, 2, 3]);
        }

        server.Archive = zip.ToArray();
        server.Checksums = $"{Convert.ToHexString(SHA256.HashData(server.Archive))} *test-ffmpeg.zip\n";
        var install = Path.Combine(_dir, "tools-approved");
        var setup = NewSetup(server, install);
        var dialogs = new SetupDialogs { Approve = true };

        var path = await setup.InstallAsync(dialogs);
        Assert.Equal(Path.Combine(install, "ffmpeg.exe"), path);
        Assert.Equal(executable, await File.ReadAllBytesAsync(path!));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(install)));
        Assert.Equal(2, server.Requests.Count);
        Assert.Empty(dialogs.Messages);

        // Bozuk özet: hata gösterilir, hiçbir dosya yazılmaz.
        server.Checksums = $"{new string('0', 64)} *test-ffmpeg.zip\n";
        var badDirectory = Path.Combine(_dir, "tools-bad-checksum");
        var failing = new SetupDialogs { Approve = true };
        Assert.Null(await NewSetup(server, badDirectory).InstallAsync(failing));
        Assert.Single(failing.Messages);
        Assert.False(File.Exists(Path.Combine(badDirectory, "ffmpeg.exe")));
    }

    [Fact]
    public async Task Settings_view_model_declined_install_sends_nothing_and_saves_the_ffmpeg_path()
    {
        await using var server = await MockDashServer.StartAsync();
        var fake = Path.Combine(_dir, "my", "ffmpeg.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        await File.WriteAllTextAsync(fake, "x");
        var dialogs = new SetupDialogs { Approve = false, PickedFile = fake };
        var vm = new SettingsViewModel(new AppSettings(), dialogs, null, NewSetup(server, Path.Combine(_dir, "tools-settings")));

        await vm.InstallFfmpegCommand.ExecuteAsync(null);
        Assert.Empty(server.Requests);
        Assert.Equal(1, dialogs.ConsentAsked);

        vm.BrowseFfmpegCommand.Execute(null);
        Assert.Equal(fake, vm.FfmpegPath);
        Assert.Equal("Bulundu: " + fake, vm.FfmpegStatus);
        vm.SaveCommand.Execute(null);
        Assert.Equal(fake, vm.Result!.FfmpegPath);

        vm.FfmpegPath = Path.Combine(_dir, "my", "ffprobe.exe");
        vm.SaveCommand.Execute(null);
        Assert.NotNull(vm.ErrorText);
    }

    [Fact]
    public void Install_action_and_new_error_codes_have_catalog_entries()
    {
        foreach (var code in new[] { BoltFetchErrorCode.MediaMuxerRequired, BoltFetchErrorCode.MediaSeparateAudio })
        {
            Assert.Equal(SuggestedAction.InstallTool, ErrorCatalog.Get(code).Action);
        }

        var failed = ErrorCatalog.Get(BoltFetchErrorCode.MediaMuxFailed);
        Assert.Equal(SuggestedAction.Retry, failed.Action);
        Assert.False(string.IsNullOrWhiteSpace(failed.Message));
    }

    private FfmpegSetupService NewSetup(MockDashServer server, string installDirectory) => new(new FfmpegInstaller(
        new ToolSource(new Uri(server.BaseUri, "test-ffmpeg.zip"), new Uri(server.BaseUri, "checksums.sha256")), installDirectory));

    private sealed class InlineProgress(Action<DashProgress> report) : IProgress<DashProgress>
    {
        public void Report(DashProgress value) => report(value);
    }

    private sealed class VersionRunner(string? line) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken token) =>
            Task.FromResult(new ProcessResult(0, line));
    }

    private sealed record ToolSource(Uri ArchiveUri, Uri ChecksumsUri) : IToolSource;

    private sealed class SetupDialogs : IDialogService
    {
        public bool Approve { get; init; }
        public string? PickedFile { get; init; }
        public int ConsentAsked { get; private set; }
        public int ProgressShown { get; private set; }
        public ToolInstallInfo? Info { get; private set; }
        public List<string> Messages { get; } = [];

        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => Messages.Add(message);
        public string? PickFolder(string? initial) => throw new NotSupportedException();
        public string? PickFile(string title, string filter, string? initialFile = null) => PickedFile;

        public bool ConfirmToolInstall(ToolInstallInfo info)
        {
            ConsentAsked++;
            Info = info;
            return Approve;
        }

        public void ShowToolInstallProgress(ToolInstallViewModel viewModel) => ProgressShown++;
    }

    private sealed class Dialogs : IDialogService
    {
        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => throw new NotSupportedException();
        public string? PickFolder(string? initial) => throw new NotSupportedException();
    }

    /// <summary>Gerçek ffmpeg yerine: giriş izlerini okuyup birleşik çıktıyı yazar, argümanları kaydeder.</summary>
    private sealed class FakeRunner(int exitCode = 0) : IProcessRunner
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);
        public string? Executable { get; private set; }
        public string? Staging { get; private set; }
        public byte[]? Video { get; private set; }
        public byte[]? Audio { get; private set; }

        public async Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken token)
        {
            Interlocked.Increment(ref _calls);
            Executable = exe;
            Staging = args[^1];
            Video = await File.ReadAllBytesAsync(args[4], token);
            Audio = await File.ReadAllBytesAsync(args[6], token);
            await File.WriteAllBytesAsync(args[^1], Video.Concat(Audio).ToArray(), token);
            stderrLine?.Invoke("fake ffmpeg line");
            return new ProcessResult(exitCode);
        }
    }
}
