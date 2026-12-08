using System.Diagnostics;
using System.Text.Json;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.Media.Tools;
using BoltFetch.Media.YtDlp;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>
/// Faz 21d-2: YouTube (yt-dlp) öğesinin kuyruğa, masaüstüne ve uzantıya bağlanması. Hiçbir testte yt-dlp/ffmpeg çalıştırılmaz, YouTube'a
/// ya da internete istek atılmaz: süreç çalıştırıcı, bulucular ve kurulum kaynağı sahtedir (makinede gerçek ffmpeg olabilir).
/// </summary>
[Collection("Queue")]
public sealed class Phase21d2Tests : IDisposable
{
    private const string FakeYtDlp = @"C:\fake\yt-dlp.exe";
    private const string FakeFfmpeg = "mock-ffmpeg.exe";
    private static readonly Uri VideoUrl = new("https://www.youtube.com/watch?v=sample123");

    private const string VideoJson = """
        {
          "id": "sample123",
          "title": "Örnek kayıt",
          "duration": 93.5,
          "is_live": false,
          "formats": [
            {"format_id":"140","ext":"m4a","vcodec":"none","acodec":"mp4a.40.2"},
            {"format_id":"22","ext":"mp4","vcodec":"avc1.64001F","acodec":"mp4a.40.2","width":1280,"height":720},
            {"format_id":"137","ext":"mp4","vcodec":"avc1.640028","acodec":"none","width":1920,"height":1080}
          ]
        }
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "youtube-queue-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public Phase21d2Tests() => Directory.CreateDirectory(_dir);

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

    private DownloadManager NewManager(FakeYtDlpRunner? runner = null, bool ytDlp = true, bool ffmpeg = true)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = QueuePath,
            DisableDefaultSecretProtector = true,
            ProgressPersistInterval = TimeSpan.FromMilliseconds(50),
            YtDlpRunner = runner,
            FindYtDlp = ytDlp ? _ => FakeYtDlp : _ => null,
            FindFfmpeg = ffmpeg ? _ => FakeFfmpeg : _ => null,
        });
        _managers.Add(manager);
        return manager;
    }

    private static AddDownloadRequest Req(string folder, bool start = true, string? fileName = null, string? selector = null, long? limit = null,
        Uri? url = null) => new()
    {
        Uri = url ?? VideoUrl,
        TargetFolder = folder,
        Media = MediaKind.YouTube,
        FormatSelector = selector,
        FileName = fileName,
        MaxBytesPerSecond = limit,
        StartImmediately = start,
        ApplyCategory = false,
        Connections = 8,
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

    private static string Staging(DownloadItem item) => DownloadManager.YouTubeStagingDirectory(item.TargetFolder, item.Id);

    // ---- kuyruk: tamamlanma ----

    [Fact]
    public async Task Youtube_item_completes_names_file_from_title_and_leaves_no_staging()
    {
        var runner = new FakeYtDlpRunner();
        var folder = Folder("done");
        var manager = NewManager(runner);
        var progress = new List<long>();
        manager.ItemProgress += args => { lock (progress) { progress.Add(args.Progress.PersistedBytes); } };
        var added = manager.Add(Req(folder));
        Assert.Equal(1, added.Connections); // yt-dlp kendi bağlantılarını yönetir
        manager.Start();
        await WaitStateAsync(manager, added.Id, DownloadState.Completed);

        var item = manager.Get(added.Id)!;
        Assert.Equal(Path.Combine(folder, "Örnek kayıt.mp4"), item.FinalPath);
        Assert.Equal("Örnek kayıt", item.FileName);
        Assert.Equal(runner.Payload.Length, new FileInfo(item.FinalPath!).Length);
        Assert.Equal(item.FinalPath, Assert.Single(Directory.EnumerateFileSystemEntries(folder))); // hazırlık dizini kalmadı

        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal("-J", runner.Calls[0][0]);
        var download = runner.Calls[1];
        Assert.Equal(["--", VideoUrl.AbsoluteUri], download[^2..]);
        Assert.Equal(YtDlpClient.BestFormatSelector, download[Array.IndexOf(download, "-f") + 1]);
        Assert.Equal(Path.Combine(Staging(item), "media.%(ext)s"), download[Array.IndexOf(download, "-o") + 1]);
        Assert.Equal(FakeFfmpeg, download[Array.IndexOf(download, "--ffmpeg-location") + 1]);
        Assert.DoesNotContain("--limit-rate", download);
        Assert.DoesNotContain("--cookies-from-browser", download);

        // yt-dlp her biçim için sayacı sıfırlar (görüntü, sonra ses): birikir, geri gitmez.
        long[] seen;
        lock (progress)
        {
            seen = [.. progress];
        }

        Assert.Equal(seen.Order(), seen);
        Assert.Equal(1500, seen[^1]);
    }

    [Fact]
    public async Task Speed_limit_is_passed_once_at_start_and_user_name_wins_over_title()
    {
        var runner = new FakeYtDlpRunner();
        var folder = Folder("limit");
        var manager = NewManager(runner);
        var id = manager.Add(Req(folder, fileName: "Benim adım.mkv", selector: "ba[ext=m4a]/ba", limit: 4096)).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Completed);

        var download = runner.Calls.Single(call => !call.Contains("-J"));
        Assert.Equal("4096", download[Array.IndexOf(download, "--limit-rate") + 1]);
        Assert.Equal("ba[ext=m4a]/ba", download[Array.IndexOf(download, "-f") + 1]);
        Assert.Equal(Path.Combine(folder, "Benim adım.mp4"), manager.Get(id)!.FinalPath); // bilinen uzantı kırpılır, uzantıyı yt-dlp seçer
    }

    [Fact]
    public async Task Existing_target_is_never_overwritten()
    {
        var runner = new FakeYtDlpRunner();
        var folder = Folder("collision");
        await File.WriteAllTextAsync(Path.Combine(folder, "Örnek kayıt.mp4"), "kullanıcının dosyası");
        var manager = NewManager(runner);
        var id = manager.Add(Req(folder)).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Completed);

        var item = manager.Get(id)!;
        Assert.Equal(Path.Combine(folder, "Örnek kayıt (1).mp4"), item.FinalPath);
        Assert.Equal("kullanıcının dosyası", await File.ReadAllTextAsync(Path.Combine(folder, "Örnek kayıt.mp4")));

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.Empty(result.FailedPaths);
        Assert.False(File.Exists(item.FinalPath));
        Assert.Equal("kullanıcının dosyası", await File.ReadAllTextAsync(Path.Combine(folder, "Örnek kayıt.mp4")));
    }

    // ---- kuyruk: duraklat / devam / sil ----

    [Fact]
    public async Task Pause_kills_the_process_and_resume_runs_the_same_command_without_asking_info_again()
    {
        var runner = new FakeYtDlpRunner { BlockDownload = true };
        var folder = Folder("pause");
        var manager = NewManager(runner);
        var id = manager.Add(Req(folder)).Id;
        manager.Start();
        await runner.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await WaitStateAsync(manager, id, DownloadState.Downloading);

        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(id));
        Assert.True(runner.LastToken.IsCancellationRequested); // süreç ağacı öldürme yolu: iptal belirteci
        var paused = manager.Get(id)!;
        Assert.Equal(DownloadState.Paused, paused.State);
        Assert.Null(paused.FinalPath);
        Assert.True(File.Exists(Path.Combine(Staging(paused), "media.f137.mp4.part"))); // .part kalır
        var firstDownload = runner.Calls.Single(call => !call.Contains("-J"));

        runner.BlockDownload = false;
        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed);

        Assert.Equal(1, runner.Calls.Count(call => call.Contains("-J"))); // başlık/canlı denetimi yalnız ilk çalıştırmada
        var downloads = runner.Calls.Where(call => !call.Contains("-J")).ToArray();
        Assert.Equal(2, downloads.Length);
        Assert.Equal(firstDownload, downloads[1]); // devam = aynı komut
        var done = manager.Get(id)!;
        Assert.True(File.Exists(done.FinalPath));
        Assert.False(Directory.Exists(Staging(done)));
    }

    [Fact]
    public async Task Remove_paused_item_cleans_only_its_own_staging_files()
    {
        var runner = new FakeYtDlpRunner { BlockDownload = true };
        var folder = Folder("remove");
        await File.WriteAllTextAsync(Path.Combine(folder, "yabancı.mp4"), "dokunma");
        var manager = NewManager(runner);
        var id = manager.Add(Req(folder)).Id;
        manager.Start();
        await runner.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await manager.PauseAsync(id);
        var item = manager.Get(id)!;
        var staging = Staging(item);
        var own = Path.Combine(staging, "media.f137.mp4.part");
        var foreign = Path.Combine(staging, "notlarım.txt");
        await File.WriteAllTextAsync(foreign, "yabancı");
        Assert.True(File.Exists(own));

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);

        Assert.True(result.Removed);
        Assert.False(File.Exists(own));
        Assert.True(File.Exists(foreign));
        Assert.Contains(foreign, result.SkippedPaths);
        Assert.Empty(result.FailedPaths);
        Assert.Equal("dokunma", await File.ReadAllTextAsync(Path.Combine(folder, "yabancı.mp4")));
    }

    [Fact]
    public async Task Remove_paused_item_without_foreign_files_removes_the_staging_directory()
    {
        var runner = new FakeYtDlpRunner { BlockDownload = true };
        var manager = NewManager(runner);
        var id = manager.Add(Req(Folder("remove-clean"))).Id;
        manager.Start();
        await runner.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await manager.PauseAsync(id);
        var staging = Staging(manager.Get(id)!);
        Assert.True(Directory.Exists(staging));

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.Empty(result.SkippedPaths);
        Assert.False(Directory.Exists(staging));

    }

    [Fact]
    public async Task Remove_without_file_deletion_touches_nothing()
    {
        var manager = NewManager();
        var item = manager.Add(Req(Folder("remove-keep"), start: false));
        var staging = Staging(item);
        Directory.CreateDirectory(staging);
        await File.WriteAllTextAsync(Path.Combine(staging, "media.mp4.part"), "x");

        Assert.True((await manager.RemoveWithResultAsync(item.Id, deleteFiles: false)).Removed);
        Assert.True(File.Exists(Path.Combine(staging, "media.mp4.part")));
    }

    // ---- kuyruk: hatalar ----

    [Fact]
    public async Task Missing_yt_dlp_fails_before_creating_anything_with_install_action()
    {
        var runner = new FakeYtDlpRunner();
        var folder = Folder("no-ytdlp");
        var manager = NewManager(runner, ytDlp: false);
        var id = manager.Add(Req(folder)).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Failed);

        var item = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.YtDlpNotFound, item.ErrorCode);
        Assert.Empty(runner.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
        var info = ErrorCatalog.Get(item.ErrorCode!.Value);
        Assert.Equal(SuggestedAction.InstallYtDlp, info.Action);
        Assert.Equal("yt-dlp'yi kur", info.ActionLabel);
        Assert.NotEqual(ErrorCatalog.LabelOf(SuggestedAction.InstallTool), info.ActionLabel);
    }

    [Theory]
    [InlineData("ERROR: [youtube] x: Sign in to confirm you're not a bot", BoltFetchErrorCode.YtDlpSignInRequired, SuggestedAction.None)]
    [InlineData("ERROR: unable to download video data: HTTP Error 429: Too Many Requests", BoltFetchErrorCode.YtDlpRateLimited, SuggestedAction.ResumeLater)]
    [InlineData("ERROR: [youtube] x: Video unavailable", BoltFetchErrorCode.YtDlpUnavailable, SuggestedAction.CheckUrl)]
    [InlineData("ERROR: something unexpected happened", BoltFetchErrorCode.YtDlpFailed, SuggestedAction.Retry)]
    [InlineData("ERROR: This video is DRM protected", BoltFetchErrorCode.MediaEncrypted, SuggestedAction.None)]
    public async Task Process_failures_map_to_catalog_codes(string stderr, BoltFetchErrorCode expected, SuggestedAction action)
    {
        var runner = new FakeYtDlpRunner { Exit = 1, Stderr = [stderr] };
        var manager = NewManager(runner);
        var id = manager.Add(Req(Folder("errors-" + (int)expected))).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Failed);

        var item = manager.Get(id)!;
        Assert.Equal(expected, item.ErrorCode);
        Assert.Equal(action, ErrorCatalog.Get(expected).Action);
        Assert.DoesNotContain("youtube.com", item.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase); // iletide adres yok
        if (expected == BoltFetchErrorCode.YtDlpSignInRequired)
        {
            Assert.Contains("çerez", ErrorCatalog.Get(expected).Detail!, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Live_stream_is_rejected_before_any_download_starts()
    {
        var runner = new FakeYtDlpRunner { Info = """{"id":"live","title":"Canlı","is_live":true}""" };
        var folder = Folder("live");
        var manager = NewManager(runner);
        var id = manager.Add(Req(folder)).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Failed);

        Assert.Equal(BoltFetchErrorCode.MediaLiveStreamNotSupported, manager.Get(id)!.ErrorCode);
        Assert.Equal("-J", Assert.Single(runner.Calls)[0]);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Separate_audio_and_video_without_ffmpeg_fails_with_the_ffmpeg_install_action_but_a_single_format_does_not()
    {
        var folder = Folder("no-ffmpeg");
        var runner = new FakeYtDlpRunner();
        var manager = NewManager(runner, ffmpeg: false);
        var id = manager.Add(Req(folder)).Id; // varsayılan "bv*+ba/b" birleştirme ister
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.MediaMuxerRequired, manager.Get(id)!.ErrorCode);
        Assert.Equal(SuggestedAction.InstallTool, ErrorCatalog.Get(BoltFetchErrorCode.MediaMuxerRequired).Action);
        Assert.Empty(runner.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));

        var single = manager.Add(Req(folder, selector: "b", url: new Uri("https://youtu.be/other123"))).Id;
        await WaitStateAsync(manager, single, DownloadState.Completed);
        Assert.DoesNotContain("--ffmpeg-location", runner.Calls.Single(call => !call.Contains("-J")));
    }

    [Fact]
    public async Task Queue_and_add_window_agree_on_which_selectors_need_ffmpeg()
    {
        foreach (var choice in YtDlpClient.BuildChoices(System.Text.Json.JsonSerializer.Deserialize(VideoJson, YtDlpJsonContextForTests())!))
        {
            var runner = new FakeYtDlpRunner();
            var folder = Folder("agree-" + Guid.NewGuid().ToString("N"));
            var manager = NewManager(runner, ffmpeg: false);
            var id = manager.Add(Req(folder, selector: choice.FormatSelector)).Id;
            manager.Start();
            await WaitUntilAsync(() => manager.Get(id)!.State is DownloadState.Completed or DownloadState.Failed, choice.Label);

            var needs = YtDlpClient.SelectorNeedsFfmpeg(choice.FormatSelector);
            Assert.Equal(needs, manager.Get(id)!.ErrorCode == BoltFetchErrorCode.MediaMuxerRequired);

            using var vm = NewAddViewModel(new FakeYtDlpRunner());
            await WaitUntilAsync(() => !vm.IsProbing && vm.YouTubeChoices.Count > 1, "kaliteler");
            vm.SelectedYouTubeChoice = vm.YouTubeChoices.Single(item => item.Label == choice.Label);
            Assert.Equal(needs, vm.FfmpegMissing);
        }
    }

    private static System.Text.Json.Serialization.Metadata.JsonTypeInfo<YtDlpVideoInfo> YtDlpJsonContextForTests() =>
        YtDlpJsonContext.Default.YtDlpVideoInfo;

    [Fact]
    public async Task Progress_lines_on_stderr_are_reported_and_kept_out_of_the_error_window()
    {
        // --print sessiz kipi (--quiet) ima eder; yt-dlp ilerleme şablonunu stderr'e yazabilir. Yol (--print) stdout'ta kalır.
        var output = Path.Combine(_dir, "stderr-progress");
        var runner = new StderrProgressRunner(output + ".mp4");
        var progress = new List<YtDlpProgress>();
        var result = await new YtDlpClient("fake.exe", runner).DownloadAsync(VideoUrl, "b", output, new YtDlpOptions(),
            new InlineProgress<YtDlpProgress>(progress.Add));
        Assert.Equal(output + ".mp4", result);
        Assert.Equal(32, progress.Count);
        Assert.Equal(new YtDlpProgress(10, 100, null, 5.0), progress[0]);
        Assert.Equal(new YtDlpProgress(100, 100, null, null), progress[1]);

        runner.Exit = 1;
        progress.Clear();
        var error = await Assert.ThrowsAsync<YtDlpException>(() => new YtDlpClient("fake.exe", runner).DownloadAsync(
            VideoUrl, "b", output, new YtDlpOptions(), new InlineProgress<YtDlpProgress>(progress.Add)));
        Assert.Equal(YtDlpErrorCode.RateLimited, error.Code); // BF satırları son 20 satırlık hata penceresini doldurmadı
    }

    [Fact]
    public async Task Hand_edited_queue_cannot_point_yt_dlp_at_an_arbitrary_site()
    {
        var folder = Folder("tampered-url");
        var first = NewManager();
        var id = first.Add(Req(folder, start: false)).Id;
        await first.DisposeAsync();
        var json = (await File.ReadAllTextAsync(QueuePath)).Replace(VideoUrl.AbsoluteUri, "https://video.example.test/x", StringComparison.Ordinal);
        await File.WriteAllTextAsync(QueuePath, json);

        var runner = new FakeYtDlpRunner();
        var manager = NewManager(runner);
        Assert.Equal("video.example.test", manager.Get(id)!.Url.Host);
        Assert.True(manager.Resume(id));
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.YtDlpFailed, manager.Get(id)!.ErrorCode);
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData("media.mp4", true)]
    [InlineData("media.f137.mp4", true)]
    [InlineData("media.f137.mp4.part", true)]
    [InlineData("media.f140.m4a.ytdl", true)]
    [InlineData("media.temp.mp4", true)]
    [InlineData("media.f137.mp4.part-Frag12", true)]
    [InlineData("MEDIA.MP4", true)]
    [InlineData("media.notlar.txt", false)]
    [InlineData("media.txt", false)]
    [InlineData("media.", false)]
    [InlineData("media.mp4.bak", false)]
    [InlineData("media2.mp4", false)]
    [InlineData("notlarım.txt", false)]
    public void Only_known_ytdlp_names_are_owned(string name, bool owned) =>
        Assert.Equal(owned, DownloadManager.IsOwnStagingName(name));

    [Fact]
    public async Task Cleanup_keeps_media_prefixed_foreign_files()
    {
        var runner = new FakeYtDlpRunner { BlockDownload = true };
        var manager = NewManager(runner);
        var id = manager.Add(Req(Folder("foreign-media"))).Id;
        manager.Start();
        await runner.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await manager.PauseAsync(id);
        var staging = Staging(manager.Get(id)!);
        var foreign = Path.Combine(staging, "media.notlar.txt");
        await File.WriteAllTextAsync(foreign, "yabancı");

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(File.Exists(foreign));
        Assert.Contains(foreign, result.SkippedPaths);
        Assert.False(File.Exists(Path.Combine(staging, "media.f137.mp4.part")));
    }

    [Fact]
    public async Task Staging_path_that_is_a_file_or_reparse_point_is_refused_before_anything_is_written()
    {
        var folder = Folder("bad-staging");
        var runner = new FakeYtDlpRunner();
        var manager = NewManager(runner);
        var item = manager.Add(Req(folder, start: false));
        var staging = Staging(item);
        await File.WriteAllTextAsync(staging, "dosya");
        manager.Resume(item.Id);
        manager.Start();
        await WaitStateAsync(manager, item.Id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.DiskWriteFailed, manager.Get(item.Id)!.ErrorCode);
        Assert.Empty(runner.Calls);
        File.Delete(staging);

        var target = Folder("link-target");
        try
        {
            Directory.CreateSymbolicLink(staging, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return; // bu ortamda bağlantı oluşturulamıyor; dosya durumu yukarıda sınandı
        }

        Assert.True(manager.Retry(item.Id));
        await WaitUntilAsync(() => manager.Get(item.Id)!.State == DownloadState.Failed && manager.Get(item.Id)!.ErrorCode == BoltFetchErrorCode.DiskWriteFailed, "bağlantı reddi");
        Assert.Empty(runner.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Directory.Delete(staging);
    }

    [Fact]
    public async Task Crash_between_move_and_completed_record_completes_without_redownload()
    {
        var folder = Folder("crash");
        var first = NewManager();
        var id = first.Add(Req(folder, start: false, fileName: "klip")).Id;
        await first.DisposeAsync();
        var target = Path.Combine(folder, "klip.mp4");
        await File.WriteAllTextAsync(target, "taşınmış");
        var marker = "\"PendingFinalPath\": " + JsonSerializer.Serialize(target);
        var json = (await File.ReadAllTextAsync(QueuePath)).Replace("\"PendingFinalPath\": null", marker, StringComparison.Ordinal);
        Assert.Contains("PendingFinalPath", json, StringComparison.Ordinal);
        await File.WriteAllTextAsync(QueuePath, json);

        var runner = new FakeYtDlpRunner();
        var manager = NewManager(runner);
        Assert.Equal(target, manager.Get(id)!.PendingFinalPath); // kapat/aç: işaret kalıcı
        Assert.True(manager.Resume(id));
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Completed);
        var item = manager.Get(id)!;
        Assert.Equal(target, item.FinalPath);
        Assert.Null(item.PendingFinalPath);
        Assert.Empty(runner.Calls);
        Assert.Equal("taşınmış", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task Pending_marker_with_missing_target_is_ignored_and_the_item_runs_again()
    {
        var folder = Folder("crash-missing");
        var first = NewManager();
        var id = first.Add(Req(folder, start: false, fileName: "klip")).Id;
        await first.DisposeAsync();
        var target = Path.Combine(folder, "klip.mp4");
        var marker = "\"PendingFinalPath\": " + JsonSerializer.Serialize(target);
        await File.WriteAllTextAsync(QueuePath, (await File.ReadAllTextAsync(QueuePath)).Replace("\"PendingFinalPath\": null", marker, StringComparison.Ordinal));

        var runner = new FakeYtDlpRunner();
        var manager = NewManager(runner);
        manager.Resume(id);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.NotEmpty(runner.Calls);
        Assert.Equal(target, manager.Get(id)!.FinalPath);
        Assert.Null(manager.Get(id)!.PendingFinalPath);
    }

    [Fact]
    public async Task Ipc_rejects_youtube_hint_for_non_youtube_addresses()
    {
        foreach (var (url, ok) in new[] { ("https://video.example.test/x", false), (VideoUrl.AbsoluteUri, true) })
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> { ["v"] = 1, ["kind"] = "add", ["url"] = url, ["start"] = false, ["media"] = "youtube" });
            using var stream = new MemoryStream();
            var length = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
            await stream.WriteAsync(length);
            await stream.WriteAsync(body);
            stream.Position = 0;
            if (ok)
            {
                Assert.Equal(MediaKind.YouTube, (await IpcProtocol.ReadMessageAsync(stream)).Capture?.Media);
            }
            else
            {
                await Assert.ThrowsAsync<IpcProtocolException>(() => IpcProtocol.ReadMessageAsync(stream));
            }
        }
    }

    [Theory]
    [InlineData("outside")]
    [InlineData("wrongprefix")]
    public async Task Reported_output_path_must_be_a_media_file_inside_the_item_staging_directory(string mode)
    {
        var folder = Folder("evil-" + mode);
        var runner = new FakeYtDlpRunner
        {
            ReportPath = (staging, _) =>
            {
                var path = mode == "outside" ? Path.Combine(folder, "evil.mp4") : Path.Combine(staging, "other.mp4");
                File.WriteAllText(path, "x");
                return path;
            },
        };
        var manager = NewManager(runner);
        var id = manager.Add(Req(folder)).Id;
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Failed);

        Assert.Equal(BoltFetchErrorCode.YtDlpFailed, manager.Get(id)!.ErrorCode);
        Assert.Null(manager.Get(id)!.FinalPath);
        Assert.DoesNotContain(Directory.EnumerateFiles(folder), path => Path.GetFileName(path).StartsWith("Örnek", StringComparison.Ordinal));
        if (mode == "outside")
        {
            Assert.True(File.Exists(Path.Combine(folder, "evil.mp4"))); // taşınmadı, silinmedi
        }
    }

    // ---- kuyruk: doğrulama ve kalıcılık ----

    [Fact]
    public void Add_accepts_only_youtube_pages_and_safe_selectors()
    {
        var manager = NewManager();
        var folder = Folder("validate");
        Assert.Throws<ArgumentException>(() => manager.Add(Req(folder, url: new Uri("https://video.example.test/watch?v=abc"))));
        Assert.Throws<ArgumentException>(() => manager.Add(Req(folder, url: new Uri("https://www.youtube.com/playlist?list=PL1"))));
        Assert.Throws<ArgumentException>(() => manager.Add(Req(folder, selector: "--exec=calc")));
        Assert.Throws<ArgumentException>(() => manager.Add(Req(folder, selector: "ba\nbv")));

        var ok = manager.Add(new AddDownloadRequest
        {
            Uri = VideoUrl, TargetFolder = folder, Media = MediaKind.YouTube, MaxHeight = 720, StartImmediately = false, ApplyCategory = false,
        });
        Assert.Null(ok.MaxHeight);
        Assert.Equal(YtDlpClient.BestFormatSelector, ok.FormatSelector);
        Assert.Equal(1, ok.Connections);
    }

    [Fact]
    public async Task Youtube_item_survives_close_and_open_and_unsafe_selector_in_the_file_falls_back()
    {
        var folder = Folder("persist");
        var first = NewManager();
        var id = first.Add(Req(folder, start: false, fileName: "klip", selector: "ba/b")).Id;
        await first.DisposeAsync();

        var reopened = NewManager();
        var item = reopened.Get(id)!;
        Assert.Equal(MediaKind.YouTube, item.Media);
        Assert.Equal("ba/b", item.FormatSelector);
        Assert.Equal("klip", item.FileName);
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.Contains("\"YouTube\"", await File.ReadAllTextAsync(QueuePath), StringComparison.Ordinal);
        await reopened.DisposeAsync();

        var json = (await File.ReadAllTextAsync(QueuePath)).Replace("\"ba/b\"", "\"--exec=calc\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(QueuePath, json);
        var tampered = NewManager();
        Assert.Equal(YtDlpClient.BestFormatSelector, tampered.Get(id)!.FormatSelector);
    }

    [Fact]
    public void Base_name_is_sanitized_trimmed_and_falls_back_to_video_id()
    {
        Assert.Equal("Örnek", DownloadManager.YouTubeBaseName("Örnek.MP4", "başlık", VideoUrl));
        Assert.Equal("başlık", DownloadManager.YouTubeBaseName(null, "başlık", VideoUrl));
        Assert.Equal("sample123", DownloadManager.YouTubeBaseName(null, "  ", VideoUrl));
        Assert.Equal("video", DownloadManager.YouTubeBaseName(null, null, new Uri("https://example.test/")));
        Assert.True(DownloadManager.YouTubeBaseName(null, new string('a', 400), VideoUrl).Length <= 120);
        var traversal = DownloadManager.YouTubeBaseName(null, @"..\..\Windows\sistem", VideoUrl);
        Assert.DoesNotContain('\\', traversal);
        Assert.DoesNotContain("..", traversal, StringComparison.Ordinal);
    }

    // ---- adres, IPC, ayar, hata kataloğu ----

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL1", true)]
    [InlineData("https://youtube.com/watch?v=abc", true)]
    [InlineData("https://m.youtube.com/watch?feature=share&v=abc", true)]
    [InlineData("https://youtu.be/abc123", true)]
    [InlineData("https://www.youtube.com/shorts/abc123", true)]
    [InlineData("http://www.youtube.com/watch?v=abc", true)]
    [InlineData("https://www.youtube.com/", false)]
    [InlineData("https://www.youtube.com/watch", false)]
    [InlineData("https://www.youtube.com/watch?v=", false)]
    [InlineData("https://www.youtube.com/playlist?list=PL1", false)]
    [InlineData("https://www.youtube.com/channel/UCabc", false)]
    [InlineData("https://www.youtube.com/@kanal", false)]
    [InlineData("https://youtube.com.evil.test/watch?v=abc", false)]
    [InlineData("https://notyoutube.com/watch?v=abc", false)]
    [InlineData("https://evilyoutu.be/abc", false)]
    [InlineData("https://music.youtube.com/watch?v=abc", false)]
    [InlineData("https://user:pass@www.youtube.com/watch?v=abc", false)]
    [InlineData("https://www.youtube.com:8443/watch?v=abc", false)]
    [InlineData("https://youtu.be/a/b", false)]
    [InlineData("ftp://www.youtube.com/watch?v=abc", false)]
    [InlineData("https://www.youtube.com/watch?v=a%20b", false)]
    public void Youtube_url_detection_uses_exact_hosts_and_video_pages_only(string address, bool expected) =>
        Assert.Equal(expected, MediaDetector.IsYouTubeUrl(new Uri(address)));

    [Fact]
    public async Task Ipc_round_trips_the_youtube_hint_and_rejects_unknown_values()
    {
        using var stream = new MemoryStream();
        await IpcProtocol.WriteMessageAsync(stream, new CommandLineRequest(CommandKind.Add, VideoUrl, true, Capture: new CaptureOptions { Media = MediaKind.YouTube }));
        stream.Position = 0;
        Assert.Equal(MediaKind.YouTube, (await IpcProtocol.ReadMessageAsync(stream)).Capture?.Media);

        Assert.True(NativeCaptureMetadata.TryParse("{\"media\":\"youtube\"}"u8.ToArray(), out var metadata, out _));
        Assert.Equal(MediaKind.YouTube, metadata.Media);
        Assert.True(CaptureValidator.TryValidate(null, null, null, out var options, out _, media: "youtube"));
        Assert.Equal(MediaKind.YouTube, options!.Media);
        Assert.Equal("youtube", MediaDetector.ToHint(MediaKind.YouTube));
        foreach (var bad in new[] { "YouTube ", "yt-dlp", "file", "" })
        {
            Assert.False(CaptureValidator.TryValidate(null, null, null, out _, out var error, media: bad), bad);
            Assert.DoesNotContain("yt-dlp", error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Settings_validate_normalize_and_persist_the_yt_dlp_path()
    {
        var path = Path.Combine(_dir, "tools", "yt-dlp.exe");
        Assert.Empty(new AppSettings { YtDlpPath = path }.Validate());
        Assert.Empty(new AppSettings { YtDlpPath = "  " }.Validate());
        Assert.Single(new AppSettings { YtDlpPath = Path.Combine(_dir, "tools", "youtube-dl.exe") }.Validate());
        Assert.Single(new AppSettings { YtDlpPath = "yt-dlp.exe" }.Validate());
        Assert.Null(new AppSettings { YtDlpPath = " " }.Normalize().YtDlpPath);
        Assert.Equal(path, new AppSettings { YtDlpPath = $" \"{path}\" " }.Normalize().YtDlpPath);

        var store = new SettingsStore(Path.Combine(_dir, "settings", "settings.json"), disableDefaultProtector: true);
        store.Save(new AppSettings { YtDlpPath = path, YouTubeNoticeShown = true });
        var loaded = store.Load().Settings;
        Assert.Equal(path, loaded.YtDlpPath);
        Assert.True(loaded.YouTubeNoticeShown);
        Assert.False(new AppSettings().YouTubeNoticeShown);
    }

    [Fact]
    public void New_error_codes_have_distinct_catalog_entries()
    {
        foreach (var code in new[]
        {
            BoltFetchErrorCode.YtDlpNotFound, BoltFetchErrorCode.YtDlpSignInRequired, BoltFetchErrorCode.YtDlpUnavailable,
            BoltFetchErrorCode.YtDlpRateLimited, BoltFetchErrorCode.YtDlpFailed,
        })
        {
            var info = ErrorCatalog.Get(code);
            Assert.False(string.IsNullOrWhiteSpace(info.Message));
            Assert.NotEqual(ErrorCatalog.Get(BoltFetchErrorCode.Unknown).Message, info.Message);
        }

        Assert.Equal("ffmpeg'i kur", ErrorCatalog.LabelOf(SuggestedAction.InstallTool));
    }

    [Fact]
    public void Item_row_shows_a_youtube_badge_not_hls()
    {
        var item = new DownloadItem
        {
            Id = Guid.NewGuid(), Url = VideoUrl, TargetFolder = _dir, Media = MediaKind.YouTube, State = DownloadState.Downloading,
        };
        var row = new DownloadItemViewModel(item);
        Assert.True(row.IsStream);
        Assert.True(row.IsYouTube);
        Assert.False(row.IsHls);
        Assert.Equal("YouTube", row.StreamBadge);
        Assert.Contains("yt-dlp", row.StreamBadgeTooltip, StringComparison.Ordinal);
    }

    // ---- masaüstü: Ekle penceresi ----

    private AddUrlViewModel NewAddViewModel(FakeYtDlpRunner runner, AppSettings? settings = null, SetupDialogs? dialogs = null, string? ytDlp = FakeYtDlp,
        string? ffmpeg = null, string? version = null, Action? onNotice = null, YtDlpSetupService? setup = null) =>
        new(new DownloadEngine(), dialogs ?? new SetupDialogs(), settings ?? new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false },
            VideoUrl.AbsoluteUri, null, null,
            new YouTubeServices
            {
                FindYtDlp = _ => ytDlp,
                FindFfmpeg = _ => ffmpeg,
                Runner = runner,
                VersionRunner = new VersionRunner(version ?? DateTime.Today.ToString("yyyy.MM.dd", System.Globalization.CultureInfo.InvariantCulture)),
                YtDlpSetup = setup ?? YtDlpSetupService.Default,
            }, onNotice);

    [Fact]
    public async Task Add_view_model_lists_qualities_names_from_title_and_requests_youtube_without_session_data()
    {
        var runner = new FakeYtDlpRunner();
        var notices = 0;
        using var vm = NewAddViewModel(runner, onNotice: () => notices++);
        Assert.True(vm.IsYouTube);
        Assert.False(vm.IsHls);
        Assert.False(vm.IsDash);
        Assert.True(vm.IsStream);
        Assert.False(vm.IsHeightStream);
        Assert.Equal(AddUrlViewModel.YouTubeNoticeText, vm.YouTubeNotice);
        vm.Cookie = "SID=gizli";
        vm.OtherHeaders = "X-Test: 1";

        await WaitUntilAsync(() => !vm.IsProbing && vm.YouTubeChoices.Count > 1, "YouTube kaliteleri");

        Assert.Equal(["En iyi (video+ses)", "1080p", "720p", "Yalnız ses (m4a)"], vm.YouTubeChoices.Select(choice => choice.Label));
        Assert.Equal("Örnek kayıt", vm.FileName);
        Assert.Contains("Örnek kayıt", vm.PreviewText, StringComparison.Ordinal);
        Assert.True(vm.FfmpegMissing); // en iyi = ayrı ses+görüntü ve ffmpeg yok
        Assert.False(vm.YtDlpMissing);
        Assert.Equal("-J", Assert.Single(runner.Calls)[0]);

        // Kuyruk '+' içeren her seçiciyi birleştirme sayar: pencere de aynı kararı vermeli (720p seçici '+' içerir).
        vm.SelectedYouTubeChoice = vm.YouTubeChoices.Single(choice => choice.Label == "720p");
        Assert.True(vm.FfmpegMissing);
        vm.SelectedYouTubeChoice = vm.YouTubeChoices.Single(choice => choice.Label == "Yalnız ses (m4a)");
        Assert.False(vm.FfmpegMissing);
        vm.SelectedYouTubeChoice = vm.YouTubeChoices.Single(choice => choice.Label == "720p");
        vm.AddCommand.Execute(null);

        var request = Assert.Single(vm.Result);
        Assert.Equal(MediaKind.YouTube, request.Media);
        Assert.Equal("bv*[height<=720]+ba/b[height<=720]", request.FormatSelector);
        Assert.Equal("Örnek kayıt", request.FileName);
        Assert.Empty(request.Headers);
        Assert.Null(request.Cookie);
        Assert.Null(request.ExpectedHash);
        Assert.Null(request.MaxHeight);
        Assert.Equal(1, notices); // not Ekle'ye basılınca bir kez gösterilmiş sayılır
    }

    [Fact]
    public async Task Usage_notice_is_not_shown_again_once_the_setting_is_set()
    {
        using var vm = NewAddViewModel(new FakeYtDlpRunner(),
            new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false, YouTubeNoticeShown = true });
        Assert.Null(vm.YouTubeNotice);
        await WaitUntilAsync(() => !vm.IsProbing && vm.YouTubeChoices.Count > 1, "kaliteler");
        Assert.Null(vm.YouTubeNotice);
    }

    [Fact]
    public async Task Live_stream_blocks_adding_with_a_clear_message()
    {
        var runner = new FakeYtDlpRunner { Info = """{"id":"live","title":"Canlı","is_live":true}""" };
        using var vm = NewAddViewModel(runner);
        await WaitUntilAsync(() => !vm.IsProbing && vm.YouTubeBlocked, "canlı yayın");

        Assert.Contains("Canlı yayın", vm.PreviewText, StringComparison.Ordinal);
        Assert.False(vm.AddCommand.CanExecute(null));
    }

    [Fact]
    public async Task Missing_yt_dlp_offers_install_and_declined_consent_sends_nothing()
    {
        await using var server = await MockDashServer.StartAsync();
        var runner = new FakeYtDlpRunner();
        var dialogs = new SetupDialogs { Approve = false };
        var setup = new YtDlpSetupService(new YtDlpInstaller(
            new ToolSource(new Uri(server.BaseUri, "yt-dlp.exe"), new Uri(server.BaseUri, "SHA2-256SUMS")), Path.Combine(_dir, "tools-ytdlp")));
        using var vm = NewAddViewModel(runner, dialogs: dialogs, ytDlp: null, setup: setup);
        await WaitUntilAsync(() => !vm.IsProbing && vm.YtDlpMissing, "yt-dlp yok");

        Assert.Contains("yt-dlp", vm.PreviewText, StringComparison.Ordinal);
        Assert.Empty(runner.Calls);
        Assert.True(vm.AddCommand.CanExecute(null)); // kullanıcı yine de ekleyebilir; öğe "yt-dlp bulunamadı" ile durur

        await vm.InstallYtDlpCommand.ExecuteAsync(null);
        Assert.Empty(server.Requests);
        Assert.Equal(1, dialogs.ConsentAsked);
        Assert.Equal(0, dialogs.ProgressShown);
        Assert.False(Directory.Exists(Path.Combine(_dir, "tools-ytdlp")));
    }

    [Fact]
    public async Task Stale_boltfetch_copy_asks_before_updating_and_rejection_continues_with_the_current_version()
    {
        var runner = new FakeYtDlpRunner();
        var dialogs = new SetupDialogs { Approve = false };
        using var vm = NewAddViewModel(runner, dialogs: dialogs, ytDlp: YtDlpLocator.ManagedPath, version: "2020.01.01");
        await WaitUntilAsync(() => !vm.IsProbing && vm.YouTubeChoices.Count > 1, "eski sürümle devam");

        Assert.Equal(1, dialogs.ConfirmAsked);
        Assert.Equal(0, dialogs.ConsentAsked); // onaylanmadan indirme akışı hiç başlamaz
        Assert.Contains("60 günden eski", vm.PreviewText, StringComparison.Ordinal);
        Assert.Equal("-J", Assert.Single(runner.Calls)[0]);
    }

    [Fact]
    public async Task Stale_user_owned_copy_is_never_replaced_and_only_warns()
    {
        var dialogs = new SetupDialogs();
        using var vm = NewAddViewModel(new FakeYtDlpRunner(), dialogs: dialogs, ytDlp: FakeYtDlp, version: "2020.01.01");
        await WaitUntilAsync(() => !vm.IsProbing && vm.YouTubeChoices.Count > 1, "uyarı");

        Assert.Equal(0, dialogs.ConfirmAsked);
        Assert.Contains("60 günden eski", vm.PreviewText, StringComparison.Ordinal);
    }

    // ---- masaüstü: ayarlar, onay metni, ana model ----

    [Fact]
    public void Yt_dlp_consent_message_names_its_own_source_and_license_and_not_ffmpeg()
    {
        var info = new ToolInstallInfo("yt-dlp", new Uri("https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe"), 18 * 1024 * 1024, "Unlicense");
        var message = YtDlpSetupService.BuildConsentMessage(info);

        Assert.Contains("github.com/yt-dlp/yt-dlp", message, StringComparison.Ordinal);
        Assert.Contains("Unlicense", message, StringComparison.Ordinal);
        Assert.Contains("~", message, StringComparison.Ordinal);
        Assert.Contains("SHA-256", message, StringComparison.Ordinal);
        Assert.DoesNotContain("ffmpeg", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BtbN", message, StringComparison.Ordinal);
        Assert.Contains("hakkınız olan", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Settings_view_model_shows_status_checks_version_only_on_request_and_saves_the_path()
    {
        await using var server = await MockDashServer.StartAsync();
        var fake = Path.Combine(_dir, "my", "yt-dlp.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        await File.WriteAllTextAsync(fake, "x");
        var dialogs = new SetupDialogs { Approve = false, PickedFile = fake };
        var versions = new VersionRunner("2020.01.01");
        var setup = new YtDlpSetupService(new YtDlpInstaller(
            new ToolSource(new Uri(server.BaseUri, "yt-dlp.exe"), new Uri(server.BaseUri, "SHA2-256SUMS")), Path.Combine(_dir, "tools-settings-ytdlp")));
        var vm = new SettingsViewModel(new AppSettings(), dialogs, null, null,
            new YouTubeServices { FindYtDlp = path => path is not null && File.Exists(path) ? path : null, VersionRunner = versions, YtDlpSetup = setup });

        Assert.StartsWith("Bulunamadı", vm.YtDlpStatus, StringComparison.Ordinal);
        vm.BrowseYtDlpCommand.Execute(null);
        Assert.Equal(fake, vm.YtDlpPath);
        Assert.Equal("Bulundu: " + fake, vm.YtDlpStatus);
        Assert.Equal(0, versions.Calls); // sürüm yalnız kullanıcı isteyince okunur

        await vm.CheckYtDlpVersionCommand.ExecuteAsync(null);
        Assert.Equal(1, versions.Calls);
        Assert.Contains("60 günden eski", vm.YtDlpStatus, StringComparison.Ordinal);

        await vm.InstallYtDlpCommand.ExecuteAsync(null);
        await vm.UpdateYtDlpCommand.ExecuteAsync(null);
        Assert.Empty(server.Requests);
        Assert.Equal(2, dialogs.ConsentAsked);

        vm.SaveCommand.Execute(null);
        Assert.Equal(fake, vm.Result!.YtDlpPath);
        vm.YtDlpPath = Path.Combine(_dir, "my", "yt-dlp-wrong.exe");
        vm.SaveCommand.Execute(null);
        Assert.NotNull(vm.ErrorText);
    }

    [Fact]
    public async Task Queue_never_passes_session_data_to_yt_dlp_and_defaults_to_best_quality()
    {
        // MainViewModel.AddAndStart WPF Dispatcher gerektirir; kural parçaları (IsYouTubeUrl + Add) burada, başlık/çerez bırakma Core'da sınanır.
        var runner = new FakeYtDlpRunner();
        var manager = NewManager(runner);
        var item = manager.Add(new AddDownloadRequest
        {
            Uri = VideoUrl, TargetFolder = Folder("addstart"), Media = MediaKind.YouTube, StartImmediately = true, ApplyCategory = false,
            Headers = [new("Referer", "https://www.youtube.com/")], Cookie = "SID=gizli",
        });
        manager.Start();
        await WaitStateAsync(manager, item.Id, DownloadState.Completed);
        Assert.Equal(YtDlpClient.BestFormatSelector, manager.Get(item.Id)!.FormatSelector);
        Assert.DoesNotContain(runner.Calls.SelectMany(call => call), argument => argument.Contains("SID=gizli", StringComparison.Ordinal));
    }

    // ---- uzantı bildirimi ----

    [Fact]
    public void Both_manifests_declare_active_tab_without_the_tabs_permission()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BoltFetch.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        foreach (var name in new[] { "manifest.json", "manifest.firefox.json" })
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root.FullName, "extension", name)));
            var permissions = document.RootElement.GetProperty("permissions").EnumerateArray().Select(value => value.GetString()).ToArray();
            Assert.Contains("activeTab", permissions);
            Assert.DoesNotContain("tabs", permissions);
            Assert.False(document.RootElement.TryGetProperty("host_permissions", out _));
        }
    }

    // ---- sahteler ----

    /// <summary>yt-dlp yerine: <c>-J</c> için sabit JSON, indirme için hazırlık dizinine dosya üretip yolunu <c>after_move</c> gibi basar.</summary>
    private sealed class FakeYtDlpRunner : IStreamingProcessRunner
    {
        private readonly object _gate = new();
        private readonly List<string[]> _calls = [];

        public string Info { get; init; } = VideoJson;
        public int Exit { get; init; }
        public string[] Stderr { get; init; } = [];
        public byte[] Payload { get; } = new byte[1500];
        public bool BlockDownload { get; set; }
        public Func<string, string, string>? ReportPath { get; init; }
        public TaskCompletionSource DownloadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken LastToken { get; private set; }
        public string? Executable { get; private set; }

        public IReadOnlyList<string[]> Calls
        {
            get
            {
                lock (_gate)
                {
                    return [.. _calls];
                }
            }
        }

        public async Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string> stdoutLine,
            Action<string> stderrLine, CancellationToken cancellationToken)
        {
            Executable = exe;
            lock (_gate)
            {
                _calls.Add([.. args]);
            }

            LastToken = cancellationToken;
            foreach (var line in Stderr)
            {
                stderrLine(line);
            }

            if (Exit != 0)
            {
                return new ProcessResult(Exit);
            }

            if (args[0] == "-J")
            {
                foreach (var line in Info.Split('\n'))
                {
                    stdoutLine(line);
                }

                return new ProcessResult(0);
            }

            var template = args[args.ToList().IndexOf("-o") + 1];
            var staging = Path.GetDirectoryName(template)!;
            Directory.CreateDirectory(staging);
            if (BlockDownload)
            {
                await File.WriteAllBytesAsync(Path.Combine(staging, "media.f137.mp4.part"), new byte[10], cancellationToken);
                DownloadStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            foreach (var line in new[] { "BF 100 1000 NA 50", "BF 1000 1000 NA 50", "BF 0 500 NA 20", "BF 500 500 NA 20" })
            {
                stdoutLine(line);
            }

            string reported;
            if (ReportPath is { } report)
            {
                reported = report(staging, template);
            }
            else
            {
                reported = template.Replace("%(ext)s", "mp4", StringComparison.Ordinal);
                await File.WriteAllBytesAsync(reported, Payload, cancellationToken);
                File.WriteAllText(Path.Combine(staging, "media.f140.m4a.part"), "artık"); // yt-dlp ara dosyası: staging ile silinir
            }

            stdoutLine(reported);
            return new ProcessResult(0);
        }
    }

    private sealed class StderrProgressRunner(string reportedPath) : IStreamingProcessRunner
    {
        public int Exit { get; set; }

        public Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string> stdoutLine,
            Action<string> stderrLine, CancellationToken cancellationToken)
        {
            foreach (var line in Enumerable.Repeat("BF 10 100 NA 5", 1).Concat(["BF 100 100 NA NA"]))
            {
                stderrLine(line);
            }

            for (var i = 0; i < 30; i++)
            {
                stderrLine("BF 50 100 NA 1"); // hata penceresini (20 satır) taşıracak kadar çok
            }

            if (Exit != 0)
            {
                stderrLine("ERROR: unable to download: HTTP Error 429: Too Many Requests");
                return Task.FromResult(new ProcessResult(Exit));
            }

            stdoutLine(reportedPath);
            return Task.FromResult(new ProcessResult(0));
        }
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class VersionRunner(string line) : IProcessRunner
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        public Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            Assert.Equal(["--version"], args);
            return Task.FromResult(new ProcessResult(0, line));
        }
    }

    private sealed record ToolSource(Uri ArchiveUri, Uri ChecksumsUri) : IToolSource;

    private sealed class SetupDialogs : IDialogService
    {
        public bool Approve { get; init; }
        public string? PickedFile { get; init; }
        public int ConsentAsked { get; private set; }
        public int ConfirmAsked { get; private set; }
        public int ProgressShown { get; private set; }

        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();

        public bool Confirm(string title, string message)
        {
            ConfirmAsked++;
            return false; // güncelleme sorusu: reddet → mevcut sürümle devam
        }

        public void ShowMessage(string title, string message) => throw new NotSupportedException();
        public string? PickFolder(string? initial) => throw new NotSupportedException();
        public string? PickFile(string title, string filter, string? initialFile = null) => PickedFile;

        public bool ConfirmToolInstall(ToolInstallInfo info)
        {
            ConsentAsked++;
            return Approve;
        }

        public void ShowToolInstallProgress(ToolInstallViewModel viewModel) => ProgressShown++;
    }
}
