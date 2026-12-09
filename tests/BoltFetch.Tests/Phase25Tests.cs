using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 25: aynı indirme listedeyse / dosya zaten varsa onay penceresi seçenekleri ve güvenli "üzerine yaz".</summary>
[Collection("Queue")]
public sealed class Phase25Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase25-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public Phase25Tests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        foreach (var m in _managers)
        {
            try
            {
                m.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30));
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

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, "dl", name);
        Directory.CreateDirectory(path);
        return path;
    }

    private DownloadManager NewManager(string? queueName = null)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = Path.Combine(_dir, "state", (queueName ?? "queue") + ".json"),
            EngineOptionsFactory = bucket => new DownloadEngineOptions
            {
                MinSplitBytes = 64 * 1024,
                ConnectionCostFactor = 0,
                RetryBaseDelay = TimeSpan.FromMilliseconds(10),
                ProgressInterval = TimeSpan.FromMilliseconds(40),
                SnapshotInterval = TimeSpan.FromMilliseconds(100),
                SharedBucket = bucket,
            },
        });
        _managers.Add(manager);
        manager.Start();
        return manager;
    }

    private static AddDownloadRequest Req(MockDownloadServer server, string folder, string? name = null, string? query = null, long? maxSpeed = null,
        bool start = true, string? replace = null, bool duplicate = false, string? hash = null) => new()
    {
        Uri = query is null ? server.FileUri : new UriBuilder(server.FileUri) { Query = query }.Uri,
        TargetFolder = folder,
        FileName = name,
        Connections = 2,
        HttpVersion = HttpVersionPreference.Http11,
        StartImmediately = start,
        MaxBytesPerSecond = maxSpeed,
        ReplaceTarget = replace,
        AllowDuplicate = duplicate,
        ExpectedHash = hash,
    };

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw new TimeoutException($"Zaman aşımı: {what}");
            }

            await Task.Delay(15);
        }
    }

    private static Task WaitStateAsync(DownloadManager m, Guid id, DownloadState state) =>
        WaitUntilAsync(() => m.Get(id)?.State == state, $"{state} durumu");

    private static async Task<string> HashAsync(string path)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    // ---- Core: üzerine yaz ----

    [Fact]
    public async Task Overwrite_replaces_existing_only_after_download_completes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var folder = Folder("replace");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        var id = manager.Add(Req(server, folder, "data.bin", replace: target)).Id;
        await WaitStateAsync(manager, id, DownloadState.Completed);

        var item = manager.Get(id)!;
        Assert.Equal(target, item.FinalPath);
        Assert.Null(item.ReplaceTarget);
        Assert.Null(item.PendingFinalPath);
        Assert.Null(item.ReplaceNote);
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(target));
        Assert.Equal([target], Directory.GetFiles(folder)); // numaralı dosya, .part, .idm.meta kalmadı
    }

    [Fact]
    public async Task Overwrite_keeps_old_file_while_download_in_progress()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024, BytesPerSecond = 64 * 1024 });
        var folder = Folder("replace-progress");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        var id = manager.Add(Req(server, folder, "data.bin", replace: target)).Id;
        await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading, FinalPath: not null }, "indirme başlangıcı");
        Assert.Equal("old content", await File.ReadAllTextAsync(target));
        Assert.EndsWith("data (1).bin", manager.Get(id)!.FinalPath);

        await WaitStateAsync(manager, id, DownloadState.Completed);
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(target));
    }

    [Fact]
    public async Task Failed_download_leaves_existing_file_untouched()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var folder = Folder("replace-failed");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        var id = manager.Add(Req(server, folder, "data.bin", replace: target, hash: "sha256:" + new string('0', 64))).Id;
        await WaitStateAsync(manager, id, DownloadState.Failed);

        Assert.Equal("old content", await File.ReadAllTextAsync(target));
        Assert.NotEqual(target, manager.Get(id)!.FinalPath);
    }

    [Fact]
    public async Task Locked_target_keeps_numbered_file_and_reports_note()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024, BytesPerSecond = 128 * 1024 });
        var folder = Folder("replace-locked");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        string? finalPath;
        using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None)) // açık/kilitli hedef
        {
            var id = manager.Add(Req(server, folder, "data.bin", replace: target)).Id;
            await WaitStateAsync(manager, id, DownloadState.Completed);
            var item = manager.Get(id)!;
            finalPath = item.FinalPath;
            Assert.EndsWith("data (1).bin", finalPath);
            Assert.NotNull(item.ReplaceNote);
            Assert.Contains("data (1).bin", item.ReplaceNote);
            Assert.Null(item.PendingFinalPath);
        }

        Assert.Equal("old content", await File.ReadAllTextAsync(target));
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(finalPath!));
    }

    [Fact]
    public async Task Target_of_another_active_item_is_not_replaced()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 * 1024 });
        var folder = Folder("replace-shared");
        var manager = NewManager();

        var slow = manager.Add(Req(server, folder, "data.bin", query: "slow=1", maxSpeed: 32 * 1024)).Id;
        await WaitUntilAsync(() => manager.Get(slow) is { State: DownloadState.Downloading, FinalPath: not null }, "yavaş indirme");
        var slowTarget = manager.Get(slow)!.FinalPath!;

        // İkinci indirme aynı hedefi "üzerine yaz" olarak ister; hedef başka bir aktif öğenin dosyası olduğu için değiştirilmez.
        var fast = manager.Add(Req(server, folder, "data.bin", query: "fast=1", maxSpeed: 4 * 1024 * 1024, replace: slowTarget)).Id;
        await WaitStateAsync(manager, fast, DownloadState.Completed);
        var item = manager.Get(fast)!;
        Assert.True(slowTarget != item.FinalPath, $"slow={slowTarget} fast={item.FinalPath} note={item.ReplaceNote} slowState={manager.Get(slow)!.State}");
        Assert.NotNull(item.ReplaceNote);
        Assert.Equal(DownloadState.Downloading, manager.Get(slow)!.State);

        await manager.CancelAsync(slow);
    }

    [Fact]
    public async Task Replace_target_is_validated_and_persisted()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("replace-validate");
        var other = Folder("replace-validate-other");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old");
        var manager = NewManager();

        Assert.Throws<ArgumentException>(() => manager.Add(Req(server, folder, "data.bin", replace: Path.Combine(other, "data.bin"))));
        Assert.Throws<ArgumentException>(() => manager.Add(Req(server, folder, "data.bin", replace: "data.bin")));
        Directory.CreateDirectory(Path.Combine(folder, "adir"));
        Assert.Throws<ArgumentException>(() => manager.Add(Req(server, folder, "data.bin", replace: Path.Combine(folder, "adir"))));
        Assert.Throws<ArgumentException>(() => manager.Add(new AddDownloadRequest
        {
            Uri = new Uri("https://www.youtube.com/watch?v=abcdefghijk"),
            TargetFolder = folder,
            Media = BoltFetch.Media.MediaKind.YouTube,
            ReplaceTarget = target,
        }));

        var id = manager.Add(Req(server, folder, "data.bin", start: false, replace: target)).Id;
        await manager.DisposeAsync();
        var restored = new DownloadManager(new DownloadManagerOptions { QueueFilePath = Path.Combine(_dir, "state", "queue.json") });
        _managers.Add(restored);
        Assert.Equal(target, restored.Get(id)!.ReplaceTarget);
        Assert.Equal("old", await File.ReadAllTextAsync(target));
    }

    private async Task<(DownloadManager Restored, Guid Id, string Target, string Numbered, byte[] Content, string QueuePath)> PrepareRecoveryAsync(
        MockDownloadServer server, string name, Action<System.Text.Json.Nodes.JsonNode, string, string, byte[]> shape, bool serverStillUp = false)
    {
        var folder = Folder(name);
        var target = Path.Combine(folder, "data.bin");
        var numbered = Path.Combine(folder, "data (1).bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager(name);
        var id = manager.Add(Req(server, folder, "data.bin", start: false, replace: target)).Id;
        await manager.DisposeAsync();

        byte[] content;
        using (var client = new HttpClient())
        {
            content = await client.GetByteArrayAsync(server.FileUri);
        }

        var queuePath = Path.Combine(_dir, "state", name + ".json");
        var root = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(queuePath))!;
        var node = root["Items"]![0]!;
        node["FinalPath"] = numbered;
        shape(node, target, numbered, content);
        await File.WriteAllTextAsync(queuePath, root.ToJsonString());
        if (!serverStillUp)
        {
            await server.DisposeAsync(); // sunucu kapalı: yeniden indirme olsaydı başarısız olurdu
        }

        return (NewManager(name), id, target, numbered, content, queuePath);
    }

    private static void MarkReady(System.Text.Json.Nodes.JsonNode node, string source)
    {
        var (size, ticks) = BoltFetch.Queue.DownloadManager.StampOf(source);
        node["ReplaceSourcePath"] = source;
        node["ReplaceSourceSize"] = size;
        node["ReplaceSourceTicks"] = ticks;
    }

    [Fact]
    public async Task Recovery_with_matching_ready_record_finishes_replacement_without_downloading()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var (restored, id, target, numbered, content, _) = await PrepareRecoveryAsync(server, "recover-ready", (node, t, n, c) =>
        {
            File.WriteAllBytes(n, c);
            MarkReady(node, n);
        });
        Assert.True(restored.Resume(id));
        await WaitStateAsync(restored, id, DownloadState.Completed);
        Assert.Equal(target, restored.Get(id)!.FinalPath);
        Assert.Equal(content, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(numbered));
    }

    [Fact]
    public async Task Recovery_recognizes_already_moved_file_by_its_recorded_identity()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var (restored, id, target, numbered, content, _) = await PrepareRecoveryAsync(server, "recover-moved", (node, t, n, c) =>
        {
            File.WriteAllBytes(n, c);
            MarkReady(node, n);
            File.Move(n, t, overwrite: true); // taşıma yapıldı, Completed yazılamadı
        });
        Assert.True(restored.Resume(id));
        await WaitStateAsync(restored, id, DownloadState.Completed);
        Assert.Equal(target, restored.Get(id)!.FinalPath);
        Assert.Equal(content, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(numbered));
    }

    [Fact]
    public async Task Recovery_does_not_move_a_same_size_source_that_differs_from_the_record()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var (restored, id, target, numbered, content, _) = await PrepareRecoveryAsync(server, "recover-wrong", (node, t, n, c) =>
        {
            File.WriteAllBytes(n, c);
            MarkReady(node, n);
            File.WriteAllBytes(n, new byte[c.Length]); // aynı boyut, farklı içerik
            File.SetLastWriteTimeUtc(n, DateTime.UtcNow.AddMinutes(5));
            node["TotalBytes"] = c.Length;
        });
        Assert.True(restored.Resume(id));
        await WaitStateAsync(restored, id, DownloadState.Failed);
        Assert.Equal("old content", await File.ReadAllTextAsync(target));
        Assert.True(File.Exists(numbered));
        Assert.Null(restored.Get(id)!.ReplaceSourcePath);
    }

    [Fact]
    public async Task Recovery_without_ready_record_never_moves_an_unverified_file_even_with_unknown_size()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var (restored, id, target, numbered, _, _) = await PrepareRecoveryAsync(server, "recover-norecord", (node, t, n, c) =>
        {
            File.WriteAllBytes(n, c); // kayıt yok, TotalBytes bilinmiyor
        }, serverStillUp: true);
        Assert.True(restored.Resume(id));
        await WaitStateAsync(restored, id, DownloadState.Completed);
        Assert.Equal("old content", await File.ReadAllTextAsync(target)); // eski dosya aynen
        Assert.True(File.Exists(numbered));
        Assert.NotEqual(target, restored.Get(id)!.FinalPath);
        Assert.NotNull(restored.Get(id)!.ReplaceNote);
    }

    [Fact]
    public async Task Retry_after_hash_failure_keeps_old_file_intact()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("hash-retry");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();
        var id = manager.Add(Req(server, folder, "data.bin", replace: target, hash: "sha256:" + new string('0', 64))).Id;
        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.True(manager.Retry(id));
        await WaitUntilAsync(() => manager.Get(id)!.State != DownloadState.Failed, "yeniden deneme başladı");
        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.HashMismatch, manager.Get(id)!.ErrorCode);
        Assert.Equal("old content", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task Unwritable_queue_file_prevents_the_move()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var folder = Folder("persist-fail");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager("persist-fail");
        var id = manager.Add(Req(server, folder, "data.bin", maxSpeed: 128 * 1024, replace: target)).Id;
        await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading, FinalPath: not null }, "indirme");
        var tmp = Path.Combine(_dir, "state", "persist-fail.json.tmp");
        Directory.CreateDirectory(tmp); // kuyruk dosyası yazımı artık başarısız olur
        try
        {
            await WaitStateAsync(manager, id, DownloadState.Completed);
            var item = manager.Get(id)!;
            Assert.EndsWith("data (1).bin", item.FinalPath);
            Assert.NotNull(item.ReplaceNote);
            Assert.Equal("old content", await File.ReadAllTextAsync(target));
        }
        finally
        {
            Directory.Delete(tmp);
        }
    }

    [Fact]
    public async Task Two_overwrites_of_the_same_file_only_one_replaces_it()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var folder = Folder("two-overwrites");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        var first = manager.Add(Req(server, folder, "data.bin", query: "a=1", start: false, replace: target)).Id;
        var secondItem = manager.Add(Req(server, folder, "data.bin", query: "b=1", start: false, replace: target));
        Assert.Null(secondItem.ReplaceTarget);
        Assert.NotNull(secondItem.ReplaceNote);
        Assert.True(manager.IsReplaceTargetClaimed(target));
        manager.Resume(first);
        // Aynı klasörde iki öğenin aynı anda hedef seçmesi motorun mevcut (bu fazdan bağımsız) kilit yarışına girer; sıralı başlatılır.
        await WaitUntilAsync(() => manager.Get(first)?.FinalPath is not null, "ilk hedef seçimi");
        manager.Resume(secondItem.Id);
        try
        {
            await WaitStateAsync(manager, first, DownloadState.Completed);
            await WaitStateAsync(manager, secondItem.Id, DownloadState.Completed);
        }
        catch (TimeoutException)
        {
            throw new Exception($"first={manager.Get(first)!.State}/{manager.Get(first)!.ErrorMessage}/{manager.Get(first)!.FinalPath} second={manager.Get(secondItem.Id)!.State}/{manager.Get(secondItem.Id)!.ErrorMessage}/{manager.Get(secondItem.Id)!.FinalPath}");
        }

        Assert.Equal(target, manager.Get(first)!.FinalPath);
        Assert.NotEqual(target, manager.Get(secondItem.Id)!.FinalPath);
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(target));
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(manager.Get(secondItem.Id)!.FinalPath!));
    }

    [Fact]
    public async Task Target_changed_after_confirmation_is_not_replaced()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var folder = Folder("target-changed");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        var id = manager.Add(Req(server, folder, "data.bin", maxSpeed: 128 * 1024, replace: target)).Id;
        await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading, FinalPath: not null }, "indirme");
        await File.WriteAllTextAsync(target, "user edited meanwhile"); // onaydan sonra hedef değişti
        await WaitStateAsync(manager, id, DownloadState.Completed);

        Assert.Equal("user edited meanwhile", await File.ReadAllTextAsync(target));
        Assert.EndsWith("data (1).bin", manager.Get(id)!.FinalPath);
        Assert.Contains("onayladıktan sonra", manager.Get(id)!.ReplaceNote);

        // Onay penceresindeki damga Add'e gelmişse ve hedef bu arada değiştiyse baştan numaralı.
        var stale = new AddDownloadRequest
        {
            Uri = new UriBuilder(server.FileUri) { Query = "stale=1" }.Uri,
            TargetFolder = folder,
            FileName = "data.bin",
            ReplaceTarget = target,
            ReplaceTargetSize = 3,
            ReplaceTargetWriteTicks = 1,
            StartImmediately = false,
        };
        var staleItem = manager.Add(stale);
        Assert.Null(staleItem.ReplaceTarget);
        Assert.NotNull(staleItem.ReplaceNote);
    }

    [Fact]
    public void Physical_directory_check_rejects_junction_inside_the_root()
    {
        Assert.True(OperatingSystem.IsWindows(), "junction testi yalnız Windows'ta çalışır");
        var root = Folder("junction-root");
        var outside = Folder("junction-outside");
        var junction = Path.Combine(root, "Video");
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        using (var process = System.Diagnostics.Process.Start(psi)!)
        {
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
        }

        // xunit 2.9.3 dinamik atlamayı desteklemez: oluşturulamazsa sessizce geçmek yerine açıkça başarısız olur.
        Assert.True(Directory.Exists(junction), "junction oluşturulamadı; test bu ortamda doğrulayamıyor");

        try
        {
            Assert.False(DownloadManager.IsPhysicallyInside(junction, root));
            Assert.True(DownloadManager.IsPhysicallyInside(root, root));
            Directory.CreateDirectory(Path.Combine(root, "plain"));
            Assert.True(DownloadManager.IsPhysicallyInside(Path.Combine(root, "plain"), root));
        }
        finally
        {
            Directory.Delete(junction); // yalnız bağlantıyı siler
        }
    }

    [Fact]
    public async Task Reverse_start_order_keeps_each_item_on_its_own_partial_file()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 4 * 1024 * 1024 });
        var folder = Folder("reverse-order");
        var manager = NewManager();

        var old = manager.Add(Req(server, folder, "data.bin", start: false, maxSpeed: 128 * 1024)).Id; // henüz hedef seçmedi
        var fresh = manager.Add(Req(server, folder, "data.bin", maxSpeed: 128 * 1024, duplicate: true), out _).Id;
        await WaitUntilAsync(() => manager.Get(fresh) is { State: DownloadState.Downloading, FinalPath: not null, PersistedBytes: > 0 }, "yeni öğe");
        var freshPath = manager.Get(fresh)!.FinalPath!;
        Assert.True(manager.Resume(old));
        await WaitUntilAsync(() => manager.Get(old) is { FinalPath: not null }, "eski öğe hedefi");
        var oldPath = manager.Get(old)!.FinalPath!;
        Assert.NotEqual(freshPath, oldPath);

        await WaitUntilAsync(() => manager.Get(old)!.PersistedBytes > 0, "eski öğe ilerlemesi");
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(fresh));
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(old));
        // İkisinin de kendi .part dosyası var; devam kendi dosyalarında sürer (sonda iki hash de doğru, yollar değişmedi).
        Assert.True(File.Exists(freshPath + ".part") && File.Exists(oldPath + ".part"));
        Assert.True(manager.Resume(fresh));
        Assert.True(manager.Resume(old));
        manager.SetMaxSpeed(fresh, null);
        manager.SetMaxSpeed(old, null);
        await WaitStateAsync(manager, fresh, DownloadState.Completed);
        await WaitStateAsync(manager, old, DownloadState.Completed);
        Assert.Equal(freshPath, manager.Get(fresh)!.FinalPath);
        Assert.Equal(oldPath, manager.Get(old)!.FinalPath);
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(freshPath));
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(oldPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Removing_the_older_row_with_files_never_deletes_the_file_an_overwrite_produced(bool removeOverwriterFirst)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("replaced-delete-" + removeOverwriterFirst);
        var manager = NewManager("replaced-delete-" + removeOverwriterFirst);
        var older = manager.Add(Req(server, folder, "data.bin")).Id;
        await WaitStateAsync(manager, older, DownloadState.Completed);
        var target = manager.Get(older)!.FinalPath!;

        var newer = manager.Add(Req(server, folder, "data.bin", query: "again=1", replace: target)).Id;
        await WaitStateAsync(manager, newer, DownloadState.Completed);
        Assert.Equal(target, manager.Get(newer)!.FinalPath);
        Assert.True(manager.Get(older)!.FileReplaced);

        if (removeOverwriterFirst)
        {
            Assert.True((await manager.RemoveWithResultAsync(newer, deleteFiles: false)).Removed);
            var result = await manager.RemoveWithResultAsync(older, deleteFiles: true);
            Assert.True(result.Removed);
            Assert.Empty(result.FailedPaths);
        }
        else
        {
            var result = await manager.RemoveWithResultAsync(older, deleteFiles: true); // eski satır önce
            Assert.True(result.Removed);
            Assert.True((await manager.RemoveWithResultAsync(newer, deleteFiles: false)).Removed);
        }

        Assert.True(File.Exists(target));
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(target));
    }

    [Fact]
    public async Task Replaced_marker_survives_restart_and_protects_the_file()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("replaced-restart");
        var manager = NewManager("replaced-restart");
        var older = manager.Add(Req(server, folder, "data.bin")).Id;
        await WaitStateAsync(manager, older, DownloadState.Completed);
        var target = manager.Get(older)!.FinalPath!;
        var newer = manager.Add(Req(server, folder, "data.bin", query: "again=1", replace: target)).Id;
        await WaitStateAsync(manager, newer, DownloadState.Completed);
        await manager.RemoveAsync(newer, deleteFiles: false);
        await manager.DisposeAsync();

        var restored = NewManager("replaced-restart");
        Assert.True(restored.Get(older)!.FileReplaced);
        await restored.RemoveAsync(older, deleteFiles: true);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task Deleted_completed_file_does_not_reserve_its_name_for_a_new_download()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("reserved-regression");
        var manager = NewManager();
        var first = manager.Add(Req(server, folder, "data.bin")).Id;
        await WaitStateAsync(manager, first, DownloadState.Completed);
        var firstPath = manager.Get(first)!.FinalPath!;
        File.Delete(firstPath);

        var second = manager.Add(Req(server, folder, "data.bin")).Id;
        await WaitStateAsync(manager, second, DownloadState.Completed);
        Assert.Equal(firstPath, manager.Get(second)!.FinalPath);
    }

    [Fact]
    public async Task Concurrent_adds_for_the_same_target_give_it_to_only_one_item()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("concurrent-add");
        var target = Path.Combine(folder, "data.bin");
        await File.WriteAllTextAsync(target, "old content");
        var manager = NewManager();

        var gate = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 6).Select(i => Task.Run(() =>
        {
            gate.Wait();
            return manager.Add(Req(server, folder, "data.bin", query: "n=" + i, start: false, replace: target));
        })).ToArray();
        gate.Set();
        var items = await Task.WhenAll(tasks);
        Assert.Single(items, item => item.ReplaceTarget is not null);
        Assert.Equal(5, items.Count(item => item.ReplaceNote is not null));
    }

    [Fact]
    public async Task Allow_duplicate_adds_new_item_that_does_not_attach_to_the_partial_download()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2 * 1024 * 1024 });
        var folder = Folder("duplicate");
        var manager = NewManager();

        var first = manager.Add(Req(server, folder, "data.bin", maxSpeed: 64 * 1024), out var existedFirst);
        Assert.False(existedFirst);
        await WaitUntilAsync(() => manager.Get(first.Id) is { State: DownloadState.Downloading, FinalPath: not null, PersistedBytes: > 0 }, "ilk indirme");
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(first.Id));
        var firstPath = manager.Get(first.Id)!.FinalPath!;

        // Varsayılan: aynı adres + klasör → mevcut öğe döner.
        var same = manager.Add(Req(server, folder, "data.bin"), out var existed);
        Assert.True(existed);
        Assert.Equal(first.Id, same.Id);
        Assert.NotNull(manager.FindUnfinished(server.FileUri, folder));

        // AllowDuplicate: yeni öğe; bitmemiş dosyaya bağlanmaz, numaralı ad alır.
        var second = manager.Add(Req(server, folder, "data.bin", duplicate: true), out existed);
        Assert.False(existed);
        Assert.NotEqual(first.Id, second.Id);
        await WaitStateAsync(manager, second.Id, DownloadState.Completed);
        var secondPath = manager.Get(second.Id)!.FinalPath!;
        Assert.NotEqual(firstPath, secondPath);
        Assert.Equal(server.ExpectedSha256Hex, await HashAsync(secondPath));
        Assert.Equal(DownloadState.Paused, manager.Get(first.Id)!.State);
        Assert.Equal(firstPath, manager.Get(first.Id)!.FinalPath);

        await manager.DisposeAsync();
        var restored = new DownloadManager(new DownloadManagerOptions { QueueFilePath = Path.Combine(_dir, "state", "queue.json") });
        _managers.Add(restored);
        Assert.NotNull(restored.Get(first.Id));
        Assert.True(restored.Get(second.Id)!.AvoidSameUrlPartials);
    }

    [Fact]
    public async Task Lookup_finds_completed_item_with_existing_file_only()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var folder = Folder("lookup");
        var manager = NewManager();
        var id = manager.Add(Req(server, folder, "data.bin")).Id;
        await WaitStateAsync(manager, id, DownloadState.Completed);

        Assert.Null(manager.FindUnfinished(server.FileUri, folder));
        Assert.Equal(id, manager.FindCompletedWithFile(server.FileUri, folder)?.Id);
        File.Delete(manager.Get(id)!.FinalPath!);
        Assert.Null(manager.FindCompletedWithFile(server.FileUri, folder));
    }

    // ---- Ayarlar ----

    [Fact]
    public void Settings_default_to_ask_when_fields_missing_and_round_trip()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"FormatVersion":2,"DefaultConnections":6}""");
        var store = new SettingsStore(path, disableDefaultProtector: true);
        var loaded = store.Load().Settings;
        Assert.Equal(DuplicateInListAction.Ask, loaded.DuplicateInListAction);
        Assert.Equal(ExistingFileAction.Ask, loaded.ExistingFileAction);

        loaded.DuplicateInListAction = DuplicateInListAction.AddNumbered;
        loaded.ExistingFileAction = ExistingFileAction.Overwrite;
        store.Save(loaded);
        var again = new SettingsStore(path, disableDefaultProtector: true).Load().Settings;
        Assert.Equal(DuplicateInListAction.AddNumbered, again.DuplicateInListAction);
        Assert.Equal(ExistingFileAction.Overwrite, again.ExistingFileAction);
    }

    // ---- Onay penceresi VM ----

    private sealed class FakeLookup : IDuplicateLookup
    {
        public DownloadItem? Unfinished { get; set; }

        public DownloadItem? Completed { get; set; }

        public bool Claimed { get; set; }

        public bool IsReplaceTargetClaimed(string path) => Claimed;

        public DownloadItem? FindUnfinished(Uri url, string targetFolder) => Unfinished;

        public DownloadItem? FindCompletedWithFile(Uri url, string targetFolder) => Completed;
    }

    private sealed class Dialogs : IDialogService
    {
        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => throw new NotSupportedException();
        public string? PickFolder(string? initial) => throw new NotSupportedException();
    }

    private CaptureConfirmViewModel NewVm(Uri url, string name, FakeLookup lookup, AppSettings? preferences = null,
        Action<DuplicateInListAction?, ExistingFileAction?>? remember = null)
    {
        var settings = new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false };
        var capture = new CaptureOptions { FileName = name };
        return new CaptureConfirmViewModel(new AddUrlViewModel(new DownloadEngine(), new Dialogs(), settings, url.AbsoluteUri, capture, url),
            capture, lookup, preferences, remember);
    }

    private static DownloadItem Item(Uri url, string folder, DownloadState state, string? finalPath = null) => new()
    {
        Id = Guid.NewGuid(),
        Url = url,
        TargetFolder = folder,
        State = state,
        FinalPath = finalPath,
    };

    private static async Task WaitProbeAsync(CaptureConfirmViewModel vm)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (vm.Inner.IsProbing)
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    [Fact]
    public async Task No_conflict_shows_no_extra_row()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        using var vm = NewVm(server.FileUri, "unique-name.bin", new FakeLookup());
        await WaitProbeAsync(vm);
        Assert.False(vm.HasConflict);
        Assert.Equal(ConflictKind.None, vm.Kind);
        Assert.Null(vm.ConflictMessage);
    }

    [Fact]
    public async Task Unfinished_in_list_defaults_to_show_existing_and_adds_nothing()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var existing = Item(server.FileUri, _dir, DownloadState.Paused);
        using var vm = NewVm(server.FileUri, "a.bin", new FakeLookup { Unfinished = existing });

        Assert.Equal(ConflictKind.InList, vm.Kind);
        Assert.Equal("Bu indirme listede zaten var (durum: Duraklatıldı).", vm.ConflictMessage);
        Assert.Equal(ConflictChoice.ShowExistingDownload, vm.Choice);
        Assert.True(vm.IsShowExistingDownload);

        var closed = new List<bool>();
        vm.CloseRequested += closed.Add;
        vm.DownloadCommand.Execute(null);
        Assert.Equal(CaptureOutcome.ShowExistingDownload, vm.Outcome);
        Assert.Empty(vm.Result);
        Assert.Equal(existing.Id, vm.ExistingItemId);
        Assert.True(vm.ResumeExisting);
        Assert.Equal([true], closed);
    }

    [Fact]
    public async Task Later_with_show_existing_does_not_resume()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        using var vm = NewVm(server.FileUri, "a.bin", new FakeLookup { Unfinished = Item(server.FileUri, _dir, DownloadState.Failed) });
        vm.LaterCommand.Execute(null);
        Assert.Equal(CaptureOutcome.ShowExistingDownload, vm.Outcome);
        Assert.False(vm.ResumeExisting);
    }

    [Fact]
    public async Task Unfinished_in_list_add_numbered_creates_request_that_allows_duplicate()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        using var vm = NewVm(server.FileUri, "a.bin", new FakeLookup { Unfinished = Item(server.FileUri, _dir, DownloadState.Downloading) });
        vm.IsAddNumberedDownload = true;
        await WaitProbeAsync(vm);
        vm.DownloadCommand.Execute(null);
        Assert.Equal(CaptureOutcome.Add, vm.Outcome);
        Assert.True(Assert.Single(vm.Result).AllowDuplicate);
    }

    [Fact]
    public async Task Existing_file_defaults_to_numbered_and_overwrite_sets_replace_target()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var path = Path.Combine(_dir, "exists.bin");
        await File.WriteAllTextAsync(path, "x");
        using var vm = NewVm(server.FileUri, "exists.bin", new FakeLookup());

        Assert.Equal(ConflictKind.FileExists, vm.Kind);
        Assert.Equal("Bu dosya zaten var: exists.bin.", vm.ConflictMessage);
        Assert.Equal(ConflictChoice.AddNumberedFile, vm.Choice);
        Assert.True(vm.CanOverwrite);

        vm.IsOverwrite = true;
        await WaitProbeAsync(vm);
        vm.DownloadCommand.Execute(null);
        var request = Assert.Single(vm.Result);
        Assert.Equal(path, request.ReplaceTarget);
        Assert.False(request.AllowDuplicate);
    }

    [Fact]
    public async Task Existing_file_default_numbered_request_has_no_replace_target()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        await File.WriteAllTextAsync(Path.Combine(_dir, "exists2.bin"), "x");
        using var vm = NewVm(server.FileUri, "exists2.bin", new FakeLookup());
        await WaitProbeAsync(vm);
        vm.DownloadCommand.Execute(null);
        Assert.Null(Assert.Single(vm.Result).ReplaceTarget);
    }

    [Fact]
    public async Task Show_existing_file_closes_without_request()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var path = Path.Combine(_dir, "exists3.bin");
        await File.WriteAllTextAsync(path, "x");
        using var vm = NewVm(server.FileUri, "exists3.bin", new FakeLookup());
        vm.IsShowExistingFile = true;
        vm.LaterCommand.Execute(null);
        Assert.Equal(CaptureOutcome.ShowExistingFile, vm.Outcome);
        Assert.Equal(path, vm.ExistingFilePath);
        Assert.Empty(vm.Result);
    }

    [Fact]
    public async Task Overwrite_is_hidden_for_streams()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var hls = new Uri(server.BaseUri, "/live/stream.m3u8");
        await File.WriteAllTextAsync(Path.Combine(_dir, "stream.mp4"), "x");
        var settings = new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false };
        using var vm = new CaptureConfirmViewModel(
            new AddUrlViewModel(new DownloadEngine(), new Dialogs(), settings, hls.AbsoluteUri, new CaptureOptions(), hls),
            new CaptureOptions(), new FakeLookup(), new AppSettings { ExistingFileAction = ExistingFileAction.Overwrite });
        vm.FileName = "stream.mp4";
        Assert.True(vm.IsMedia || vm.Inner.IsStream);
        Assert.Equal(ConflictKind.FileExists, vm.Kind);
        Assert.False(vm.CanOverwrite);
        Assert.Equal(ConflictChoice.AddNumberedFile, vm.Choice); // hatırlanan "üzerine yaz" akışta uygulanmaz
    }

    [Fact]
    public async Task Remembered_choices_are_preselected()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        using var inList = NewVm(server.FileUri, "a.bin", new FakeLookup { Unfinished = Item(server.FileUri, _dir, DownloadState.Queued) },
            new AppSettings { DuplicateInListAction = DuplicateInListAction.AddNumbered });
        Assert.Equal(ConflictChoice.AddNumberedDownload, inList.Choice);

        await File.WriteAllTextAsync(Path.Combine(_dir, "exists4.bin"), "x");
        using var file = NewVm(server.FileUri, "exists4.bin", new FakeLookup(), new AppSettings { ExistingFileAction = ExistingFileAction.Overwrite });
        Assert.Equal(ConflictChoice.Overwrite, file.Choice);
        Assert.True(file.HasConflict); // uyarı satırı yine görünür
    }

    [Fact]
    public async Task Remember_checkbox_reports_choice_for_the_matching_conflict_only()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var remembered = new List<(DuplicateInListAction? InList, ExistingFileAction? File)>();
        await File.WriteAllTextAsync(Path.Combine(_dir, "exists5.bin"), "x");
        using var vm = NewVm(server.FileUri, "exists5.bin", new FakeLookup(), null, (a, b) => remembered.Add((a, b)));
        vm.IsOverwrite = true;
        vm.RememberChoice = true;
        await WaitProbeAsync(vm);
        vm.DownloadCommand.Execute(null);
        Assert.Equal([((DuplicateInListAction?)null, (ExistingFileAction?)ExistingFileAction.Overwrite)], remembered);

        var other = new List<(DuplicateInListAction? InList, ExistingFileAction? File)>();
        using var inList = NewVm(server.FileUri, "a.bin", new FakeLookup { Unfinished = Item(server.FileUri, _dir, DownloadState.Paused) }, null,
            (a, b) => other.Add((a, b)));
        inList.RememberChoice = true;
        inList.DownloadCommand.Execute(null);
        Assert.Equal([((DuplicateInListAction?)DuplicateInListAction.ShowExisting, (ExistingFileAction?)null)], other);

        var none = new List<int>();
        using var plain = NewVm(server.FileUri, "fresh.bin", new FakeLookup(), null, (_, _) => none.Add(1));
        plain.RememberChoice = true;
        await WaitProbeAsync(plain);
        plain.DownloadCommand.Execute(null);
        Assert.Empty(none); // çakışma yoksa hatırlanacak seçim yok
    }

    [Fact]
    public async Task Pending_decision_is_dropped_when_probe_reveals_a_conflict()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var settings = new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false };

        string probedName;
        using (var first = new CaptureConfirmViewModel(
            new AddUrlViewModel(new DownloadEngine(), new Dialogs(), settings, server.FileUri.AbsoluteUri, new CaptureOptions(), server.FileUri), new CaptureOptions()))
        {
            await WaitProbeAsync(first);
            probedName = first.FileName;
            Assert.NotEmpty(probedName);
        }

        var path = Path.Combine(_dir, probedName);
        await File.WriteAllTextAsync(path, "x");
        using var vm = new CaptureConfirmViewModel(
            new AddUrlViewModel(new DownloadEngine(), new Dialogs(), settings, server.FileUri.AbsoluteUri, new CaptureOptions(), server.FileUri),
            new CaptureOptions(), new FakeLookup(), new AppSettings { ExistingFileAction = ExistingFileAction.Overwrite });
        var closed = new List<bool>();
        vm.CloseRequested += closed.Add;

        Assert.False(vm.HasConflict); // ad henüz bilinmiyor
        vm.DownloadCommand.Execute(null); // ön izleme sürerken karar
        Assert.True(vm.IsWaitingForProbe);
        await WaitProbeAsync(vm);

        Assert.True(vm.HasConflict);
        Assert.False(vm.IsWaitingForProbe);
        Assert.Empty(closed); // uyarı görülmeden kapanmadı/eklenmedi
        Assert.Empty(vm.Result);
        Assert.Equal(CaptureOutcome.Cancelled, vm.Outcome);
        Assert.Equal(ConflictChoice.Overwrite, vm.Choice); // hatırlanan seçim ön işaretli, kullanıcı değiştirebilir

        vm.IsAddNumberedFile = true;
        vm.DownloadCommand.Execute(null);
        Assert.Equal([true], closed);
        Assert.Null(Assert.Single(vm.Result).ReplaceTarget);
    }

    [Fact]
    public async Task Numbered_new_download_is_not_offered_for_streams()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var hls = new Uri(server.BaseUri, "/live/stream.m3u8");
        var settings = new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false };
        using var vm = new CaptureConfirmViewModel(
            new AddUrlViewModel(new DownloadEngine(), new Dialogs(), settings, hls.AbsoluteUri, new CaptureOptions(), hls),
            new CaptureOptions(), new FakeLookup { Unfinished = Item(hls, _dir, DownloadState.Paused) },
            new AppSettings { DuplicateInListAction = DuplicateInListAction.AddNumbered });
        Assert.Equal(ConflictKind.InList, vm.Kind);
        Assert.False(vm.CanAddNumberedDownload);
        Assert.Equal(ConflictChoice.ShowExistingDownload, vm.Choice);
    }

    [Fact]
    public async Task Completed_numbered_file_can_be_overwritten_and_claimed_target_cannot()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var finished = Path.Combine(_dir, "movie (1).bin");
        await File.WriteAllTextAsync(finished, "x"); // "movie.bin" yok; önceki indirme "movie (1).bin" olarak bitmişti
        var completed = Item(server.FileUri, _dir, DownloadState.Completed, finished);
        using var vm = NewVm(server.FileUri, "movie.bin", new FakeLookup { Completed = completed });
        Assert.Equal(ConflictKind.FileExists, vm.Kind);
        Assert.Equal("Bu dosya zaten var: movie (1).bin.", vm.ConflictMessage);
        Assert.True(vm.CanOverwrite);
        vm.IsOverwrite = true;
        await WaitProbeAsync(vm);
        vm.DownloadCommand.Execute(null);
        var request = Assert.Single(vm.Result);
        Assert.Equal(finished, request.ReplaceTarget);
        Assert.Equal("movie (1).bin", request.FileName);
        Assert.Equal(1, request.ReplaceTargetSize);

        var claimedPath = Path.Combine(_dir, "claimed.bin");
        await File.WriteAllTextAsync(claimedPath, "x");
        using var claimed = NewVm(server.FileUri, "claimed.bin", new FakeLookup { Claimed = true });
        Assert.Equal(ConflictKind.FileExists, claimed.Kind);
        Assert.False(claimed.CanOverwrite);
    }

    [Fact]
    public async Task Conflict_is_recomputed_when_name_or_folder_changes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1024 });
        var other = Folder("recompute-other");
        await File.WriteAllTextAsync(Path.Combine(_dir, "present.bin"), "x");
        using var vm = NewVm(server.FileUri, "absent.bin", new FakeLookup());
        await WaitProbeAsync(vm);
        Assert.False(vm.HasConflict);

        vm.FileName = "present.bin";
        Assert.Equal(ConflictKind.FileExists, vm.Kind);
        Assert.Equal("Bu dosya zaten var: present.bin.", vm.ConflictMessage);

        vm.Inner.TargetFolder = other; // başka klasörde yok
        Assert.False(vm.HasConflict);

        vm.Inner.TargetFolder = _dir;
        Assert.True(vm.HasConflict);
        vm.FileName = "absent.bin";
        Assert.False(vm.HasConflict);
    }

    [Fact]
    public void Target_path_follows_category_rules_without_creating_folders()
    {
        var root = Folder("target-path");
        var cats = DownloadCategories.Defaults;
        Assert.Equal(Path.Combine(root, "Video", "a.mp4"), DuplicateCheck.ResolveTargetPath(root, "a.mp4", true, cats));
        Assert.Equal(Path.Combine(root, "a.mp4"), DuplicateCheck.ResolveTargetPath(root, "a.mp4", false, cats));
        Assert.Null(DuplicateCheck.ResolveTargetPath(root, "", false, cats));
        Assert.Null(DuplicateCheck.ResolveTargetPath(root, @"..\x", false, cats));
        Assert.False(Directory.Exists(Path.Combine(root, "Video")));
    }
}
