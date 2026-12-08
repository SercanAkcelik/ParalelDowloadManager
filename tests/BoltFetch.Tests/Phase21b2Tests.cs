using System.Diagnostics;
using System.Text.Json.Nodes;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 21b-2: HLS'nin kuyruğa (DownloadManager) ve masaüstü ekleme penceresine bağlanması.</summary>
[Collection("Queue")]
public sealed class Phase21b2Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "hls-queue-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public Phase21b2Tests() => Directory.CreateDirectory(_dir);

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

    private DownloadManager NewManager(int budget = 8)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = QueuePath,
            HostConnectionBudget = budget,
            DisableDefaultSecretProtector = true,
            ProgressPersistInterval = TimeSpan.FromMilliseconds(50),
            FindFfmpeg = _ => null, // gerçek ffmpeg hiçbir testte bulunmaz/çalışmaz
        });
        _managers.Add(manager);
        return manager;
    }

    private static AddDownloadRequest Req(
        Uri uri, string folder, bool start = true, int? maxHeight = null, bool category = false, int connections = 1) => new()
    {
        Uri = uri,
        TargetFolder = folder,
        Connections = connections, // varsayılan tek işçi: duraklatma noktası belirli
        Media = MediaKind.Hls,
        MaxHeight = maxHeight,
        StartImmediately = start,
        ApplyCategory = category,
        HttpVersion = BoltFetch.Models.HttpVersionPreference.Http11,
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

    private static int SegmentRequests(MockHlsServer server) =>
        server.Requests.Count(request => request.PathAndQuery.StartsWith("/plain/", StringComparison.Ordinal));

    /// <summary>İlk <paramref name="count"/> segment bitince (tek işçi) kuyruktan duraklatma ister; iptal bir sonraki segmentten önce gelir.</summary>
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

    [Fact]
    public async Task Hls_item_completes_with_expected_bytes_and_progress()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("complete");
        var manager = NewManager();
        var progress = new List<BoltFetch.Telemetry.DownloadProgress>();
        manager.ItemProgress += args => progress.Add(args.Progress);
        var id = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Completed);
        var item = manager.Get(id)!;
        Assert.Equal(MediaKind.Hls, item.Media);
        Assert.Equal(Path.Combine(folder, "plain.ts"), item.FinalPath);
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(item.FinalPath!));
        Assert.Equal(MockHlsServer.Expected().Length, item.TotalBytes);
        Assert.Equal(item.TotalBytes, item.PersistedBytes);
        Assert.True(item.CanResume);
        Assert.Equal(["plain.ts"], Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)!).ToArray());
        Assert.NotEmpty(progress);
        Assert.Contains(progress, p => p.Segments.Total == MockHlsServer.SegmentCount && p.Segments.Completed == MockHlsServer.SegmentCount);
        Assert.Equal(MockHlsServer.SegmentCount, SegmentRequests(server));
    }

    [Fact]
    public async Task Pause_then_resume_requests_only_remaining_segments()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("pause");
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Paused);
        var paused = manager.Get(id)!;
        Assert.NotNull(paused.FinalPath);
        Assert.True(File.Exists(paused.FinalPath + ".hls.json"));
        Assert.False(File.Exists(paused.FinalPath));
        Assert.Equal(2, SegmentRequests(server));

        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(MockHlsServer.SegmentCount, SegmentRequests(server));
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(manager.Get(id)!.FinalPath!));
        Assert.False(File.Exists(paused.FinalPath + ".hls.json"));
        Assert.False(Directory.Exists(paused.FinalPath + ".hlsparts"));
    }

    [Fact]
    public async Task Close_and_reopen_resumes_from_segment_state()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("reopen");
        var first = NewManager();
        var id = first.Add(Req(server.Playlist("plain"), folder)).Id;
        PauseAfterSegments(first, id, 3);
        first.Start();
        await WaitStateAsync(first, id, DownloadState.Paused);
        await first.DisposeAsync();
        Assert.Equal(3, SegmentRequests(server));

        var second = NewManager();
        var restored = Assert.Single(second.Items);
        Assert.Equal(MediaKind.Hls, restored.Media);
        Assert.Equal(DownloadState.Paused, restored.State);
        Assert.NotNull(restored.FinalPath);
        second.Start();
        Assert.True(second.Resume(id));
        await WaitStateAsync(second, id, DownloadState.Completed);
        Assert.Equal(MockHlsServer.SegmentCount, SegmentRequests(server));
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(second.Get(id)!.FinalPath!));
    }

    [Fact]
    public async Task Remove_with_files_deletes_parts_state_and_output()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("remove");
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;
        Assert.True(Directory.Exists(path + ".hlsparts"));
        File.WriteAllText(Path.Combine(path + ".hlsparts", "assembly.tmp"), "yarım birleştirme");

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.Empty(result.FailedPaths);
        Assert.Empty(result.SkippedPaths);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));

        var done = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        await WaitStateAsync(manager, done, DownloadState.Completed);
        Assert.True(File.Exists(manager.Get(done)!.FinalPath));
        var completed = await manager.RemoveWithResultAsync(done, deleteFiles: true);
        Assert.Empty(completed.FailedPaths);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Remove_leaves_foreign_state_alone()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("foreign");
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        PauseAfterSegments(manager, id, 1);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;
        var state = path + ".hls.json";
        await SetStateOwnerAsync(state, "ffffffffffffffffffffffffffffffff");

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.NotEmpty(result.SkippedPaths);
        Assert.True(File.Exists(state));
    }

    private static async Task SetStateOwnerAsync(string statePath, string owner)
    {
        var node = JsonNode.Parse(await File.ReadAllTextAsync(statePath))!;
        node["OwnerId"] = owner;
        await File.WriteAllTextAsync(statePath, node.ToJsonString());
    }

    [Fact]
    public async Task State_file_hides_signed_urls_and_names_the_owner()
    {
        await using var server = await MockHlsServer.StartAsync();
        var manager = NewManager();
        var url = new UriBuilder(server.Playlist("plain")) { Query = "token=signed-secret" }.Uri;
        var id = manager.Add(Req(url, Folder("hide"))).Id;
        PauseAfterSegments(manager, id, 1);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);

        var text = await File.ReadAllTextAsync(manager.Get(id)!.FinalPath + ".hls.json");
        Assert.DoesNotContain("signed-secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("plain.m3u8", text, StringComparison.Ordinal);
        Assert.DoesNotContain(server.BaseUri.Authority, text, StringComparison.Ordinal);
        Assert.Contains(id.ToString("N"), text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Remove_keeps_foreign_files_inside_the_parts_directory()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("backup");
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;
        var foreign = Path.Combine(path + ".hlsparts", "backup.seg");
        await File.WriteAllTextAsync(foreign, "başkasının");

        var result = await manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.True(result.Removed);
        Assert.True(File.Exists(foreign));
        Assert.Equal(["backup.seg"], Directory.EnumerateFiles(path + ".hlsparts").Select(p => Path.GetFileName(p)!).ToArray());
        Assert.Equal(path + ".hlsparts", Assert.Single(result.SkippedPaths));
        Assert.Empty(result.FailedPaths);
        Assert.False(File.Exists(path + ".hls.json"));
    }

    [Fact]
    public async Task Cancelled_items_state_is_not_adopted_by_a_new_item_with_the_same_url()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("owner");
        var manager = NewManager();
        var a = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        PauseAfterSegments(manager, a, 1);
        manager.Start();
        await WaitStateAsync(manager, a, DownloadState.Paused);
        Assert.True(await manager.CancelAsync(a));
        var aPath = manager.Get(a)!.FinalPath!;

        var b = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        await WaitStateAsync(manager, b, DownloadState.Completed);
        var bPath = manager.Get(b)!.FinalPath!;
        Assert.NotEqual(aPath, bPath);
        Assert.Equal(Path.Combine(folder, "plain (1).ts"), bPath);

        // A'nın silinmesi B'nin çıktısına dokunmaz.
        var result = await manager.RemoveWithResultAsync(a, deleteFiles: true);
        Assert.Empty(result.FailedPaths);
        Assert.True(File.Exists(bPath));
        Assert.False(File.Exists(aPath + ".hls.json"));
    }

    [Fact]
    public async Task Resume_refuses_state_owned_by_another_item()
    {
        await using var server = await MockHlsServer.StartAsync();
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), Folder("foreign-resume"))).Id;
        PauseAfterSegments(manager, id, 1);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var state = manager.Get(id)!.FinalPath + ".hls.json";
        await SetStateOwnerAsync(state, "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee");
        var before = await File.ReadAllTextAsync(state);

        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.DownloadInProgress, manager.Get(id)!.ErrorCode);
        Assert.Equal(before, await File.ReadAllTextAsync(state));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interrupted_publish_is_recognized_on_resume(bool partOnly)
    {
        await using var server = await MockHlsServer.StartAsync();
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), Folder("assembling" + partOnly))).Id;
        PauseAfterSegments(manager, id, 2);
        manager.Start();
        await WaitStateAsync(manager, id, DownloadState.Paused);
        var path = manager.Get(id)!.FinalPath!;
        var expected = MockHlsServer.Expected();

        // Kesinti benzetimi: birleştirme yayımlandı (ya da .part kaldı) ama kuyruk Completed yazamadı.
        await File.WriteAllBytesAsync(partOnly ? path + ".part" : path, expected);
        var node = JsonNode.Parse(await File.ReadAllTextAsync(path + ".hls.json"))!;
        node["Assembling"] = true;
        node["ExpectedLength"] = expected.Length;
        await File.WriteAllTextAsync(path + ".hls.json", node.ToJsonString());

        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(2, SegmentRequests(server));
        Assert.Equal(expected, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + ".part"));
        Assert.False(File.Exists(path + ".hls.json"));
        Assert.False(Directory.Exists(path + ".hlsparts"));
        Assert.Equal(expected.Length, manager.Get(id)!.TotalBytes);
    }

    [Fact]
    public async Task Removing_item_cannot_be_resumed_or_retried_while_stopping()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("remove-race");
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), folder)).Id;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        manager.ItemProgress += args =>
        {
            if (args.Id == id)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(20));
            }
        };
        manager.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(20)));

        var removal = manager.RemoveWithResultAsync(id, deleteFiles: true);
        Assert.False(manager.Resume(id));
        Assert.False(manager.Retry(id));
        Assert.Equal(ChangeUrlStatus.InvalidState, (await manager.ChangeUrlAsync(id, server.Playlist("plain2"))).Status);
        release.Set();
        var result = await removal;

        Assert.True(result.Removed);
        Assert.Empty(manager.Items);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Running_hls_keeps_its_connection_share_and_host_budget_is_not_exceeded()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("budget");
        var manager = NewManager(budget: 2);
        var first = manager.Add(Req(server.Playlist("plain"), folder, connections: 2)).Id;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        manager.ItemProgress += args =>
        {
            if (args.Id == first)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(20));
            }
        };
        manager.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(20)));
        var second = manager.Add(Req(new UriBuilder(server.Playlist("plain")) { Query = "b=2" }.Uri, folder, connections: 2)).Id;

        await Task.Delay(300);
        Assert.Equal(2, manager.Get(first)!.GrantedConnections);
        Assert.Equal(DownloadState.Queued, manager.Get(second)!.State); // HLS payı geri alınıp başkasına verilmedi
        manager.SetConnections(first, 1);
        Assert.Equal(2, manager.Get(first)!.GrantedConnections);
        Assert.True(manager.SetMaxSpeed(first, 1_000_000));
        Assert.Equal(DownloadState.Queued, manager.Get(second)!.State);

        release.Set();
        await WaitStateAsync(manager, first, DownloadState.Completed);
        await WaitStateAsync(manager, second, DownloadState.Completed);
    }

    [Theory]
    [InlineData("http401", 401, SuggestedAction.ReenterCredentials)]
    [InlineData("http403", 403, SuggestedAction.CheckUrl)]
    [InlineData("http404", 404, SuggestedAction.CheckUrl)]
    [InlineData("http429", 429, SuggestedAction.RetryWithFewerConnections)]
    [InlineData("status401", 401, SuggestedAction.ReenterCredentials)]
    [InlineData("status404", 404, SuggestedAction.CheckUrl)]
    public async Task Http_errors_fail_with_status_and_catalog_action(string profile, int status, SuggestedAction action)
    {
        await using var server = await MockHlsServer.StartAsync();
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist(profile), Folder("http-" + profile))).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Failed);
        var item = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.HttpStatus, item.ErrorCode);
        Assert.Equal(status, item.HttpStatus);
        Assert.Equal(action, ErrorCatalog.Get(item.ErrorCode!.Value, item.HttpStatus).Action);
    }

    [Theory]
    [InlineData("live", BoltFetchErrorCode.MediaLiveStreamNotSupported)]
    [InlineData("drm", BoltFetchErrorCode.MediaEncrypted)]
    [InlineData("audio", BoltFetchErrorCode.MediaMuxerRequired)]
    [InlineData("map-change", BoltFetchErrorCode.MediaMalformed)]
    public async Task Unsupported_streams_fail_with_catalog_codes(string profile, BoltFetchErrorCode expected)
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("fail-" + profile);
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist(profile), folder)).Id;
        manager.Start();

        await WaitStateAsync(manager, id, DownloadState.Failed);
        var item = manager.Get(id)!;
        Assert.Equal(expected, item.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(item.ErrorMessage));
        Assert.Null(item.FinalPath);
        Assert.False(string.IsNullOrEmpty(ErrorCatalog.Get(expected).Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder));
    }

    [Fact]
    public async Task Media_kind_persists_and_old_queue_files_load_as_file()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("persist");
        var first = NewManager();
        var id = first.Add(Req(server.Playlist("master"), folder, start: false, maxHeight: 720)).Id;
        await first.DisposeAsync();

        var json = JsonNode.Parse(await File.ReadAllTextAsync(QueuePath))!;
        var node = json["Items"]![0]!;
        Assert.Equal("Hls", node["Media"]!.GetValue<string>());
        Assert.Equal(720, node["MaxHeight"]!.GetValue<int>());
        var reopened = NewManager();
        Assert.Equal(MediaKind.Hls, reopened.Get(id)!.Media);
        Assert.Equal(720, reopened.Get(id)!.MaxHeight);
        await reopened.DisposeAsync();

        node.AsObject().Remove("Media");
        node.AsObject().Remove("MaxHeight");
        await File.WriteAllTextAsync(QueuePath, json.ToJsonString());
        var legacy = NewManager();
        Assert.Equal(MediaKind.File, legacy.Get(id)!.Media);
        Assert.Null(legacy.Get(id)!.MaxHeight);
    }

    [Fact]
    public async Task Change_url_is_not_supported_for_hls_items()
    {
        await using var server = await MockHlsServer.StartAsync();
        var manager = NewManager();
        var id = manager.Add(Req(server.Playlist("plain"), Folder("change"), start: false)).Id;
        Assert.Equal(DownloadState.Paused, manager.Get(id)!.State);

        var result = await manager.ChangeUrlAsync(id, server.Playlist("plain2"));
        Assert.Equal(ChangeUrlStatus.InvalidState, result.Status);
        Assert.Equal(server.Playlist("plain"), manager.Get(id)!.Url);
    }

    [Fact]
    public async Task Same_name_streams_get_numbered_names()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("same-name");
        var manager = NewManager();
        var first = manager.Add(Req(new UriBuilder(server.Playlist("plain")) { Query = "a=1" }.Uri, folder)).Id;
        var second = manager.Add(Req(new UriBuilder(server.Playlist("plain")) { Query = "a=2" }.Uri, folder)).Id;
        manager.Start();

        await WaitStateAsync(manager, first, DownloadState.Completed);
        await WaitStateAsync(manager, second, DownloadState.Completed);
        var names = new[] { manager.Get(first)!.FinalPath!, manager.Get(second)!.FinalPath! }.Select(path => Path.GetFileName(path)!).Order().ToArray();
        Assert.Equal(["plain (1).ts", "plain.ts"], names);
        foreach (var item in manager.Items)
        {
            Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(item.FinalPath!));
        }
    }

    [Fact]
    public async Task Max_height_selects_variant_and_categories_apply_by_extension()
    {
        await using var server = await MockHlsServer.StartAsync();
        var folder = Folder("variant");
        var manager = NewManager();
        var best = manager.Add(Req(new UriBuilder(server.Playlist("master")) { Query = "q=best" }.Uri, folder, category: true)).Id;
        var limited = manager.Add(Req(server.Playlist("master"), folder, maxHeight: 720, category: true)).Id;
        manager.Start();

        await WaitStateAsync(manager, best, DownloadState.Completed);
        await WaitStateAsync(manager, limited, DownloadState.Completed);
        Assert.Equal(MockHlsServer.Expected(revision: 1), await File.ReadAllBytesAsync(manager.Get(best)!.FinalPath!));
        Assert.Equal(MockHlsServer.Expected(), await File.ReadAllBytesAsync(manager.Get(limited)!.FinalPath!));
        Assert.All(manager.Items, item => Assert.Equal(Path.Combine(folder, "Video"), Path.GetDirectoryName(item.FinalPath)));
    }

    [Fact]
    public async Task Add_rejects_invalid_media_options()
    {
        var manager = NewManager();
        var folder = Folder("invalid");
        Assert.Throws<ArgumentException>(() => manager.Add(Req(new Uri("https://example.test/a.m3u8"), folder, maxHeight: 0)));
        Assert.Throws<ArgumentException>(() => manager.Add(new AddDownloadRequest
        {
            Uri = new Uri("https://example.test/a.m3u8"),
            TargetFolder = folder,
            Media = (MediaKind)99,
        }));
        await manager.DisposeAsync();
    }

    [Fact]
    public void Media_detector_recognizes_hls_by_path_and_content_type()
    {
        Assert.True(MediaDetector.IsHlsUrl(new Uri("https://example.test/a/B.M3U8?token=1")));
        Assert.False(MediaDetector.IsHlsUrl(new Uri("https://example.test/a.mp4?x=.m3u8")));
        Assert.False(MediaDetector.IsHlsUrl(null));
        Assert.True(MediaDetector.IsHlsContentType("application/vnd.apple.mpegurl; charset=utf-8"));
        Assert.True(MediaDetector.IsHlsContentType("Audio/X-MPEGURL"));
        Assert.False(MediaDetector.IsHlsContentType("video/mp4"));
        Assert.False(MediaDetector.IsHlsContentType(null));
        Assert.Equal("master.ts", MediaDetector.SuggestHlsFileName(new Uri("https://example.test/x/master.m3u8?a=1")));
    }

    [Fact]
    public async Task Add_view_model_lists_variants_and_passes_max_height()
    {
        await using var server = await MockHlsServer.StartAsync();
        using var vm = new AddUrlViewModel(new DownloadEngine(), new Dialogs(),
            new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false }, server.Playlist("master").AbsoluteUri);
        Assert.True(vm.IsHls);
        await WaitUntilAsync(() => !vm.IsProbing && vm.Variants.Count > 1, "varyantlar");

        Assert.Equal(["En yüksek kalite", "1080p", "720p"], vm.Variants.Select(v => v.Label));
        Assert.Contains("HLS", vm.PreviewText, StringComparison.Ordinal);
        Assert.Contains("bilinmiyor", vm.PreviewText, StringComparison.Ordinal);
        vm.AddCommand.Execute(null);
        var highest = Assert.Single(vm.Result);
        Assert.Equal(MediaKind.Hls, highest.Media);
        Assert.Null(highest.MaxHeight);
        Assert.Null(highest.FileName);

        vm.SelectedVariant = vm.Variants.Single(v => v.MaxHeight == 720);
        vm.AddCommand.Execute(null);
        Assert.Equal(720, Assert.Single(vm.Result).MaxHeight);

        vm.UrlText = "https://example.test/video.mp4";
        Assert.False(vm.IsHls);
        Assert.Single(vm.Variants);
        vm.AddCommand.Execute(null);
        var file = Assert.Single(vm.Result);
        Assert.Equal(MediaKind.File, file.Media);
        Assert.Null(file.MaxHeight);
    }

    [Fact]
    public async Task Add_view_model_detects_hls_by_content_type_without_extension()
    {
        await using var server = await MockHlsServer.StartAsync();
        var url = new Uri(server.BaseUri, "/master-stream");
        using var vm = new AddUrlViewModel(new DownloadEngine(), new Dialogs(),
            new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false }, url.AbsoluteUri);
        Assert.False(vm.IsHls);
        await WaitUntilAsync(() => vm.IsHls && !vm.IsProbing && vm.Variants.Count > 1, "içerik türüyle HLS algılama");

        Assert.Equal(["En yüksek kalite", "1080p", "720p"], vm.Variants.Select(v => v.Label));
        vm.SelectedVariant = vm.Variants.Single(v => v.MaxHeight == 720);
        vm.AddCommand.Execute(null);
        var request = Assert.Single(vm.Result);
        Assert.Equal(MediaKind.Hls, request.Media);
        Assert.Equal(720, request.MaxHeight);
    }

    [Fact]
    public async Task Capture_media_hint_round_trips_through_ipc_and_rejects_other_values()
    {
        var url = new Uri("https://example.test/stream");
        using var stream = new MemoryStream();
        var capture = new CaptureOptions { Media = MediaKind.Hls };
        await IpcProtocol.WriteMessageAsync(stream, new CommandLineRequest(CommandKind.Add, url, true, Capture: capture));
        stream.Position = 0;
        var read = await IpcProtocol.ReadMessageAsync(stream);
        Assert.Equal(MediaKind.Hls, read.Capture?.Media);

        static byte[] Frame(string json)
        {
            var body = System.Text.Encoding.UTF8.GetBytes(json);
            var frame = new byte[4 + body.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
            body.CopyTo(frame, 4);
            return frame;
        }

        await Assert.ThrowsAsync<IpcProtocolException>(() =>
            IpcProtocol.ReadMessageAsync(new MemoryStream(Frame("{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.test/a\",\"start\":true,\"media\":\"video\"}"))));
        var plain = await IpcProtocol.ReadMessageAsync(new MemoryStream(Frame("{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.test/a\",\"start\":true}")));
        Assert.Null(plain.Capture?.Media);

        Assert.True(NativeCaptureMetadata.TryParse("{\"media\":\"hls\"}"u8.ToArray(), out var hls, out _));
        Assert.Equal(MediaKind.Hls, hls.Media);
        Assert.False(NativeCaptureMetadata.TryParse("{\"media\":\"video\"}"u8.ToArray(), out _, out _));
        Assert.False(NativeCaptureMetadata.TryParse("{\"media\":1}"u8.ToArray(), out _, out _));
        Assert.True(NativeCaptureMetadata.TryParse("{\"url\":\"x\"}"u8.ToArray(), out var none, out _));
        Assert.Null(none.Media);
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
