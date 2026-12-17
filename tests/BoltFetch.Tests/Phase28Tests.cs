using BoltFetch.Throttling;
using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Telemetry;
using Microsoft.Extensions.Time.Testing;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 28.3 (ConnectTimeout seçeneği) ve 28.4 (indirme sürerken bekleme durumu yazısı).</summary>
[Collection("Queue")]
public sealed class Phase28Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase28-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public Phase28Tests() => Directory.CreateDirectory(_dir);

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

    private string Out(string name = "out.bin") => Path.Combine(_dir, name);

    private static DownloadEngineOptions Opts(
        TimeSpan? stall = null, int maxRetries = 5, TimeSpan? connectTimeout = null, Action<System.Net.Http.SocketsHttpHandler>? configure = null, IDownloadTrace? trace = null, TimeSpan? recovery = null, TimeSpan? probeTimeout = null, int probeAttempts = 1) => new()
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(40),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
        StallTimeout = stall ?? TimeSpan.FromMilliseconds(300),
        MaxRetries = maxRetries,
        ProbeMaxAttempts = probeAttempts,
        ProbeTimeout = probeTimeout ?? TimeSpan.FromSeconds(30),
        ProbeRetryDelays = [TimeSpan.FromMilliseconds(20)],
        ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(10),
        ConfigureHandler = configure,
        Trace = trace,
        RateLimitRecoveryInterval = recovery ?? TimeSpan.FromSeconds(30),
    };

    private DownloadRequest Req(MockDownloadServer server, int connections = 1, string output = "out.bin") => new()
    {
        Uri = server.FileUri,
        Connections = connections,
        OutputPath = Out(output),
        HttpVersion = HttpVersionPreference.Http11,
    };

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    // ---- 28.3 ----

    [Fact]
    public void ConnectTimeout_defaults_to_10_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(10), new DownloadEngineOptions().ConnectTimeout);
    }

    [Fact]
    public async Task ConnectTimeout_option_bounds_the_wait_on_a_dropping_endpoint()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var port = server.BaseUri.Port;
        // IP düşüren sunucu: TCP bağlantısı hiç kurulmaz (SYN yanıtsız). ConnectCallback iptale kadar bekler; ConnectTimeout iptal eder.
        var engine = new DownloadEngine(Opts(connectTimeout: TimeSpan.FromMilliseconds(300), configure: handler =>
            handler.ConnectCallback = async (ctx, ct) =>
            {
                if (ctx.DnsEndPoint.Port == port)
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }

                throw new InvalidOperationException("beklenmeyen uç");
            }));

        var sw = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<Exception>(() => engine.DownloadAsync(Req(server)).WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(8), $"ConnectTimeout uygulanmadı: {sw.Elapsed.TotalSeconds:0.0} sn");
    }

    [Fact]
    public async Task ConnectTimeout_does_not_limit_waiting_for_a_response_on_a_connected_server()
    {
        // Bağlantı kurulur; yanıt başlığı ConnectTimeout'tan uzun gecikse de indirme tamamlanır (yanıt bekleme StallTimeout ile ayrı).
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 512 * 1024, ContentGetHeadersGate = Task.Delay(600),
        });
        var engine = new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(10), connectTimeout: TimeSpan.FromMilliseconds(200)));

        var result = await engine.DownloadAsync(Req(server)).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
    }

    // ---- 28.2 (host belleği) ----

    private sealed class CaptureTrace : IDownloadTrace
    {
        public List<(string Ev, int? Limit)> Events { get; } = [];

        public void Write(string ev, int worker, int segment, int attempt, params ReadOnlySpan<TraceField> fields)
        {
            int? limit = null;
            foreach (var f in fields)
            {
                if (f.Name == "limit" && f.Value is int i)
                {
                    limit = i;
                }
            }

            lock (Events)
            {
                Events.Add((ev, limit));
            }
        }
    }

    [Fact]
    public void HostMemory_remembers_limit_and_deadline_per_host_and_forgets_after_ttl()
    {
        var time = new FakeTimeProvider();
        var memory = new HostMemory(new DownloadEngineOptions { TimeProvider = time, HostMemoryTtl = TimeSpan.FromMinutes(10) });
        var host = new Uri("https://example.com/a.bin");

        Assert.Null(memory.Lookup(host)); // 429 görülmeyen host etkilenmez

        memory.RecordRateLimit(host, limit: 2, wait: TimeSpan.FromSeconds(10), retryAfter: TimeSpan.FromSeconds(10));
        time.Advance(TimeSpan.FromSeconds(4));
        var learned = memory.Lookup(new Uri("https://example.com/b.bin"))!.Value; // aynı host, başka yol
        Assert.Equal(2, learned.Limit);
        Assert.InRange(learned.Remaining.TotalSeconds, 5.9, 6.1);
        Assert.Equal(TimeSpan.FromSeconds(10), learned.RetryAfter);

        Assert.Null(memory.Lookup(new Uri("https://example.com:8443/a.bin"))); // port farklı
        Assert.Null(memory.Lookup(new Uri("http://example.com/a.bin"))); // şema farklı
        Assert.Null(memory.Lookup(new Uri("https://other.example.com/a.bin")));

        Assert.True(memory.RecordLimit(host, 3, memory.Lookup(host)!.Value.Version)); // geri kazanım sınırı artırdı
        Assert.Equal(3, memory.Lookup(host)!.Value.Limit);

        time.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal(TimeSpan.Zero, memory.Lookup(host)!.Value.Remaining); // kapanış doldu, sınır hâlâ hatırlanıyor

        time.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(memory.Lookup(host)); // 10 dk 429 yok: unutuldu
    }

    [Fact]
    public void HostMemory_ttl_is_measured_from_the_last_429()
    {
        var time = new FakeTimeProvider();
        var memory = new HostMemory(new DownloadEngineOptions { TimeProvider = time, HostMemoryTtl = TimeSpan.FromMinutes(10) });
        var host = new Uri("https://example.com/a.bin");
        memory.RecordRateLimit(host, 2, TimeSpan.FromSeconds(1), null);
        time.Advance(TimeSpan.FromMinutes(9));
        memory.RecordRateLimit(host, 1, TimeSpan.FromSeconds(1), null);
        time.Advance(TimeSpan.FromMinutes(9));

        Assert.Equal(1, memory.Lookup(host)!.Value.Limit);
    }

    [Fact]
    public async Task Next_run_on_a_rate_limited_host_starts_at_the_learned_limit_and_gets_no_429()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 8L * 1024 * 1024, BytesPerSecond = 4 * 1024 * 1024, MaxConcurrentRequests = 3,
        });
        var trace = new CaptureTrace();
        var engine = new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(15), trace: trace, recovery: TimeSpan.FromMinutes(10)));

        var first = await engine.DownloadAsync(Req(server, connections: 8)).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(first.RateLimitCount > 0, "ilk çalıştırma 429 almalı");
        Assert.DoesNotContain(trace.Events, static e => e.Ev == "host_memory"); // ilk çalıştırmada öğrenilmiş bilgi yok

        var second = await engine.DownloadAsync(Req(server, connections: 8, output: "second.bin")).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(second.FilePath));
        Assert.True(second.RateLimitCount < first.RateLimitCount, $"429 azalmadı: {first.RateLimitCount} -> {second.RateLimitCount}"); // öğrenilmiş sınırla başladı: ilk dalga patlamaz
        var seeded = Assert.Single(trace.Events, static e => e.Ev == "host_memory");
        Assert.InRange(seeded.Limit!.Value, 1, 7); // 8 bağlantı istenmişti; öğrenilen sınır daha düşük
    }

    [Fact]
    public async Task First_request_of_a_new_run_waits_for_the_remembered_retry_after_deadline()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 512 * 1024 });
        var engine = new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(15)));
        engine.Hosts.RecordRateLimit(server.FileUri, limit: 1, wait: TimeSpan.FromSeconds(2), retryAfter: TimeSpan.FromSeconds(2));

        var sw = Stopwatch.StartNew();
        var result = await engine.DownloadAsync(Req(server, connections: 4)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(1700), $"Kapı beklemedi: {sw.Elapsed.TotalMilliseconds:0} ms");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        Assert.Equal(0, result.RateLimitCount);
    }

    [Fact]
    public async Task Host_without_429_is_unaffected_by_the_memory()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 4L * 1024 * 1024 });
        var trace = new CaptureTrace();
        var engine = new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(15), trace: trace));

        await engine.DownloadAsync(Req(server, connections: 4)).WaitAsync(TimeSpan.FromSeconds(60));
        var second = await engine.DownloadAsync(Req(server, connections: 4, output: "second.bin")).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.DoesNotContain(trace.Events, static e => e.Ev == "host_memory");
        Assert.Equal(0, second.ConcurrencyReductions);
    }

    // ---- 28.4 (motor) ----

    private static List<string?> Record(DownloadControl control)
    {
        var notes = new List<string?>();
        control.WaitStatus += text =>
        {
            lock (notes)
            {
                notes.Add(text);
            }
        };
        return notes;
    }

    [Fact]
    public async Task WaitStatus_reports_all_stalled_retry_then_clears_when_bytes_flow()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, StallAnyRange = true, StallCount = 1, StallFor = TimeSpan.FromSeconds(60),
        });
        var control = new DownloadControl();
        var notes = Record(control);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server), control: control).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        lock (notes)
        {
            Assert.Equal("Sunucuya ulaşılamıyor, yeniden deneniyor (1/5)", notes[0]);
            Assert.Null(notes[^1]); // bayt gelince temizlendi
            Assert.Equal(2, notes.Count); // yalnız değişimde olay: not + temizleme
        }
    }

    [Fact]
    public async Task WaitStatus_is_silent_while_another_connection_is_still_receiving()
    {
        // İki bağlantı: biri durur, öteki (1 MB/sn) akmaya devam eder. Durana yeniden deneme sırasında "hepsi durdu" notu gösterilmez.
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 3L * 1024 * 1024, BytesPerSecond = 1_000_000, StallAnyRange = true, StallCount = 1, StallFor = TimeSpan.FromSeconds(60),
        });
        var control = new DownloadControl();
        var notes = Record(control);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, connections: 2), control: control).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        lock (notes)
        {
            Assert.DoesNotContain(notes, static n => n is not null);
        }
    }

    [Fact]
    public async Task WaitStatus_reports_server_busy_while_the_429_gate_waits_then_clears()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, TooManyRequestsAfter = 0, TooManyRequestsCount = 1, RetryAfter = "1",
        });
        var control = new DownloadControl();
        var notes = Record(control);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server), control: control).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        lock (notes)
        {
            Assert.Equal("Sunucu meşgul, 1 sn sonra yeniden denenecek", notes[0]);
            Assert.Null(notes[^1]);
        }
    }

    // ---- 28.4 (yönetici + gösterim) ----

    private DownloadManager NewManager(int maxRetries = 5, TimeSpan? connectTimeout = null, Action<System.Net.Http.SocketsHttpHandler>? configure = null)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = Path.Combine(_dir, "state", "queue.json"),
            EngineOptionsFactory = bucket => new DownloadEngineOptions
            {
                MinSplitBytes = 64 * 1024,
                ConnectionCostFactor = 0,
                RetryBaseDelay = TimeSpan.FromMilliseconds(10),
                ProgressInterval = TimeSpan.FromMilliseconds(40),
                SnapshotInterval = TimeSpan.FromMilliseconds(100),
                StallTimeout = TimeSpan.FromMilliseconds(300),
                MaxRetries = maxRetries,
                SharedBucket = bucket,
                ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(10),
                ConfigureHandler = configure,
                ProbeRetryDelays = [TimeSpan.FromMilliseconds(20)],
            },
        });
        manager.Start();
        _managers.Add(manager);
        return manager;
    }

    private AddDownloadRequest AddReq(MockDownloadServer server) => new()
    {
        Uri = server.FileUri,
        TargetFolder = Path.Combine(_dir, "dl"),
        FileName = "out.bin",
        Connections = 1,
        HttpVersion = HttpVersionPreference.Http11,
        StartImmediately = true,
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

    [Fact]
    public async Task Manager_shows_note_while_downloading_stalled_and_clears_it_on_completion()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, StallAnyRange = true, StallCount = 1, StallFor = TimeSpan.FromSeconds(60),
        });
        var manager = NewManager();
        var sawNote = false;
        manager.ItemChanged += item =>
        {
            if (item.State == DownloadState.Downloading && item.StatusNote is { } note)
            {
                sawNote |= note == Formatting.State(item); // Downloading'de not görünür
            }
        };

        var id = manager.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Completed, "tamamlanma");

        Assert.True(sawNote, "Durma sırasında not görünmedi");
        var done = manager.Get(id)!;
        Assert.Null(done.StatusNote);
        Assert.Equal("Tamamlandı", Formatting.State(done));
    }

    [Fact]
    public async Task Manager_clears_note_on_pause()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, StallAnyRange = true, StallCount = 1000, StallFor = TimeSpan.FromSeconds(60),
        });
        var manager = NewManager(maxRetries: 1000);
        var id = manager.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading, StatusNote: not null }, "bekleme notu");

        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(id));

        var paused = manager.Get(id)!;
        Assert.Equal(DownloadState.Paused, paused.State);
        Assert.Null(paused.StatusNote);
        Assert.Equal("Duraklatıldı", Formatting.State(paused));
    }

    [Fact]
    public async Task Manager_clears_note_on_failure()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, StallAnyRange = true, StallCount = 1000, StallFor = TimeSpan.FromSeconds(60),
        });
        var manager = NewManager(maxRetries: 2);
        var id = manager.Add(AddReq(server)).Id;

        await WaitUntilAsync(() => manager.Get(id)?.State == DownloadState.Failed, "Failed durumu");

        var failed = manager.Get(id)!;
        Assert.Equal(BoltFetchErrorCode.AllStalled, failed.ErrorCode);
        Assert.Null(failed.StatusNote);
        Assert.Equal("Hata", Formatting.State(failed));
    }

    [Fact]
    public void Formatting_shows_status_note_when_downloading_and_falls_back_without_it()
    {
        DownloadItem Item(string? note) => new()
        {
            Id = Guid.NewGuid(), Url = new Uri("https://example.com/f"), TargetFolder = ".", State = DownloadState.Downloading, StatusNote = note,
        };

        Assert.Equal("Sunucu meşgul, 5 sn sonra yeniden denenecek", Formatting.State(Item("Sunucu meşgul, 5 sn sonra yeniden denenecek")));
        Assert.Equal("İndiriliyor", Formatting.State(Item(null)));
    }

    // ---- 28.5 (tek onay penceresi) ----

    [Fact]
    public void SingleDialogSlot_cancels_the_open_dialog_when_a_new_one_enters()
    {
        var slot = new BoltFetch.Desktop.Services.SingleDialogSlot();
        var cancelledFirst = 0;
        var cancelledSecond = 0;

        var first = slot.Enter(() => cancelledFirst++);
        Assert.True(slot.IsOpen);
        Assert.Equal(0, cancelledFirst);

        var second = slot.Enter(() => cancelledSecond++); // ikinci istek: ilki İptal'e basılmış gibi kapanır
        Assert.Equal(1, cancelledFirst);
        Assert.Equal(0, cancelledSecond);
        Assert.True(slot.IsOpen); // ekranda hep tek pencere: ikincisi

        first.Dispose(); // eski pencerenin ShowDialog'u dönünce yuvayı bozmamalı
        Assert.True(slot.IsOpen);
        var third = slot.Enter(() => { });
        Assert.Equal(1, cancelledSecond);
        Assert.Equal(1, cancelledFirst); // bırakılmış pencere bir daha iptal edilmez

        second.Dispose();
        third.Dispose();
        Assert.False(slot.IsOpen);
    }

    // ---- 28.6 (Geçmiş) ----

    [Fact]
    public async Task Completed_items_from_a_previous_session_are_archived_and_others_stay()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var first = NewManager();
        var doneId = first.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => first.Get(doneId)?.State == DownloadState.Completed, "tamamlanma");
        Assert.False(first.Get(doneId)!.Archived); // aynı oturumda biten ana listede kalır
        var pausedId = first.Add(new AddDownloadRequest
        {
            Uri = server.FileUri, TargetFolder = Path.Combine(_dir, "dl"), FileName = "paused.bin", Connections = 1,
            HttpVersion = HttpVersionPreference.Http11, StartImmediately = false,
        }).Id;
        await first.DisposeAsync();

        var second = NewManager();

        var done = second.Get(doneId)!;
        Assert.Equal(DownloadState.Completed, done.State);
        Assert.True(done.Archived);
        Assert.False(second.Get(pausedId)!.Archived);
        Assert.Equal(done.Id, second.FindCompletedWithFile(done.Url, done.TargetFolder)?.Id); // Faz 25 yinelenen denetimi arşivi görür

        // Arşiv kalıcıdır: bir sonraki oturumda da arşivde.
        await second.DisposeAsync();
        var third = NewManager();
        Assert.True(third.Get(doneId)!.Archived);
    }

    [Fact]
    public async Task Old_queue_file_without_archived_field_loads_and_completed_item_is_archived()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var first = NewManager();
        var id = first.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => first.Get(id)?.State == DownloadState.Completed, "tamamlanma");
        await first.DisposeAsync();
        var queuePath = Path.Combine(_dir, "state", "queue.json");
        var text = File.ReadAllText(queuePath);
        Assert.Contains("\"Archived\"", text);
        File.WriteAllText(queuePath, System.Text.RegularExpressions.Regex.Replace(text, "\\s*\"Archived\": (true|false),", string.Empty)); // eski biçim
        Assert.DoesNotContain("\"Archived\"", File.ReadAllText(queuePath));

        var second = NewManager();

        Assert.True(second.Get(id)!.Archived);
        Assert.Equal(DownloadState.Completed, second.Get(id)!.State);
    }

    [Fact]
    public async Task Archived_item_can_be_removed_from_history_and_deleted_with_its_file()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var first = NewManager();
        var keepId = first.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => first.Get(keepId)?.State == DownloadState.Completed, "tamamlanma 1");
        var deleteReq = AddReq(server);
        var deleteId = first.Add(new AddDownloadRequest
        {
            Uri = deleteReq.Uri, TargetFolder = deleteReq.TargetFolder, FileName = "second.bin", Connections = 1,
            HttpVersion = HttpVersionPreference.Http11, StartImmediately = true,
        }).Id;
        await WaitUntilAsync(() => first.Get(deleteId)?.State == DownloadState.Completed, "tamamlanma 2");
        await first.DisposeAsync();

        var second = NewManager();
        var keep = second.Get(keepId)!;
        var del = second.Get(deleteId)!;
        Assert.True(keep.Archived && del.Archived);

        Assert.True(await second.RemoveAsync(keepId, deleteFiles: false)); // Geçmişten kaldır: dosya kalır
        Assert.Null(second.Get(keepId));
        Assert.True(File.Exists(keep.FinalPath!));

        var result = await second.RemoveWithResultAsync(deleteId, deleteFiles: true); // Dosyayla birlikte sil
        Assert.True(result.Removed);
        Assert.False(File.Exists(del.FinalPath!));
    }

    [Fact]
    public void History_row_shows_finish_date_and_file_folder()
    {
        var item = new DownloadItem
        {
            Id = Guid.NewGuid(), Url = new Uri("https://example.com/f.bin"), TargetFolder = @"C:\Hedef", State = DownloadState.Completed,
            FinalPath = @"C:\Hedef\Alt\f.bin", FinishedAt = new DateTimeOffset(2026, 12, 1, 10, 30, 0, TimeSpan.Zero), Archived = true,
        };

        var row = new BoltFetch.Desktop.ViewModels.DownloadItemViewModel(item);

        Assert.Equal(@"C:\Hedef\Alt", row.FolderText);
        Assert.Contains("2026", row.FinishedText, StringComparison.Ordinal);
        Assert.Equal(item.FinishedAt, row.FinishedSortKey);
    }

    // ---- REVİZE 1 ----

    private static string RepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }

    [Fact]
    public void R1_history_host_has_no_local_visibility_that_would_override_the_style_trigger()
    {
        var xaml = File.ReadAllText(RepoFile(Path.Combine("src", "BoltFetch.Desktop", "MainWindow.xaml")));
        var tag = System.Text.RegularExpressions.Regex.Match(xaml, "<Grid x:Name=\"HistoryHost\"[^>]*>").Value;
        Assert.NotEmpty(tag);
        Assert.DoesNotContain("Visibility", tag, StringComparison.Ordinal); // yerel değer stil tetikleyicisini ezerdi
        Assert.Contains("DataTrigger Binding=\"{Binding ShowHistory}\" Value=\"True\"", xaml, StringComparison.Ordinal);
    }

    private sealed record Req2(string Name, bool Confirm);

    [Fact]
    public void R1_superseding_queue_keeps_only_the_last_confirm_and_other_requests_in_order()
    {
        var queue = new BoltFetch.Desktop.Services.SupersedingQueue<Req2>(static r => r.Confirm);

        Assert.Equal(0, queue.Enqueue(new Req2("add", false)));
        Assert.Equal(0, queue.Enqueue(new Req2("c1", true)));
        Assert.Equal(1, queue.Enqueue(new Req2("c2", true))); // c1 iptal sayılır
        Assert.Equal(0, queue.Enqueue(new Req2("add2", false)));
        Assert.Equal(1, queue.Enqueue(new Req2("c3", true))); // c2 iptal sayılır

        Assert.Equal(3, queue.Count);
        Assert.Equal("add", queue.Dequeue().Name);
        Assert.Equal("add2", queue.Dequeue().Name);
        Assert.Equal("c3", queue.Dequeue().Name);
    }

    [Fact]
    public void R1_slot_cancel_current_cancels_the_open_dialog_without_freeing_the_slot()
    {
        var slot = new BoltFetch.Desktop.Services.SingleDialogSlot();
        Assert.False(slot.CancelCurrent());
        var cancelled = 0;
        using var open = slot.Enter(() => cancelled++);

        Assert.True(slot.CancelCurrent());

        Assert.Equal(1, cancelled);
        Assert.True(slot.IsOpen); // pencere kapanıp bırakılana dek dolu
    }

    [Fact]
    public async Task R1_recovery_opens_more_workers_when_run_started_at_the_learned_limit()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 6L * 1024 * 1024, BytesPerSecond = 1_000_000 });
        var engine = new DownloadEngine(Opts(stall: TimeSpan.FromSeconds(15), recovery: TimeSpan.FromMilliseconds(300)));
        engine.Hosts.RecordRateLimit(server.FileUri, limit: 1, wait: TimeSpan.Zero, retryAfter: null);

        var result = await engine.DownloadAsync(Req(server, connections: 4)).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        Assert.True(server.PeakConcurrentServed >= 3, $"Sınır arttı ama worker açılmadı: tepe eşzamanlılık {server.PeakConcurrentServed}");
        Assert.True(result.ConnectionsUsed >= 3);
    }

    [Fact]
    public async Task R1_remembered_retry_after_does_not_eat_the_probe_attempt_timeout()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var engine = new DownloadEngine(Opts(probeTimeout: TimeSpan.FromMilliseconds(500)));
        engine.Hosts.RecordRateLimit(server.FileUri, limit: null, wait: TimeSpan.FromSeconds(2), retryAfter: TimeSpan.FromSeconds(2));
        var control = new DownloadControl();
        var notes = new List<ProbeStatusInfo>();
        control.ProbeStatus += notes.Add;

        var sw = Stopwatch.StartNew();
        var result = await engine.DownloadAsync(Req(server), control: control).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(sw.Elapsed >= TimeSpan.FromMilliseconds(1700), $"Kapı beklemedi: {sw.Elapsed.TotalMilliseconds:0} ms");
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(result.FilePath));
        Assert.Contains(notes, static n => n.Kind == ProbeStatusKind.Waiting && n.ServerBusy && n.Text.StartsWith("Sunucu meşgul", StringComparison.Ordinal));
    }

    [Fact]
    public async Task R1_probe_429_is_written_to_host_memory()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 256 * 1024, HeadRateLimitCount = 1, RetryAfter = "1",
        });
        var engine = new DownloadEngine(Opts(probeAttempts: 3));
        Assert.Null(engine.Hosts.Lookup(server.FileUri));

        await engine.DownloadAsync(Req(server)).WaitAsync(TimeSpan.FromSeconds(30));

        var learned = engine.Hosts.Lookup(server.FileUri);
        Assert.NotNull(learned); // ilk probe'daki 429 kaydedildi (oturum yokken sınır bilinmez: korunur)
        Assert.Equal(TimeSpan.FromSeconds(1), learned!.Value.RetryAfter);
    }

    [Fact]
    public void R1_wait_status_busy_note_appears_when_streams_end_and_stale_unreachable_note_is_not_rewritten()
    {
        var notes = new List<string?>();
        var options = new DownloadEngineOptions { StallTimeout = TimeSpan.FromMilliseconds(1), RetryAfterGate = true };
        var session = new DownloadSession(
            new DownloadRequest { Uri = new Uri("http://127.0.0.1/f"), OutputPath = "x" }, options, null!, null!, null!, null!, null!, null!,
            null, true, null, false, 4, 4, null, notes.Add);
        var attempt = new AttemptState(new CancellationTokenSource(), 0);
        session.StartAwaitingHeaders(attempt);
        session.EndAwaitingHeaders(attempt, streaming: true); // bir gövde akıyor

        session.RequestGate.OnRateLimited(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        session.ReportServerBusy(TimeSpan.FromSeconds(5));
        Assert.Empty(notes); // başka gövde akarken not yok

        session.EndStreamingResponse(); // akış bitti, kapı hâlâ kapalı
        Assert.Equal("Sunucu meşgul, 5 sn sonra yeniden denenecek", Assert.Single(notes));

        session.NoteBytes(); // bayt geldi: temizlenir
        Assert.Null(notes[^1]);

        var count = notes.Count;
        session.ReportUnreachable(1, 5); // StallTimeout (1 ms) dolmadan bayt geldi sayılmaz...
        System.Threading.Thread.Sleep(20);
        session.NoteBytes();
        session.ClearWaitStatus();
        Assert.Null(notes[^1]);
        Assert.True(notes.Count >= count);
    }

    [Fact]
    public async Task R1_restore_archives_only_completed_even_if_other_states_carry_archived_true()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var first = NewManager();
        var pausedId = first.Add(new AddDownloadRequest
        {
            Uri = server.FileUri, TargetFolder = Path.Combine(_dir, "dl"), FileName = "paused.bin", Connections = 1,
            HttpVersion = HttpVersionPreference.Http11, StartImmediately = false,
        }).Id;
        await first.DisposeAsync();
        var queuePath = Path.Combine(_dir, "state", "queue.json");
        File.WriteAllText(queuePath, File.ReadAllText(queuePath).Replace("\"Archived\": false", "\"Archived\": true"));
        Assert.Contains("\"Archived\": true", File.ReadAllText(queuePath));

        var second = NewManager();

        Assert.False(second.Get(pausedId)!.Archived);
    }

    [Fact]
    public async Task R1_connect_timeout_after_download_started_ends_with_AllStalled_message_and_keeps_part()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 1024 * 1024, StallAnyRange = true, StallCount = 1000, StallFor = TimeSpan.FromSeconds(60),
        });
        var port = server.BaseUri.Port;
        var connects = 0;
        // Probe bağlantısı kurulur; sonra uç düşer: yeni bağlantılar SYN'e yanıt alamaz (iptale/ConnectTimeout'a kadar bekler).
        var engine = new DownloadEngine(Opts(
            stall: TimeSpan.FromMilliseconds(300), maxRetries: 2, connectTimeout: TimeSpan.FromMilliseconds(250),
            configure: handler => handler.ConnectCallback = async (ctx, ct) =>
            {
                if (ctx.DnsEndPoint.Port == port && Interlocked.Increment(ref connects) > 1)
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }

                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(ctx.DnsEndPoint, ct);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }));

        var sw = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => engine.DownloadAsync(Req(server)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.AllStalled, ex.Code);
        Assert.Contains("Sunucu yanıt vermeyi kesti", ex.Message, StringComparison.Ordinal);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"Çok uzun sürdü: {sw.Elapsed.TotalSeconds:0.0} sn");
        Assert.True(File.Exists(Out() + BoltFetch.Storage.ResumeJournal.MetaSuffix), "journal korunmalı");
    }

    // ---- REVİZE 2 ----

    [Fact]
    public async Task R2_probe_timeout_is_armed_only_after_each_requests_gate_wait_including_head_to_get()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024, HideAcceptRangesHeader = true });
        var options = new DownloadEngineOptions();
        var gate = new RequestGate(options);
        gate.OnRateLimited(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)); // kapı 1 sn kapalı, sonra 1 sn aralıklı
        var request = Req(server);
        using var invoker = new HttpMessageInvoker(ConnectionFactory.CreateHandler(request), disposeHandler: true);
        var probe = new HttpProbe(invoker) { Gate = gate };
        var arms = new List<TimeSpan>();
        var sw = Stopwatch.StartNew();
        var progress = new HttpProbe.ProbeProgress { ArmTimeout = () => arms.Add(sw.Elapsed) };

        var result = await probe.ProbeAsync(request, CancellationToken.None, "probe", progress);

        Assert.Equal(256 * 1024, result.TotalBytes);
        Assert.Equal(2, arms.Count); // HEAD ve Range GET: her istek için ayrı, kapı beklemesinden sonra
        Assert.True(arms[0] >= TimeSpan.FromMilliseconds(900), $"HEAD zaman aşımı kapıdan önce başladı: {arms[0].TotalMilliseconds:0} ms");
        Assert.True(arms[1] - arms[0] >= TimeSpan.FromMilliseconds(900), $"GET zaman aşımı aralık beklemesinden önce başladı: {(arms[1] - arms[0]).TotalMilliseconds:0} ms");
    }

    [Fact]
    public async Task R2_many_stalled_workers_with_dead_connects_end_with_AllStalled()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 2L * 1024 * 1024, StallAnyRange = true, StallCount = 1000, StallFor = TimeSpan.FromSeconds(60),
        });
        var port = server.BaseUri.Port;
        var connects = 0;
        var timedOut = 0;
        var engine = new DownloadEngine(Opts(
            stall: TimeSpan.FromMilliseconds(300), maxRetries: 2, connectTimeout: TimeSpan.FromMilliseconds(250),
            configure: handler => handler.ConnectCallback = async (ctx, ct) =>
            {
                if (ctx.DnsEndPoint.Port == port && Interlocked.Increment(ref connects) > 1)
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        Interlocked.Increment(ref timedOut); // ConnectTimeout (ya da iptal) dalına girildi
                        throw;
                    }
                }

                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(ctx.DnsEndPoint, ct);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }));

        var sw = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => engine.DownloadAsync(Req(server, connections: 4)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.AllStalled, ex.Code);
        Assert.Contains("Sunucu yanıt vermeyi kesti", ex.Message, StringComparison.Ordinal);
        Assert.True(Volatile.Read(ref timedOut) >= 2, $"Bağlantı kurma zaman aşımı dalına girilmedi: {timedOut}");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"Çok uzun sürdü: {sw.Elapsed.TotalSeconds:0.0} sn");
    }

    [Fact]
    public void R2_host_memory_recovery_does_not_overwrite_a_newer_429_record()
    {
        var memory = new HostMemory(new DownloadEngineOptions());
        var host = new Uri("https://example.com/f");
        var v1 = memory.RecordRateLimit(host, 2, TimeSpan.FromSeconds(1), null); // oturum A'nın kaydı
        var v2 = memory.RecordRateLimit(host, 1, TimeSpan.FromSeconds(1), null); // oturum B daha yeni 429

        Assert.False(memory.RecordLimit(host, 3, v1)); // A'nın geri kazanım artışı eskimiş sürümle: yazılmaz
        Assert.Equal(1, memory.Lookup(host)!.Value.Limit);
        Assert.True(memory.RecordLimit(host, 2, v2)); // güncel sürümü gören artırabilir
        Assert.Equal(2, memory.Lookup(host)!.Value.Limit);
        var v3 = memory.RecordRateLimit(host, 1, TimeSpan.FromSeconds(1), null); // azaltma her zaman yazılır
        Assert.Equal(1, memory.Lookup(host)!.Value.Limit);
        Assert.True(v3 > v2);
    }

    [Fact]
    public void R2_busy_note_is_not_published_when_the_gate_already_reopened()
    {
        var time = new FakeTimeProvider();
        var notes = new List<string?>();
        var options = new DownloadEngineOptions { TimeProvider = time };
        var session = new DownloadSession(
            new DownloadRequest { Uri = new Uri("http://127.0.0.1/f"), OutputPath = "x" }, options, null!, null!, null!, null!, null!, null!,
            null, true, null, false, 4, 4, null, notes.Add);
        var attempt = new AttemptState(new CancellationTokenSource(), 0);
        session.StartAwaitingHeaders(attempt);
        session.EndAwaitingHeaders(attempt, streaming: true);
        session.RequestGate.OnRateLimited(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

        time.Advance(TimeSpan.FromSeconds(10)); // akış sürerken kapı zaten açıldı
        session.EndStreamingResponse();

        Assert.Empty(notes); // süresi dolmuş "sunucu meşgul" yayınlanmaz
    }

    // ---- REVİZE 3 ----

    [Fact]
    public async Task R3_running_probe_timeout_is_disarmed_while_the_next_request_waits_at_the_gate()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024, HideAcceptRangesHeader = true });
        var options = new DownloadEngineOptions();
        var gate = new RequestGate(options);
        gate.OnRateLimited(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)); // kapı 1 sn kapalı, sonra HEAD ile GET arası 1 sn aralık
        var request = Req(server);
        using var invoker = new HttpMessageInvoker(ConnectionFactory.CreateHandler(request), disposeHandler: true);
        var probe = new HttpProbe(invoker) { Gate = gate };
        var budget = TimeSpan.FromMilliseconds(400); // kapı beklemelerinden (1 sn) kısa, gerçek zamanlayıcı
        using var timeoutCts = new CancellationTokenSource();
        var progress = new HttpProbe.ProbeProgress
        {
            ArmTimeout = () => timeoutCts.CancelAfter(budget),
            DisarmTimeout = () => timeoutCts.CancelAfter(Timeout.InfiniteTimeSpan),
        };

        var result = await probe.ProbeAsync(request, timeoutCts.Token, "probe", progress);

        Assert.Equal(256 * 1024, result.TotalBytes);
        Assert.False(timeoutCts.IsCancellationRequested);
    }

    [Fact]
    public async Task R3_bucket_wait_longer_than_stall_timeout_is_not_counted_as_no_progress()
    {
        var time = new FakeTimeProvider();
        var options = new DownloadEngineOptions { TimeProvider = time, StallTimeout = TimeSpan.FromSeconds(1) };
        var bucket = new SharedTokenBucket(1000, time);
        var session = new DownloadSession(
            new DownloadRequest { Uri = new Uri("http://127.0.0.1/f"), OutputPath = "x" }, options, null!, null!, null!, null!, bucket, null!,
            null, true, null, false, 4, 4, null, null);
        session.NoteBytes(); // bir okuma yapıldı
        Assert.False(session.NoRecentProgress());

        var consume = session.ConsumeAsync(20_000, CancellationToken.None).AsTask(); // ~16 sn kova beklemesi (StallTimeout'tan uzun)
        for (var i = 0; i < 40 && !consume.IsCompleted; i++)
        {
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(20);
            Assert.False(session.NoRecentProgress(), $"kova beklemesi durma sayıldı (adım {i})");
        }

        await consume.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(session.NoRecentProgress()); // bekleme bitti, zaman damgası yenilendi
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(session.NoRecentProgress()); // bayt gelmeden StallTimeout geçti: artık gerçekten durdu
    }

    [Fact]
    public void R3_host_memory_versions_never_go_back_after_ttl_removal()
    {
        var time = new FakeTimeProvider();
        var memory = new HostMemory(new DownloadEngineOptions { TimeProvider = time, HostMemoryTtl = TimeSpan.FromSeconds(10) });
        var host = new Uri("https://example.com/f");
        var old = memory.RecordRateLimit(host, 2, TimeSpan.FromSeconds(1), null);
        time.Advance(TimeSpan.FromSeconds(20));
        Assert.Null(memory.Lookup(host)); // TTL: kayıt silindi
        var fresh = memory.RecordRateLimit(host, 1, TimeSpan.FromSeconds(1), null);

        Assert.True(fresh > old);
        Assert.False(memory.RecordLimit(host, 4, old)); // silinmeden önceki oturum, yeni kaydı eski sürümle ezemez
        Assert.Equal(1, memory.Lookup(host)!.Value.Limit);
    }

    [Fact]
    public void R3_direct_429_busy_note_uses_the_gates_remaining_time_and_skips_an_expired_gate()
    {
        var time = new FakeTimeProvider();
        var notes = new List<string?>();
        var options = new DownloadEngineOptions { TimeProvider = time };
        var session = new DownloadSession(
            new DownloadRequest { Uri = new Uri("http://127.0.0.1/f"), OutputPath = "x" }, options, null!, null!, null!, null!, null!, null!,
            null, true, null, false, 4, 4, null, notes.Add);
        session.RequestGate.OnRateLimited(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromSeconds(2));
        session.ReportServerBusy(TimeSpan.FromSeconds(5)); // çağıranın bayat süresi (5) değil, kapının kalanı (3) yazılır
        Assert.Equal(["Sunucu meşgul, 3 sn sonra yeniden denenecek"], notes);

        notes.Clear();
        session.ClearWaitStatus();
        notes.Clear();
        time.Advance(TimeSpan.FromSeconds(10)); // kapı açıldı
        session.ReportServerBusy(TimeSpan.FromSeconds(5));
        Assert.Empty(notes);
    }

    [Fact]
    public async Task R3_several_stalled_bodies_with_headers_then_dead_connects_end_with_AllStalled()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 4L * 1024 * 1024, StallAnyRange = true, StallCount = 1000, StallFor = TimeSpan.FromSeconds(60),
        });
        var port = server.BaseUri.Port;
        var connects = 0;
        var connectTimeouts = 0;
        var connectTimeout = TimeSpan.FromMilliseconds(200);
        var engine = new DownloadEngine(Opts(
            stall: TimeSpan.FromMilliseconds(800), maxRetries: 2, connectTimeout: connectTimeout,
            configure: handler => handler.ConnectCallback = async (ctx, ct) =>
            {
                // İlk 6 bağlantı kurulur (probe + 4 worker): hepsi başlık alır, gövde baytı gelmez. Sonrası düşen uçtur.
                if (ctx.DnsEndPoint.Port == port && Interlocked.Increment(ref connects) > 6)
                {
                    var started = Stopwatch.GetTimestamp();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        var elapsed = Stopwatch.GetElapsedTime(started);
                        if (elapsed >= TimeSpan.FromMilliseconds(150) && elapsed < TimeSpan.FromMilliseconds(600))
                        {
                            Interlocked.Increment(ref connectTimeouts); // yalnız ConnectTimeout (200 ms) kaynaklı iptaller
                        }

                        throw;
                    }
                }

                var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(ctx.DnsEndPoint, ct);
                    return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }));

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => engine.DownloadAsync(Req(server, connections: 4)).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(BoltFetchErrorCode.AllStalled, ex.Code);
        Assert.True(Volatile.Read(ref connects) >= 5, $"Birden çok gövde başlık almadan önce kurulmalıydı: {connects}");
        Assert.True(Volatile.Read(ref connectTimeouts) >= 1, $"ConnectTimeout dalına girilmedi: {connectTimeouts}");
    }

    // ---- Faz 28b: sessiz Paused ----

    private static Func<System.Net.Http.SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> BlockingConnect(int port, Func<bool> blocked) =>
        async (ctx, ct) =>
        {
            if (ctx.DnsEndPoint.Port == port && blocked())
            {
                await Task.Delay(Timeout.Infinite, ct); // IP'yi düşüren uç: yalnız handler'ın ConnectTimeout'u iptal eder
            }

            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(ctx.DnsEndPoint, ct);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };

    [Fact]
    public async Task R28b_connect_timeout_on_resume_fails_visibly_instead_of_silent_pause_and_later_resume_completes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2 * 1024 * 1024, BytesPerSecond = 400 * 1024 });
        var block = false;
        var port = server.BaseUri.Port;
        var manager = NewManager(
            connectTimeout: TimeSpan.FromMilliseconds(250),
            configure: handler => handler.ConnectCallback = BlockingConnect(port, () => Volatile.Read(ref block)));
        var seen = new List<DownloadState>();
        manager.ItemChanged += item => { lock (seen) { seen.Add(item.State); } };

        var id = manager.Add(AddReq(server)).Id;
        await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading, PersistedBytes: > 0 }, "ilk bayt");
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(id));
        Volatile.Write(ref block, true);
        lock (seen) { seen.Clear(); }

        Assert.True(manager.Resume(id));
        await WaitUntilAsync(() => manager.Get(id)?.State is DownloadState.Failed or DownloadState.Completed, "Devam sonucu");

        var failed = manager.Get(id)!;
        Assert.Equal(DownloadState.Failed, failed.State);
        Assert.Equal(BoltFetchErrorCode.ProbeTimeout, failed.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(failed.ErrorMessage));
        lock (seen) { Assert.DoesNotContain(DownloadState.Paused, seen); }
        Assert.True(File.Exists(Path.Combine(_dir, "dl", "out.bin") + BoltFetch.Storage.ResumeJournal.MetaSuffix), "journal korunmalı");

        Volatile.Write(ref block, false);
        Assert.True(manager.Retry(id));
        await WaitUntilAsync(() => manager.Get(id)?.State is DownloadState.Completed or DownloadState.Failed, "ikinci Devam sonucu");
        Assert.Equal(DownloadState.Completed, manager.Get(id)!.State);
    }

    [Fact]
    public async Task R28b_unexpected_cancellation_without_pause_intent_is_failed_not_paused()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 256 * 1024 });
        var port = server.BaseUri.Port;
        // Hiçbir token iptal edilmeden bağlantı kurulumu OperationCanceledException fırlatır (beklenmeyen iç iptal).
        var manager = NewManager(configure: handler => handler.ConnectCallback = (ctx, ct) =>
            ctx.DnsEndPoint.Port == port ? throw new OperationCanceledException("beklenmeyen") : throw new InvalidOperationException());
        var id = manager.Add(AddReq(server)).Id;

        await WaitUntilAsync(() => manager.Get(id)?.State is DownloadState.Failed or DownloadState.Paused, "sonuç");

        var item = manager.Get(id)!;
        Assert.Equal(DownloadState.Failed, item.State);
        Assert.False(string.IsNullOrWhiteSpace(item.ErrorMessage));
    }

    public class NullDialogProxy : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.ReturnType is { IsValueType: true } t && t != typeof(void) ? Activator.CreateInstance(t) : null;
    }

    [Fact]
    public void Settings_global_limit_stored_in_kb_round_trips_as_kb_not_mb()
    {
        var dialogs = System.Reflection.DispatchProxy.Create<IDialogService, NullDialogProxy>();
        var vm = new BoltFetch.Desktop.ViewModels.SettingsViewModel(
            new BoltFetch.Settings.AppSettings { GlobalSpeedLimitEnabled = true, GlobalSpeedLimitBytesPerSecond = 200 * 1024 }, dialogs);

        Assert.Equal(0, vm.GlobalLimitUnit); // KB/sn
        Assert.Equal(200, double.Parse(vm.GlobalLimitValue, System.Globalization.CultureInfo.CurrentCulture));

        vm.SaveCommand.Execute(null);

        Assert.Equal(200 * 1024, vm.Result?.GlobalSpeedLimitBytesPerSecond);
    }

    private sealed record Capture(string Name, bool Confirm);

    [Fact]
    public void R2_pump_keeps_only_the_last_confirm_while_a_modal_is_open_and_counters_stay_consistent()
    {
        var processed = new List<string>();
        var cancelCalls = 0;
        PendingRequestPumpHolder? holder = null;
        var pump = new BoltFetch.Desktop.Services.PendingRequestPump<Capture>(static r => r.Confirm)
        {
            CancelOpenSupersedable = () => cancelCalls++,
            Process = r =>
            {
                processed.Add(r.Name);
                if (r.Name == "c1")
                {
                    // c1'in modalı açıkken (Process içinde) üç yakalama daha gelir: Pump yeniden girişi engelli, c2 c3'e ezilir.
                    foreach (var name in new[] { "c2", "add", "c3" })
                    {
                        holder!.Pump.Reserve();
                        holder!.Pump.Enqueue(new Capture(name, name != "add"));
                        holder!.Pump.Pump(); // modal içinden gelen çağrı: _pumping yüzünden hemen dönmeli
                    }

                    Assert.Equal(["c1"], processed); // yeni modal, eskisi dönmeden açılmadı
                    Assert.Equal(2, holder!.Pump.Outstanding); // add + c3 (c2 iptal sayıldı, sayaç düştü)
                }
            },
        };
        holder = new PendingRequestPumpHolder(pump);

        pump.Reserve();
        pump.Enqueue(new Capture("c1", true));
        pump.Pump();

        Assert.Equal(["c1", "add", "c3"], processed); // c2 yok; kalanlar sırayla, eski modal döndükten sonra
        Assert.Equal(0, pump.Outstanding);
        Assert.Equal(0, pump.Count);
        Assert.Equal(3, cancelCalls); // c1, c2, c3 onay istekleri iptal kancasını çağırır (add çağırmaz)
    }

    private sealed class PendingRequestPumpHolder(BoltFetch.Desktop.Services.PendingRequestPump<Capture> pump)
    {
        public BoltFetch.Desktop.Services.PendingRequestPump<Capture> Pump { get; } = pump;
    }

    [Fact]
    public void R2_pump_closing_clears_queue_and_counter_and_blocked_waits_for_retry()
    {
        var closing = false;
        var blocked = true;
        var retries = 0;
        var processed = 0;
        var pump = new BoltFetch.Desktop.Services.PendingRequestPump<Capture>(static r => r.Confirm)
        {
            IsClosing = () => closing, IsBlocked = () => blocked, OnBlocked = () => retries++, Process = _ => processed++,
        };
        pump.Reserve();
        pump.Enqueue(new Capture("a", false));
        pump.Pump();
        Assert.Equal(1, retries); // modal açık: bekler
        Assert.Equal(1, pump.Outstanding);

        blocked = false;
        closing = true;
        pump.Pump();

        Assert.Equal(0, processed);
        Assert.Equal(0, pump.Outstanding); // kapanışta kuyruk temizlenir, sayaç düşer
        Assert.False(pump.TryReserve(0));
    }
}
