using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Storage;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

[CollectionDefinition("Queue", DisableParallelization = true)]
public sealed class QueueCollection;

/// <summary>Faz 8: Core kuyruk yöneticisi (zamanlayıcı, durum makinesi, kalıcılık, sırlar).</summary>
[Collection("Queue")]
public sealed class QueueTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "queue-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public QueueTests() => Directory.CreateDirectory(_dir);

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

    private string QueueFile => Path.Combine(_dir, "state", "queue.json");

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, "dl", name);
        Directory.CreateDirectory(path);
        return path;
    }

    private DownloadManager NewManager(
        int concurrent = 3, int budget = 8, ISecretProtector? protector = null, bool noProtector = false, TimeSpan? persistInterval = null)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = QueueFile,
            MaxConcurrentDownloads = concurrent,
            HostConnectionBudget = budget,
            SecretProtector = protector,
            DisableDefaultSecretProtector = noProtector,
            ProgressPersistInterval = persistInterval ?? TimeSpan.FromSeconds(5),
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
        return manager;
    }

    private static AddDownloadRequest AddReq(
        MockDownloadServer server, string folder, int connections = 2, bool start = true, long? maxSpeed = null, string? query = null) => new()
    {
        MaxBytesPerSecond = maxSpeed,
        Uri = query is null ? server.FileUri : new UriBuilder(server.FileUri) { Query = query }.Uri,
        TargetFolder = folder,
        Connections = connections,
        HttpVersion = HttpVersionPreference.Http11,
        StartImmediately = start,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null, string what = "koşul")
    {
        var sw = Stopwatch.StartNew();
        var limit = timeout ?? TimeSpan.FromSeconds(60);
        while (!condition())
        {
            if (sw.Elapsed > limit)
            {
                throw new TimeoutException($"Zaman aşımı: {what}");
            }

            await Task.Delay(15);
        }
    }

    private static Task WaitStateAsync(DownloadManager m, Guid id, DownloadState state, TimeSpan? timeout = null) =>
        WaitUntilAsync(() => m.Get(id)?.State == state, timeout, $"{state} durumu");

    private static Task WaitDownloadedAsync(DownloadManager m, Guid id, long minBytes = 1) =>
        WaitUntilAsync(
            () => m.Get(id) is { State: DownloadState.Downloading, FinalPath: not null, PersistedBytes: var b } && b >= minBytes, what: "ilerleme");

    [Fact]
    public async Task Categories_use_content_disposition_and_preserve_collision_rules_after_queue_reload()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            ContentDisposition = "attachment; filename=\"report.PDF\"",
            RedirectStatusCode = 302,
            RedirectFileName = "clip.mp4",
        });
        var root = Folder("category-reload");
        var folder = Path.Combine(root, "Documents");
        Directory.CreateDirectory(folder);
        var existing = Path.Combine(folder, "report.PDF");
        await File.WriteAllTextAsync(existing, "keep");

        var manager = NewManager();
        var id = manager.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = root,
            ApplyCategory = true,
            StartImmediately = false,
        }).Id;
        await manager.DisposeAsync();

        var restored = NewManager();
        Assert.True(restored.Get(id)!.ApplyCategory);
        Assert.Null(restored.Get(id)!.FinalPath);
        restored.Start();
        Assert.True(restored.Resume(id));

        await AssertCompletedWithHashAsync(restored, id, server);
        Assert.Equal(Path.Combine(folder, "report (1).PDF"), restored.Get(id)!.FinalPath);
        Assert.Equal("keep", await File.ReadAllTextAsync(existing));
        Assert.False(Directory.Exists(Path.Combine(root, "Video")));
    }

    [Theory]
    [InlineData(true, true, "Video")]
    [InlineData(true, false, "")]
    [InlineData(false, true, "")]
    public async Task Category_selection_respects_redirects_settings_and_item_opt_out(
        bool applyCategory, bool enabled, string category)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            RedirectStatusCode = 302,
            RedirectFileName = "clip.mp4",
        });
        var root = Folder("category-policy");
        var manager = NewManager();
        new AppSettings { CategorizeDownloads = enabled }.ApplyTo(manager);
        manager.Start();
        var id = manager.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = root,
            ApplyCategory = applyCategory,
        }).Id;

        await AssertCompletedWithHashAsync(manager, id, server);
        Assert.Equal(Path.Combine(root, category, "clip.mp4"), manager.Get(id)!.FinalPath);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(@"..\escape")]
    [InlineData("C:")]
    public async Task Category_target_rejects_unsafe_folder_names(string name)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions());
        var root = Folder("category-invalid");
        var manager = NewManager();
        new AppSettings { Categories = [new(name, [])] }.ApplyTo(manager);
        manager.Start();
        var id = manager.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = root,
            ApplyCategory = true,
        }).Id;

        await WaitStateAsync(manager, id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.UnsafePath, manager.Get(id)!.ErrorCode);
        Assert.Null(manager.Get(id)!.FinalPath);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        Assert.False(Directory.Exists(Path.Combine(root, "..", "escape")));
    }

    [Fact]
    public async Task Category_resume_keeps_persisted_path_after_settings_change()
    {
        var options = new MockServerOptions
        {
            ContentDisposition = "attachment; filename=\"clip.mp4\"",
            Size = 2 * 1024 * 1024,
            BytesPerSecond = 256 * 1024,
        };
        await using var server = await MockDownloadServer.StartAsync(options);
        var root = Folder("category-resume");
        var manager = NewManager();
        manager.Start();
        var id = manager.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = root,
            ApplyCategory = true,
            Connections = 1,
        }).Id;
        await WaitDownloadedAsync(manager, id);
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(id));
        var firstPath = Path.Combine(root, "Video", "clip.mp4");
        Assert.Equal(firstPath, manager.Get(id)!.FinalPath);
        await manager.DisposeAsync();

        var restored = NewManager();
        new AppSettings { Categories = [new("Filmler", ["mp4"])] }.ApplyTo(restored);
        options.BytesPerSecond = null;
        var requestsBeforeResume = server.Requests.Count;
        restored.Start();
        Assert.True(restored.Resume(id));
        await AssertCompletedWithHashAsync(restored, id, server);
        Assert.Equal(firstPath, restored.Get(id)!.FinalPath);
        Assert.Contains(server.Requests.Skip(requestsBeforeResume), request => request.GetHeader("If-Range") is not null);
        Assert.False(Directory.Exists(Path.Combine(root, "Filmler")));
    }

    private static MockServerOptions Throttled(long size, int bps) => new() { Size = size, BytesPerSecond = bps };

    private static async Task AssertCompletedWithHashAsync(DownloadManager m, Guid id, MockDownloadServer server)
    {
        await WaitStateAsync(m, id, DownloadState.Completed, TimeSpan.FromSeconds(90));
        var item = m.Get(id)!;
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(item.FinalPath!));
    }

    // ---- zamanlayıcı ----

    [Fact]
    public async Task Concurrency_limit_2_with_5_items_all_complete_with_correct_hash()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(3L * 1024 * 1024, 6 * 1024 * 1024));
        var m = NewManager(concurrent: 2);
        var peak = 0;
        var startOrder = new List<Guid>();
        m.ItemChanged += item =>
        {
            lock (startOrder)
            {
                peak = Math.Max(peak, m.Items.Count(i => i.IsActive));
                if (item.State == DownloadState.Starting)
                {
                    startOrder.Add(item.Id);
                }
            }
        };
        var ids = Enumerable.Range(0, 5).Select(i => m.Add(AddReq(server, Folder("c" + i), connections: 1)).Id).ToList();
        m.Start();

        foreach (var id in ids)
        {
            await AssertCompletedWithHashAsync(m, id, server);
        }

        Assert.True(peak <= 2, $"aynı anda {peak} aktif öğe");
        Assert.True(server.PeakConcurrentServed <= 2, $"sunucu tepesi {server.PeakConcurrentServed}");
        lock (startOrder)
        {
            Assert.Equal(ids, startOrder); // FIFO
        }
    }

    [Fact]
    public async Task Move_changes_start_order_and_nothing_starts_before_Start()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(1024 * 1024, 4 * 1024 * 1024));
        var m = NewManager(concurrent: 1);
        var a = m.Add(AddReq(server, Folder("a"), 1)).Id;
        var b = m.Add(AddReq(server, Folder("b"), 1)).Id;
        var c = m.Add(AddReq(server, Folder("c"), 1)).Id;
        await Task.Delay(150);
        Assert.All(m.Items, i => Assert.Equal(DownloadState.Queued, i.State));

        Assert.True(m.Move(c, 0));
        Assert.Equal([c, a, b], m.Items.Select(i => i.Id));
        var order = new List<Guid>();
        m.ItemChanged += i =>
        {
            if (i.State == DownloadState.Starting)
            {
                lock (order)
                {
                    order.Add(i.Id);
                }
            }
        };
        m.Start();
        foreach (var id in new[] { a, b, c })
        {
            await WaitStateAsync(m, id, DownloadState.Completed);
        }

        lock (order)
        {
            Assert.Equal([c, a, b], order);
        }
    }

    [Fact]
    public async Task Host_budget_caps_total_connections_and_waiting_item_does_not_block_other_host()
    {
        await using var s1 = await MockDownloadServer.StartAsync(Throttled(12L * 1024 * 1024, 3 * 1024 * 1024));
        await using var s2 = await MockDownloadServer.StartAsync(Throttled(2L * 1024 * 1024, 4 * 1024 * 1024));
        var m = NewManager(concurrent: 3, budget: 1);
        var a = m.Add(AddReq(s1, Folder("a"), connections: 4)).Id;
        var b = m.Add(AddReq(s1, Folder("b"), connections: 4)).Id;
        var c = m.Add(AddReq(s1, Folder("c"), connections: 4)).Id;
        var d = m.Add(AddReq(s2, Folder("d"), connections: 4)).Id; // başka host: tam bütçe
        m.Start();

        Assert.Equal(1, m.Get(a)!.GrantedConnections);
        Assert.Equal(DownloadState.Queued, m.Get(b)!.State);
        Assert.Equal(DownloadState.Queued, m.Get(c)!.State); // bütçe 0: bekler
        Assert.Equal(1, m.Get(d)!.GrantedConnections); // c'nin ardındaki başka host tıkanmadı (baş-tıkanma yok)

        foreach (var id in new[] { a, b, c })
        {
            await AssertCompletedWithHashAsync(m, id, s1);
        }

        await AssertCompletedWithHashAsync(m, d, s2);
        Assert.Equal(1, s1.PeakConcurrentServed);
    }

    [Fact]
    public async Task Saturated_host_shares_live_connections_and_restores_capacity_after_completion()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(16L * 1024 * 1024, 2 * 1024 * 1024));
        await using var other = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 512 * 1024));
        var m = NewManager();
        m.Start();
        var a = m.Add(AddReq(server, Folder("first"), connections: 8)).Id;
        var independent = m.Add(AddReq(other, Folder("independent"), connections: 8)).Id;
        await WaitUntilAsync(() => server.CurrentConcurrentServed == 8 && other.CurrentConcurrentServed == 8);
        await WaitDownloadedAsync(m, a, 1024 * 1024);
        Assert.Equal(8, m.Get(a)!.GrantedConnections);
        Assert.Equal(8, m.Get(independent)!.GrantedConnections);

        var b = m.Add(AddReq(server, Folder("second"), connections: 8, maxSpeed: 3 * 1024 * 1024)).Id;
        await WaitUntilAsync(() => m.Get(b)!.PersistedBytes > 0, TimeSpan.FromSeconds(1), "ikinci indirmenin ilk yazımı");
        Assert.Equal(4, m.Get(a)!.GrantedConnections);
        Assert.Equal(4, m.Get(b)!.GrantedConnections);
        Assert.Equal(8, m.Get(independent)!.GrantedConnections);
        await WaitUntilAsync(() => server.CurrentConcurrentServed == 8, TimeSpan.FromSeconds(1), "paylaşım sonrası etkin istekler");
        for (var sample = 0; sample < 5; sample++)
        {
            await Task.Delay(40);
            Assert.InRange(server.CurrentConcurrentServed, 1, 8);
            Assert.Equal(DownloadState.Downloading, m.Get(a)!.State);
            Assert.Equal(DownloadState.Downloading, m.Get(b)!.State);
        }

        await AssertCompletedWithHashAsync(m, a, server);
        Assert.Equal(DownloadState.Downloading, m.Get(b)!.State);
        Assert.Equal(8, m.Get(b)!.GrantedConnections);
        await WaitUntilAsync(() => server.CurrentConcurrentServed == 8, TimeSpan.FromSeconds(2), "ikinci indirmenin geri kazandığı istekler");
        await AssertCompletedWithHashAsync(m, b, server);
        await AssertCompletedWithHashAsync(m, independent, other);
    }

    [Fact]
    public async Task Restart_from_checkpoint_during_host_share_reduction_preserves_both_files()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(12L * 1024 * 1024, 512 * 1024));
        var m = NewManager(concurrent: 2);
        m.Start();
        var a = m.Add(AddReq(server, Folder("before-restart"), connections: 8, query: "job=first")).Id;
        await WaitUntilAsync(() => server.CurrentConcurrentServed == 8);
        await WaitDownloadedAsync(m, a);
        var b = m.Add(AddReq(server, Folder("during-restart"), connections: 8, query: "job=second")).Id;
        Assert.Equal(4, m.Get(a)!.GrantedConnections);
        Assert.Equal(4, m.Get(b)!.GrantedConnections);
        await WaitDownloadedAsync(m, b);
        await m.FlushAsync();

        var savedQueue = await File.ReadAllBytesAsync(QueueFile);
        var firstPath = m.Get(a)!.FinalPath!;
        var secondPath = m.Get(b)!.FinalPath!;
        var firstCheckpoint = await ReadCheckpointAsync(firstPath);
        var secondCheckpoint = await ReadCheckpointAsync(secondPath);

        // Süreç kaybını, temiz kapanışın yazdığı son journal ve kuyruk yerine canlı kayıtları yükleyerek canlandır.
        await m.DisposeAsync();
        await File.WriteAllBytesAsync(QueueFile, savedQueue);
        await WriteCheckpointAsync(firstPath, firstCheckpoint);
        await WriteCheckpointAsync(secondPath, secondCheckpoint);

        var requestsBeforeRestart = server.Requests.Count;
        var restored = NewManager(concurrent: 2);
        Assert.Equal(DownloadState.Paused, restored.Get(a)!.State);
        Assert.Equal(DownloadState.Paused, restored.Get(b)!.State);
        restored.Start();
        Assert.True(restored.Resume(a));
        Assert.True(restored.Resume(b));
        await AssertCompletedWithHashAsync(restored, a, server);
        await AssertCompletedWithHashAsync(restored, b, server);
        Assert.Equal(firstPath, restored.Get(a)!.FinalPath);
        Assert.Equal(secondPath, restored.Get(b)!.FinalPath);
        var resumedRequests = server.Requests.Skip(requestsBeforeRestart).ToArray();
        AssertResumedFromCheckpoint(firstCheckpoint, "/file?job=first", resumedRequests);
        AssertResumedFromCheckpoint(secondCheckpoint, "/file?job=second", resumedRequests);
    }

    private static async Task<DownloadMetadata> ReadCheckpointAsync(string finalPath)
    {
        DownloadMetadata? checkpoint = null;
        await WaitUntilAsync(() =>
        {
            var (status, metadata) = ResumeJournal.TryLoad(finalPath);
            checkpoint = metadata;
            return status == JournalLoadStatus.Ok && metadata!.Segments.Any(s => s.PersistedOffset > s.Start && s.PersistedOffset < s.End);
        });
        return checkpoint!;
    }

    private static Task WriteCheckpointAsync(string finalPath, DownloadMetadata checkpoint) =>
        File.WriteAllBytesAsync(ResumeJournal.MetaPathFor(finalPath),
            JsonSerializer.SerializeToUtf8Bytes(checkpoint, BoltFetchJsonContext.Default.DownloadMetadata));

    private static void AssertResumedFromCheckpoint(DownloadMetadata checkpoint, string path, RecordedRequest[] requests)
    {
        var resumedPrefixes = checkpoint.Segments.Where(s => s.PersistedOffset > s.Start && s.PersistedOffset < s.End)
            .Select(s => $"bytes={s.PersistedOffset}-").ToArray();
        Assert.Contains(requests, r => r.PathAndQuery == path && r.GetHeader("Range") is { } range
            && resumedPrefixes.Any(prefix => range.StartsWith(prefix, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SetConnections_is_clamped_by_remaining_host_budget()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(12L * 1024 * 1024, 2 * 1024 * 1024));
        var m = NewManager(concurrent: 3, budget: 5);
        var a = m.Add(AddReq(server, Folder("a"), connections: 2)).Id;
        var b = m.Add(AddReq(server, Folder("b"), connections: 2)).Id;
        m.Start();
        Assert.Equal(2, m.Get(a)!.GrantedConnections);
        Assert.Equal(2, m.Get(b)!.GrantedConnections);

        Assert.True(m.SetConnections(a, 8));
        Assert.Equal(8, m.Get(a)!.Connections);
        Assert.Equal(3, m.Get(a)!.GrantedConnections); // 5 - 2 (b'nin payı)
        await m.CancelAsync(a);
        await m.CancelAsync(b);
    }

    [Fact]
    public async Task Global_speed_limit_applies_across_items_and_can_be_changed_while_running()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2L * 1024 * 1024 });
        var m = NewManager(concurrent: 2);
        m.SetGlobalSpeedLimit(1024 * 1024);
        Assert.Equal(1024 * 1024, m.GlobalMaxBytesPerSecond);
        var a = m.Add(AddReq(server, Folder("a"), 1)).Id;
        var b = m.Add(AddReq(server, Folder("b"), 1)).Id;
        var sw = Stopwatch.StartNew();
        m.Start();
        await WaitStateAsync(m, a, DownloadState.Completed, TimeSpan.FromSeconds(60));
        await WaitStateAsync(m, b, DownloadState.Completed, TimeSpan.FromSeconds(60));
        Assert.True(sw.Elapsed >= TimeSpan.FromSeconds(1.5), $"4 MB toplam 1 MB/sn sınırında {sw.Elapsed} sürdü");

        m.SetGlobalSpeedLimit(null);
        Assert.Null(m.GlobalMaxBytesPerSecond);
    }

    // ---- duraklat / devam ----

    [Fact]
    public async Task Rapid_pause_resume_20_rounds_keeps_same_file_and_hash()
    {
        // Sunucu hızlı; öğe başına düşük hız sınırı 20 tur bitmeden tamamlanmayı engeller (256 KB/sn; her devamda 1 sn patlama de olsa 32 MB'a ulaşılamaz).
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 32L * 1024 * 1024 });
        var m = NewManager();
        var folder = Folder("rapid");
        var failed = new List<DownloadItem>();
        m.ItemChanged += i =>
        {
            if (i.State == DownloadState.Failed)
            {
                lock (failed)
                {
                    failed.Add(i);
                }
            }
        };
        var id = m.Add(AddReq(server, folder, connections: 2, maxSpeed: 256 * 1024)).Id;
        m.Start();
        var rnd = new Random(1234);

        var downloadingPauses = 0;
        for (var round = 0; round < 20; round++)
        {
            if (round % 2 == 1)
            {
                await WaitStateAsync(m, id, DownloadState.Downloading, TimeSpan.FromSeconds(20)); // Starting/probe'a denk gelmesin
                await Task.Delay(rnd.Next(5, 60));
            }
            else
            {
                await Task.Delay(rnd.Next(5, 150));
            }

            Assert.True(m.Get(id)!.State != DownloadState.Completed, $"tur {round}: {m.Get(id)}"); // tur sayısı gerçekten 20
            if (m.Get(id)!.State == DownloadState.Downloading)
            {
                downloadingPauses++;
            }

            if (round % 3 == 0)
            {
                // Pausing sırasında Devam: geçersiz sayılmaz, duraklatma bitince yeniden kuyruğa alınır.
                var pausing = m.PauseAsync(id);
                if (m.Get(id)!.State == DownloadState.Pausing)
                {
                    Assert.True(m.Resume(id));
                }

                await pausing;
            }
            else
            {
                var r = await m.PauseAsync(id);
                Assert.True(r is PauseResult.Paused, r.ToString());
                m.Resume(id);
            }
        }

        Assert.True(downloadingPauses >= 5, $"Downloading durumunda duraklatma sayısı: {downloadingPauses}");
        m.SetMaxSpeed(id, null); // sınırı kaldır, tamamlanmayı bekle
        if (m.Get(id)!.State == DownloadState.Paused)
        {
            m.Resume(id);
        }

        await AssertCompletedWithHashAsync(m, id, server);
        lock (failed)
        {
            Assert.Empty(failed);
        }

        Assert.Equal(["file"], Directory.GetFiles(folder).Select(Path.GetFileName)); // (1) yok, artık .part/.lock/.meta yok
        Assert.Equal(Path.Combine(folder, "file"), m.Get(id)!.FinalPath);
    }

    [Fact]
    public async Task Add_with_same_url_and_folder_returns_the_existing_item()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(1024 * 1024, 4 * 1024 * 1024));
        var m = NewManager();
        var folder = Folder("dup");
        var a = m.Add(AddReq(server, folder, 1, start: false), out var aExisted);
        var b = m.Add(AddReq(server, folder, 1), out var bExisted);
        Assert.False(aExisted);
        Assert.True(bExisted);
        Assert.Equal(a.Id, b.Id);
        Assert.Single(m.Items);

        var c = m.Add(AddReq(server, Folder("dup2"), 1), out var cExisted); // başka klasör: yeni öğe
        Assert.False(cExisted);
        Assert.NotEqual(a.Id, c.Id);

        Assert.True(await m.CancelAsync(a.Id)); // terminal: aynı URL artık yeni öğe olabilir
        var d = m.Add(AddReq(server, folder, 1, start: false), out var dExisted);
        Assert.False(dExisted);
        Assert.NotEqual(a.Id, d.Id);
    }

    [Fact]
    public async Task Add_rejects_url_userinfo_and_accepts_null_headers()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var m = NewManager();
        var withUserInfo = new UriBuilder(server.FileUri) { UserName = "user", Password = "pw" }.Uri;
        Assert.Throws<ArgumentException>(() => m.Add(new AddDownloadRequest { Uri = withUserInfo, TargetFolder = Folder("ui") }));
        Assert.Empty(m.Items);

        var id = m.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = Folder("nh"),
            Connections = 1,
            HttpVersion = HttpVersionPreference.Http11,
            Headers = null!,
        }).Id;
        m.Start();
        await AssertCompletedWithHashAsync(m, id, server);
    }

    private string WriteQueueWithItems(string folder, string? finalPath, string state, int count, string url = "http://127.0.0.1:1/file")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(QueueFile)!);
        var items = Enumerable.Range(0, count).Select(_ => new
        {
            Id = Guid.NewGuid(),
            Url = url,
            TargetFolder = folder,
            FinalPath = finalPath,
            State = state,
            Connections = 2,
            CanResume = true,
            AddedAt = DateTimeOffset.UtcNow,
        }).ToList();
        File.WriteAllText(QueueFile, System.Text.Json.JsonSerializer.Serialize(new { FormatVersion = 1, Items = items }));
        return string.Join(',', items.Select(i => i.Id));
    }

    [Fact]
    public async Task Items_sharing_a_final_path_are_not_started_together_and_delete_keeps_the_others_files()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 1024 * 1024));
        var folder = Folder("shared");
        var final = Path.Combine(folder, "file");
        File.WriteAllText(final + ".part", "DATA");
        var ids = WriteQueueWithItems(folder, final, "Paused", 2, server.FileUri.AbsoluteUri).Split(',').Select(Guid.Parse).ToList();

        var m = NewManager();
        m.Start();
        Assert.True(m.Resume(ids[0]));
        Assert.True(m.Resume(ids[1]));
        Assert.Single(m.Items, i => i.IsActive); // biri çalışırken diğeri bekler
        Assert.Single(m.Items, i => i.State == DownloadState.Queued);
        await m.CancelAsync(ids[0]);
        await m.CancelAsync(ids[1]);

        File.WriteAllText(final + ".part", "DATA");
        Assert.True(await m.RemoveAsync(ids[0], deleteFiles: true));
        Assert.True(File.Exists(final + ".part")); // diğer öğe aynı .part'a başvuruyor: dokunulmadı
        Assert.True(await m.RemoveAsync(ids[1], deleteFiles: true));
        Assert.False(File.Exists(final + ".part"));
    }

    [Fact]
    public async Task Delete_does_not_touch_files_whose_journal_belongs_to_another_url()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 1024 * 1024));
        var folder = Folder("foreign");
        var final = Path.Combine(folder, "file");
        File.WriteAllText(final + ".part", "DATA");
        File.WriteAllText(
            final + ".part.idm.meta",
            "{\"FormatVersion\":1,\"Url\":\"http://other.example/x\",\"FinalUrl\":\"http://other.example/x\",\"TotalBytes\":4,\"FileName\":\"file\",\"Segments\":[{\"Start\":0,\"End\":4,\"PersistedOffset\":2}]}");
        var id = Guid.Parse(WriteQueueWithItems(folder, final, "Paused", 1));
        var m = NewManager();
        Assert.True(await m.RemoveAsync(id, deleteFiles: true));
        Assert.True(File.Exists(final + ".part"));
        Assert.True(File.Exists(final + ".part.idm.meta"));
    }

    [Fact]
    public async Task Final_path_outside_the_target_folder_is_dropped_on_load()
    {
        var folder = Folder("inside");
        var outside = Path.Combine(_dir, "outside.txt");
        File.WriteAllText(outside, "x");
        var id = Guid.Parse(WriteQueueWithItems(folder, outside, "Completed", 1));
        var m = NewManager();
        Assert.Null(m.Get(id)!.FinalPath);
        Assert.True(await m.RemoveAsync(id, deleteFiles: true));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task Mutators_throw_after_dispose_and_concurrent_dispose_is_safe()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 2 * 1024 * 1024));
        var m = NewManager();
        var id = m.Add(AddReq(server, Folder("dis"), 1)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id);
        var d1 = m.DisposeAsync();
        var d2 = m.DisposeAsync();
        await d1;
        await d2;
        Assert.Throws<ObjectDisposedException>(() => m.Add(AddReq(server, Folder("dis2"), 1)));
        Assert.Throws<ObjectDisposedException>(() => m.Resume(id));
        Assert.Throws<ObjectDisposedException>(() => m.Retry(id));
        Assert.Throws<ObjectDisposedException>(() => m.Move(id, 0));
        Assert.Throws<ObjectDisposedException>(() => m.SetConnections(id, 2));
        Assert.Throws<ObjectDisposedException>(() => m.SetMaxSpeed(id, null));
        Assert.Throws<ObjectDisposedException>(() => m.SetCredentials(id, [], null, ProxySettings.None));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => m.CancelAsync(id));
        Assert.Equal(DownloadState.Paused, m.Get(id)!.State);
        Assert.Equal(PauseResult.Paused, await m.PauseAsync(id));
    }

    [Fact]
    public async Task Resume_during_Pausing_requeues_after_pause_finishes()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(16L * 1024 * 1024, 2 * 1024 * 1024));
        var m = NewManager();
        var id = m.Add(AddReq(server, Folder("p"), 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id);

        var pausing = m.PauseAsync(id);
        Assert.Equal(DownloadState.Pausing, m.Get(id)!.State);
        Assert.True(m.Resume(id));
        Assert.Equal(PauseResult.Paused, await pausing);
        Assert.NotEqual(DownloadState.Paused, m.Get(id)!.State); // yeniden kuyruğa alındı
        await AssertCompletedWithHashAsync(m, id, server);
        Assert.Equal(Path.Combine(Folder("p"), "file"), m.Get(id)!.FinalPath);
    }

    [Fact]
    public async Task Pause_after_Resume_during_Pausing_cancels_requeue_request()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(16L * 1024 * 1024, 2 * 1024 * 1024));
        var m = NewManager();
        var id = m.Add(AddReq(server, Folder("p"), 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id);
        var first = m.PauseAsync(id);
        Assert.True(m.Resume(id));
        var second = m.PauseAsync(id); // kullanıcı vazgeçti
        await Task.WhenAll(first, second);
        Assert.Equal(DownloadState.Paused, m.Get(id)!.State);
        Assert.True(m.Resume(id));
        await AssertCompletedWithHashAsync(m, id, server);
    }

    [Theory]
    [InlineData("noranges")]
    [InlineData("novalidator")]
    public async Task Non_resumable_item_requires_confirmation_and_restarts_visibly(string kind)
    {
        var options = kind == "noranges"
            ? new MockServerOptions { Size = 6L * 1024 * 1024, BytesPerSecond = 3 * 1024 * 1024, AcceptRanges = false }
            : new MockServerOptions { Size = 6L * 1024 * 1024, BytesPerSecond = 3 * 1024 * 1024, ETag = null, LastModified = null };
        await using var server = await MockDownloadServer.StartAsync(options);
        var m = NewManager();
        var folder = Folder("nr");
        var id = m.Add(AddReq(server, folder, 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id);
        Assert.False(m.Get(id)!.CanResume);
        var finalPath = m.Get(id)!.FinalPath;

        Assert.Equal(PauseResult.RequiresConfirmation, await m.PauseAsync(id)); // sessizce duraklatmaz
        Assert.Equal(DownloadState.Downloading, m.Get(id)!.State);

        Assert.Equal(PauseResult.Paused, await m.PauseAsync(id, allowProgressLoss: true));
        Assert.True(m.Resume(id));
        Assert.True(m.Get(id)!.RestartedFromScratch);
        await AssertCompletedWithHashAsync(m, id, server);
        Assert.Equal(finalPath, m.Get(id)!.FinalPath);
        Assert.True(m.Get(id)!.RestartedFromScratch);
        Assert.Equal(["file"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Queued_item_can_be_paused_and_resumed()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(1024 * 1024, 4 * 1024 * 1024));
        var m = NewManager();
        var id = m.Add(AddReq(server, Folder("q"), 1)).Id;
        Assert.Equal(PauseResult.Paused, await m.PauseAsync(id));
        Assert.Equal(DownloadState.Paused, m.Get(id)!.State);
        m.Start();
        await Task.Delay(100);
        Assert.Equal(DownloadState.Paused, m.Get(id)!.State);
        Assert.True(m.Resume(id));
        await AssertCompletedWithHashAsync(m, id, server);
        Assert.Equal(PauseResult.NotFound, await m.PauseAsync(Guid.NewGuid()));
        Assert.Equal(PauseResult.InvalidState, await m.PauseAsync(id));
    }

    // ---- süreç ölümü / kalıcılık ----

    private async Task<(Guid Id, string FinalPath)> StartAndSnapshotAsync(MockDownloadServer server, string folder)
    {
        var m = NewManager();
        var id = m.Add(AddReq(server, folder, 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id, 256 * 1024);
        var finalPath = m.Get(id)!.FinalPath!;
        await WaitUntilAsync(
            () => File.Exists(QueueFile) && File.ReadAllText(QueueFile).Contains("\"Downloading\"", StringComparison.Ordinal), what: "kuyruk dosyası");
        await m.FlushAsync();
        var saved = File.ReadAllText(QueueFile);
        Assert.Contains(finalPath.Replace("\\", "\\\\", StringComparison.Ordinal), saved);
        // "Süreç ölümü": gerçek ölümde temiz kapanış olmaz → kuyruk dosyası Downloading durumundaki hale geri döndürülür.
        await m.DisposeAsync();
        File.WriteAllText(QueueFile, saved);
        return (id, finalPath);
    }

    [Fact]
    public async Task Process_death_items_become_Paused_and_resume_to_same_final_path()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(24L * 1024 * 1024, 3 * 1024 * 1024));
        var folder = Folder("death");
        var (id, finalPath) = await StartAndSnapshotAsync(server, folder);

        var m2 = NewManager();
        var restored = m2.Get(id)!;
        Assert.Equal(DownloadState.Paused, restored.State);
        Assert.Equal(finalPath, restored.FinalPath);
        Assert.True(restored.CanResume);
        m2.Start();
        await Task.Delay(150);
        Assert.Equal(DownloadState.Paused, m2.Get(id)!.State);
        Assert.True(m2.Resume(id));
        await AssertCompletedWithHashAsync(m2, id, server);
        Assert.Equal(finalPath, m2.Get(id)!.FinalPath);
        Assert.Equal(["file"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("corrupt")]
    public async Task Resume_after_death_with_missing_or_corrupt_journal_keeps_the_same_name(string kind)
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(12L * 1024 * 1024, 3 * 1024 * 1024));
        var folder = Folder("jr");
        var (id, finalPath) = await StartAndSnapshotAsync(server, folder);
        var meta = finalPath + ".part.idm.meta";
        Assert.True(File.Exists(finalPath + ".part"));
        if (kind == "missing")
        {
            File.Delete(meta); // journal'ın ilk snapshot'ı hiç yazılmadan ölüm
        }
        else
        {
            File.WriteAllText(meta, "{ bozuk json");
        }

        var m2 = NewManager();
        m2.Start();
        Assert.True(m2.Resume(id));
        await AssertCompletedWithHashAsync(m2, id, server);
        Assert.Equal(finalPath, m2.Get(id)!.FinalPath); // "ad (1)"e kayma yok
        Assert.Equal(["file"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Dispose_pauses_active_downloads_and_writes_queue()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(24L * 1024 * 1024, 3 * 1024 * 1024));
        var folder = Folder("disp");
        var m = NewManager();
        var id = m.Add(AddReq(server, folder, 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id, 128 * 1024);
        await m.DisposeAsync();

        Assert.Equal(DownloadState.Paused, m.Get(id)!.State);
        Assert.Empty(Directory.GetFiles(folder, "*.lock"));
        Assert.Contains("\"Paused\"", File.ReadAllText(QueueFile));
        var m2 = NewManager();
        Assert.Equal(DownloadState.Paused, m2.Get(id)!.State);
        Assert.True(m2.Get(id)!.PersistedBytes > 0);
        m2.Start();
        Assert.True(m2.Resume(id));
        await AssertCompletedWithHashAsync(m2, id, server);
    }

    [Fact]
    public async Task Progress_bytes_are_persisted_to_queue_file_while_downloading()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 2 * 1024 * 1024));
        var m = NewManager(persistInterval: TimeSpan.FromMilliseconds(200));
        var id = m.Add(AddReq(server, Folder("pp"), 1)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id);
        await WaitUntilAsync(() => ReadPersistedBytes() > 512 * 1024, what: "ilerleme baytı dosyada");
        await m.CancelAsync(id);

        long ReadPersistedBytes()
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(QueueFile));
                return doc.RootElement.GetProperty("Items")[0].GetProperty("PersistedBytes").GetInt64();
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or FileNotFoundException)
            {
                return 0;
            }
        }
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("future-version")]
    [InlineData("bad-item")]
    [InlineData("null-item")]
    public async Task Corrupt_or_unknown_version_queue_file_is_backed_up_and_queue_opens_empty(string kind)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(QueueFile)!);
        File.WriteAllText(QueueFile, kind switch
        {
            "garbage" => "\0\0 not json",
            "future-version" => "{\"FormatVersion\":99,\"Items\":[]}",
            "null-item" => "{\"FormatVersion\":1,\"Items\":[null]}",
            _ => "{\"FormatVersion\":1,\"Items\":[{\"Id\":\"00000000-0000-0000-0000-000000000000\",\"Url\":\"nope\"}]}",
        });

        var m = NewManager();
        Assert.Empty(m.Items);
        var backups = Directory.GetFiles(Path.GetDirectoryName(QueueFile)!, "queue.json.bad-*");
        Assert.Single(backups);
        Assert.False(File.Exists(QueueFile));

        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var id = m.Add(AddReq(server, Folder("after"), 1)).Id;
        m.Start();
        await AssertCompletedWithHashAsync(m, id, server);
        await m.FlushAsync();
        Assert.True(File.Exists(QueueFile));
    }

    // ---- hata / yeniden deneme / silme ----

    [Fact]
    public async Task RemoteFileChanged_fails_with_code_and_Retry_restarts_from_scratch()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(12L * 1024 * 1024, 3 * 1024 * 1024));
        var m = NewManager();
        var folder = Folder("rfc");
        var id = m.Add(AddReq(server, folder, 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id, 256 * 1024);
        var finalPath = m.Get(id)!.FinalPath;
        Assert.Equal(PauseResult.Paused, await m.PauseAsync(id));

        server.Options.ETag = "\"changed-v2\""; // uzak dosya değişti (içerik aynı → hash aynı)
        Assert.True(m.Resume(id));
        await WaitStateAsync(m, id, DownloadState.Failed);
        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, m.Get(id)!.ErrorCode);

        Assert.True(m.Retry(id));
        await AssertCompletedWithHashAsync(m, id, server);
        Assert.Equal(finalPath, m.Get(id)!.FinalPath);
        Assert.Null(m.Get(id)!.ErrorCode);
        Assert.Equal(["file"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Remove_without_deleting_files_keeps_them_and_with_delete_removes_only_own_files()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 3 * 1024 * 1024));
        var folder = Folder("rm");
        var other = Path.Combine(folder, "other.bin");
        File.WriteAllText(other, "baska");
        var m = NewManager();
        var removed = new List<Guid>();
        m.ItemRemoved += removed.Add;

        // Aktif öğe: dosyayla sil → durdurulur, .part/.meta/.lock gider, başkasının dosyası kalır.
        var a = m.Add(AddReq(server, folder, 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, a, 128 * 1024);
        var finalA = m.Get(a)!.FinalPath!;
        Assert.True(File.Exists(finalA + ".part"));
        Assert.True(await m.RemoveAsync(a, deleteFiles: true));
        Assert.Null(m.Get(a));
        Assert.Equal([other], Directory.GetFiles(folder));
        Assert.Equal([a], removed);

        // Tamamlanmış öğe: listeden kaldır (dosya kalır), sonra dosyayla sil.
        var b = m.Add(AddReq(server, folder, 2)).Id;
        await WaitStateAsync(m, b, DownloadState.Completed, TimeSpan.FromSeconds(60));
        var finalB = m.Get(b)!.FinalPath!;
        Assert.True(await m.RemoveAsync(b, deleteFiles: false));
        Assert.True(File.Exists(finalB));
        var c = m.Add(AddReq(server, folder, 2)).Id;
        await WaitStateAsync(m, c, DownloadState.Completed, TimeSpan.FromSeconds(60));
        var finalC = m.Get(c)!.FinalPath!;
        Assert.NotEqual(finalB, finalC); // mevcut dosyaya dokunulmadı: (1)
        Assert.True(await m.RemoveAsync(c, deleteFiles: true));
        Assert.False(File.Exists(finalC));
        Assert.True(File.Exists(finalB));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task Failed_and_Completed_items_round_trip_through_the_queue_file()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var m = NewManager();
        var failed = m.Add(new AddDownloadRequest
        {
            Uri = new Uri(server.BaseUri, "/missing"),
            TargetFolder = Folder("rt-f"),
            Connections = 1,
            HttpVersion = HttpVersionPreference.Http11,
        }).Id;
        var ok = m.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = Folder("rt-ok"),
            Connections = 1,
            HttpVersion = HttpVersionPreference.Http11,
            ComputeHash = true,
        }).Id;
        m.Start();
        await WaitStateAsync(m, failed, DownloadState.Failed);
        await AssertCompletedWithHashAsync(m, ok, server);
        var before = m.Get(failed)!;
        var completedBefore = m.Get(ok)!;
        Assert.NotNull(before.ErrorCode);
        Assert.NotNull(completedBefore.Hash);
        await m.FlushAsync();
        Assert.Null(m.LastPersistError);
        await m.DisposeAsync();
        Assert.Null(m.LastPersistError);

        var m2 = NewManager();
        var failedAfter = m2.Get(failed)!;
        Assert.Equal(DownloadState.Failed, failedAfter.State);
        Assert.Equal(before.ErrorCode, failedAfter.ErrorCode);
        Assert.Equal(before.ErrorMessage, failedAfter.ErrorMessage);
        Assert.Equal(before.FinishedAt, failedAfter.FinishedAt);
        var okAfter = m2.Get(ok)!;
        Assert.Equal(DownloadState.Completed, okAfter.State);
        Assert.Equal(completedBefore.Hash, okAfter.Hash);
        Assert.Equal(completedBefore.FinishedAt, okAfter.FinishedAt);
        Assert.Equal(completedBefore.FinalPath, okAfter.FinalPath);
        Assert.True(m2.Retry(failed)); // Failed → Queued
        await m2.FlushAsync();
        Assert.Null(m2.LastPersistError);
    }

    [Fact]
    public async Task Cancel_stops_item_and_keeps_files()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(8L * 1024 * 1024, 2 * 1024 * 1024));
        var m = NewManager();
        var id = m.Add(AddReq(server, Folder("cn"), 2)).Id;
        m.Start();
        await WaitDownloadedAsync(m, id);
        Assert.True(await m.CancelAsync(id));
        Assert.Equal(DownloadState.Cancelled, m.Get(id)!.State);
        Assert.NotNull(m.Get(id)!.FinishedAt);
        Assert.False(m.Resume(id));
        Assert.False(await m.CancelAsync(id));
    }

    [Fact]
    public async Task Events_are_raised_outside_the_manager_lock_and_in_order()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(2L * 1024 * 1024, 4 * 1024 * 1024));
        var m = NewManager();
        var states = new List<DownloadState>();
        var deadlock = false;
        m.ItemChanged += item =>
        {
            // Kilit tutuluyorsa başka iş parçacığından erişim asılır.
            if (!Task.Run(() => m.Items.Count).Wait(TimeSpan.FromSeconds(5)))
            {
                deadlock = true;
            }

            lock (states)
            {
                states.Add(item.State);
            }
        };
        var progressSeen = 0;
        m.ItemProgress += _ => Interlocked.Increment(ref progressSeen);
        var id = m.Add(AddReq(server, Folder("ev"), 1)).Id;
        m.Start();
        await AssertCompletedWithHashAsync(m, id, server);
        Assert.False(deadlock);
        Assert.True(Volatile.Read(ref progressSeen) > 0);
        await WaitUntilAsync(() => { lock (states) { return states[^1] == DownloadState.Completed; } }, what: "son olay");
        lock (states)
        {
            Assert.Equal(DownloadState.Queued, states[0]);
            Assert.True(states.IndexOf(DownloadState.Starting) < states.IndexOf(DownloadState.Downloading));
        }
    }

    // ---- gizlilik ----

    private sealed class ReversingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plain) => [.. plain.Select(static b => (byte)(b ^ 0x5A)).Reverse()];

        public byte[] Unprotect(byte[] protectedData) => [.. protectedData.Reverse().Select(static b => (byte)(b ^ 0x5A))];
    }

    private sealed class FailingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plain) => plain;

        public byte[] Unprotect(byte[] protectedData) => throw new CryptographicException("başka kullanıcı");
    }

    private const string SecretAuth = "Bearer TOPSECRETTOKEN-0xA1";
    private const string SecretCookie = "session=COOKIESECRET-0xB2";

    private static AddDownloadRequest SecretReq(MockDownloadServer server, string folder, bool start = false)
    {
        return new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = folder,
            Connections = 2,
            HttpVersion = HttpVersionPreference.Http11,
            Headers = [new("Authorization", SecretAuth), new("X-Api-Key", "APIKEY-0xE5")],
            Cookie = SecretCookie,
            Proxy = ProxySettings.None,
            StartImmediately = start,
        };
    }

    private void AssertNoPlaintextSecrets()
    {
        var text = File.ReadAllText(QueueFile);
        foreach (var secret in new[] { SecretAuth, "TOPSECRETTOKEN", SecretCookie, "COOKIESECRET", "APIKEY-0xE5", "Bearer" })
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }

    public static TheoryData<string> ProtectorKinds => OperatingSystem.IsWindows()
        ? new TheoryData<string> { "fake", "dpapi" }
        : new TheoryData<string> { "fake" };

    private static ISecretProtector MakeProtector(string kind) =>
        kind == "dpapi" ? SecretProtector.CreateDefault()! : new ReversingProtector();

    [Theory]
    [MemberData(nameof(ProtectorKinds))]
    public async Task Queue_file_has_no_plaintext_secrets_and_secrets_survive_restart(string kind)
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var m = NewManager(protector: MakeProtector(kind));
        var item = m.Add(SecretReq(server, Folder("sec")));
        Assert.Equal(server.FileUri, item.Url); // URL'de kullanıcı bilgisi yok
        await m.FlushAsync();
        AssertNoPlaintextSecrets();
        await m.DisposeAsync();
        AssertNoPlaintextSecrets();

        var m2 = NewManager(protector: MakeProtector(kind));
        Assert.False(m2.Get(item.Id)!.CredentialsRequired);
        m2.Start();
        Assert.True(m2.Resume(item.Id));
        await AssertCompletedWithHashAsync(m2, item.Id, server);
        var gets = server.Requests.Where(r => r.Method == "GET").ToList();
        Assert.NotEmpty(gets);
        Assert.All(gets, r =>
        {
            Assert.Equal(SecretAuth, r.Headers["Authorization"].Single());
            Assert.Equal(SecretCookie, r.Headers["Cookie"].Single());
        });
        await m2.FlushAsync();
        AssertNoPlaintextSecrets();
        Assert.DoesNotContain(Directory.GetFiles(Folder("sec")), f => File.ReadAllText(f).Contains("TOPSECRETTOKEN", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Secrets_not_saved_without_protector_and_item_needs_credentials_after_restart()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var m = NewManager(noProtector: true);
        var item = m.Add(SecretReq(server, Folder("np")));
        await m.DisposeAsync();
        AssertNoPlaintextSecrets();

        var m2 = NewManager(noProtector: true);
        Assert.True(m2.Get(item.Id)!.CredentialsRequired);
        Assert.False(m2.Resume(item.Id));
        Assert.False(m2.Retry(item.Id));
        Assert.True(m2.SetCredentials(item.Id, [new("Authorization", "Bearer NEW")], null, ProxySettings.None));
        Assert.False(m2.Get(item.Id)!.CredentialsRequired);
        m2.Start();
        Assert.True(m2.Resume(item.Id));
        await AssertCompletedWithHashAsync(m2, item.Id, server);
        Assert.All(server.Requests.Where(r => r.Method == "GET"), r => Assert.Equal("Bearer NEW", r.Headers["Authorization"].Single()));
    }

    [Fact]
    public async Task Undecryptable_secrets_mark_item_as_credentials_required()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var m = NewManager(protector: new ReversingProtector());
        var item = m.Add(SecretReq(server, Folder("uc")));
        await m.DisposeAsync();

        var m2 = NewManager(protector: new FailingProtector());
        Assert.True(m2.Get(item.Id)!.CredentialsRequired);
        Assert.Equal(DownloadState.Paused, m2.Get(item.Id)!.State);
        Assert.False(m2.Resume(item.Id));
    }

    [Fact]
    public async Task Queued_item_with_lost_credentials_does_not_start()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(512 * 1024, 4 * 1024 * 1024));
        var m = NewManager(noProtector: true);
        var item = m.Add(SecretReq(server, Folder("ql"), start: true));
        await m.DisposeAsync();
        var m2 = NewManager(noProtector: true);
        m2.Start();
        await Task.Delay(200);
        Assert.Equal(DownloadState.Paused, m2.Get(item.Id)!.State);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public void Dpapi_round_trip_on_windows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(SecretProtector.CreateDefault());
            return;
        }

        var protector = SecretProtector.CreateDefault()!;
        var plain = System.Text.Encoding.UTF8.GetBytes("Authorization: Bearer 123 çğ");
        var protectedBytes = protector.Protect(plain);
        Assert.NotEqual(plain, protectedBytes);
        Assert.DoesNotContain("Bearer", System.Text.Encoding.UTF8.GetString(protectedBytes), StringComparison.Ordinal);
        Assert.Equal(plain, protector.Unprotect(protectedBytes));

        protectedBytes[^1] ^= 0xFF; // kurcalanmış veri çözülemez
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(protectedBytes));
    }

    [Fact]
    public void Invalid_arguments_are_rejected()
    {
        var m = NewManager();
        Assert.Throws<ArgumentException>(() => m.Add(new AddDownloadRequest { Uri = new Uri("ftp://x/y"), TargetFolder = _dir }));
        Assert.Throws<ArgumentOutOfRangeException>(() => m.SetGlobalSpeedLimit(0));
        Assert.False(m.Resume(Guid.NewGuid()));
        Assert.False(m.Retry(Guid.NewGuid()));
        Assert.False(m.Move(Guid.NewGuid(), 0));
    }

    // ---- Faz 9: kullanıcı dosya adı ----

    [Fact]
    public async Task Requested_file_name_is_used_and_restored_from_queue_file()
    {
        await using var server = await MockDownloadServer.StartAsync(Throttled(2L * 1024 * 1024, 8 * 1024 * 1024));
        var folder = Folder("named");
        var m = NewManager();
        var req = AddReq(server, folder, start: false);
        var item = m.Add(new AddDownloadRequest
        {
            Uri = req.Uri,
            TargetFolder = req.TargetFolder,
            Connections = 1,
            HttpVersion = HttpVersionPreference.Http11,
            StartImmediately = false,
            FileName = "benim ad?.bin",
        });
        Assert.Equal("benim ad_.bin", item.FileName);
        await m.FlushAsync();
        await m.DisposeAsync();

        var m2 = NewManager();
        Assert.Equal("benim ad_.bin", m2.Get(item.Id)!.FileName);
        m2.Start();
        Assert.True(m2.Resume(item.Id));
        await AssertCompletedWithHashAsync(m2, item.Id, server);
        Assert.Equal(Path.Combine(m2.Get(item.Id)!.TargetFolder, "benim ad_.bin"), m2.Get(item.Id)!.FinalPath);
        Assert.Equal(["benim ad_.bin"], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("../evil.bin")]
    [InlineData("a\\b.bin")]
    [InlineData("sub/x.bin")]
    public void Bad_file_names_are_rejected(string name)
    {
        var m = NewManager();
        Assert.Throws<ArgumentException>(() => m.Add(new AddDownloadRequest
        {
            Uri = new Uri("http://127.0.0.1:1/f"),
            TargetFolder = Folder("bad"),
            FileName = name,
            StartImmediately = false,
        }));
    }

    [Fact]
    public void File_name_equal_to_existing_subfolder_is_rejected()
    {
        var folder = Folder("subdir");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        var m = NewManager();
        Assert.Throws<ArgumentException>(() => m.Add(new AddDownloadRequest
        {
            Uri = new Uri("http://127.0.0.1:1/f"),
            TargetFolder = folder,
            FileName = "sub",
            StartImmediately = false,
        }));
    }

    [Fact]
    public void Reserved_file_name_is_sanitized_on_add()
    {
        var m = NewManager();
        var item = m.Add(new AddDownloadRequest
        {
            Uri = new Uri("http://127.0.0.1:1/f"),
            TargetFolder = Folder("reserved"),
            FileName = "CON.txt",
            StartImmediately = false,
        });
        Assert.Equal("_CON.txt", item.FileName);
    }

    [Theory]
    [InlineData("..\\..\\x", "x")]
    [InlineData("CON", "_CON")]
    [InlineData("a.", "a")]
    public void Corrupt_queue_file_names_are_sanitized_on_load(string stored, string expected)
    {
        var folder = Folder("restore");
        var id = Guid.Parse(WriteQueueWithItems(folder, null, "Paused", 1));
        var json = File.ReadAllText(QueueFile).Replace(
            "\"State\"", "\"FileName\":" + System.Text.Json.JsonSerializer.Serialize(stored) + ",\"State\"", StringComparison.Ordinal);
        File.WriteAllText(QueueFile, json);
        var m = NewManager();
        var name = m.Get(id)!.FileName;
        Assert.Equal(expected, name);
        Assert.Equal(Path.GetFullPath(folder), Path.GetDirectoryName(Path.GetFullPath(Path.Combine(folder, name!))));
    }
}
