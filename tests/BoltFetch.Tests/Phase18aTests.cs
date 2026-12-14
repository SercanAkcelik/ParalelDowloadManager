using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Storage;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 18a: öğenin adresini değiştirme (<see cref="DownloadManager.ChangeUrlAsync"/>).</summary>
[Collection("Queue")]
public sealed class Phase18aTests : IDisposable
{
    private const long Size = 8L * 1024 * 1024;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase18a-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    // Probe/bağlantı kapısı: gatePort portuna bağlanmadan önce gate açılana kadar bekler (probe sürerken yarış testleri).
    private volatile TaskCompletionSource? _gate;
    private volatile TaskCompletionSource? _reached;
    private int _gatePort;

    public Phase18aTests() => Directory.CreateDirectory(_dir);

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

    private string QueueFilePath => Path.Combine(_dir, "state", "queue.json");

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, "dl", name);
        Directory.CreateDirectory(path);
        return path;
    }

    private DownloadManager NewManager(TimeSpan? probeTimeout = null)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = QueueFilePath,
            EngineOptionsFactory = bucket => new DownloadEngineOptions
            {
                MinSplitBytes = 64 * 1024,
                ConnectionCostFactor = 0,
                RetryBaseDelay = TimeSpan.FromMilliseconds(10),
                ProgressInterval = TimeSpan.FromMilliseconds(40),
                SnapshotInterval = TimeSpan.FromMilliseconds(100),
                ProbeTimeout = probeTimeout ?? TimeSpan.FromSeconds(30),
                ProbeRetryDelays = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)], // ilk probe yeniden denemesi testte hızlı
                ConfigureHandler = handler => handler.ConnectCallback = async (ctx, ct) =>
                {
                    if (_gate is { } gate && ctx.DnsEndPoint.Port == Volatile.Read(ref _gatePort))
                    {
                        _reached?.TrySetResult();
                        await gate.Task.WaitAsync(ct);
                    }

                    var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(ctx.DnsEndPoint, ct);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                },
                SharedBucket = bucket,
            },
        });
        manager.Start();
        _managers.Add(manager);
        return manager;
    }

    /// <summary>A: yavaş (≈1 MB/sn/bağlantı) sunucu, B: aynı içerik (aynı seed) hızlı sunucu.</summary>
    private static MockServerOptions Slow(Action<MockServerOptions>? tweak = null)
    {
        var o = new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 };
        tweak?.Invoke(o);
        return o;
    }

    private static MockServerOptions Fast(Action<MockServerOptions>? tweak = null)
    {
        var o = new MockServerOptions { Size = Size };
        tweak?.Invoke(o);
        return o;
    }

    private static Uri UrlOf(MockDownloadServer server, string src) => new UriBuilder(server.FileUri) { Query = "src=" + src }.Uri;

    private static AddDownloadRequest Req(
        Uri uri, string folder, bool start = true, IReadOnlyList<KeyValuePair<string, string>>? headers = null, string? cookie = null) => new()
    {
        Uri = uri,
        TargetFolder = folder,
        Connections = 2,
        HttpVersion = HttpVersionPreference.Http11,
        StartImmediately = start,
        Headers = headers ?? [],
        Cookie = cookie,
    };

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

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    /// <summary>İlerleme ≥ <paramref name="minBytes"/> olana kadar bekler ve duraklatır; duraklatılmış öğeyi döndürür.</summary>
    private static async Task<DownloadItem> PauseWithProgressAsync(DownloadManager m, Guid id, long minBytes = 2L * 1024 * 1024)
    {
        await WaitUntilAsync(
            () => m.Get(id) is { State: DownloadState.Downloading, FinalPath: not null, PersistedBytes: var b } && b >= minBytes, what: "ilerleme");
        Assert.Equal(PauseResult.Paused, await m.PauseAsync(id));
        var item = m.Get(id)!;
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.NotNull(item.FinalPath);
        return item;
    }

    private TaskCompletionSource CloseGate(MockDownloadServer server)
    {
        Volatile.Write(ref _gatePort, server.BaseUri.Port);
        _reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gate = gate;
        return gate;
    }

    /// <summary>FlushAsync ÇAĞIRMADAN okur: ChangeUrlAsync döndüğünde kuyruk dosyası zaten yazılmış olmalı (senkron yazım).</summary>
    private static string ReadQueueFileNoFlush(string path) => File.ReadAllText(path);

    private async Task<string> ReadQueueFileAsync(DownloadManager m)
    {
        await m.FlushAsync();
        return await File.ReadAllTextAsync(QueueFilePath);
    }

    /// <summary>İçerik GET'lerinin (probe'un bytes=0-0'ı hariç) Range başlangıçları ve toplam istenen bayt.</summary>
    private static (List<long> Starts, long Requested) ContentRanges(MockDownloadServer server)
    {
        var starts = new List<long>();
        long requested = 0;
        foreach (var r in server.Requests)
        {
            if (r.Method != "GET" || r.GetHeader("Range") is not { } range || range == "bytes=0-0")
            {
                continue;
            }

            var parts = range["bytes=".Length..].Split('-');
            var start = long.Parse(parts[0]);
            var end = parts[1].Length == 0 ? Size - 1 : long.Parse(parts[1]);
            starts.Add(start);
            requested += end - start + 1;
        }

        return (starts, requested);
    }

    [Fact]
    public async Task Compatible_new_url_resumes_from_progress_and_rewrites_journal_and_queue()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        var manager = NewManager();
        var id = manager.Add(Req(UrlOf(a, "alpha"), Folder("resume"))).Id;
        var paused = await PauseWithProgressAsync(manager, id);

        var newUrl = UrlOf(b, "beta");
        var result = await manager.ChangeUrlAsync(id, newUrl);

        Assert.Equal(ChangeUrlStatus.Applied, result.Status);
        Assert.Equal(Size, result.ExistingTotalBytes);
        Assert.True(result.ExistingPersistedBytes > 0);
        var item = manager.Get(id)!;
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.Equal(newUrl, item.Url);
        Assert.Equal(paused.FinalPath, item.FinalPath);
        Assert.Null(item.FinalUrl);

        // Duraklatılmışken ne journal'da ne kuyruk dosyasında eski adres/host kalmaz.
        var meta = await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(paused.FinalPath!));
        var queue = ReadQueueFileNoFlush(QueueFilePath);
        foreach (var text in new[] { meta, queue })
        {
            Assert.DoesNotContain("alpha", text);
            Assert.DoesNotContain(a.BaseUri.Authority, text);
            Assert.Contains("beta", text);
            Assert.Contains(b.BaseUri.Authority, text);
        }

        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(90));
        var done = manager.Get(id)!;
        Assert.Equal(paused.FinalPath, done.FinalPath);
        Assert.Equal(a.ExpectedSha256Hex, await HashFileAsync(done.FinalPath!));

        var (starts, requested) = ContentRanges(b);
        Assert.NotEmpty(starts);
        Assert.True(starts.Min() > 0, "B'ye başlangıcı 0 olan bir içerik isteği gitti.");
        Assert.True(requested < Size * 9 / 10, $"B'den çok bayt istendi: {requested}");
        Assert.True(requested >= Size - paused.PersistedBytes - Size / 4, "B'den beklenenden az bayt istendi.");
    }

    [Fact]
    public async Task Mirror_with_different_etag_needs_confirmation_and_changes_nothing_until_then()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast(o => o.ETag = "\"mirror-v2\""));
        var manager = NewManager();
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, Folder("mirror"))).Id;
        var paused = await PauseWithProgressAsync(manager, id);
        var metaBefore = await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(paused.FinalPath!));
        var queueBefore = await ReadQueueFileAsync(manager);

        var refused = await manager.ChangeUrlAsync(id, UrlOf(b, "beta"));

        Assert.Equal(ChangeUrlStatus.ValidatorMismatch, refused.Status);
        Assert.NotNull(refused.Preview);
        Assert.Equal(oldUrl, manager.Get(id)!.Url);
        Assert.Equal(metaBefore, await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(paused.FinalPath!)));
        Assert.Equal(queueBefore, await ReadQueueFileAsync(manager));

        var applied = await manager.ChangeUrlAsync(id, UrlOf(b, "beta"), ChangeUrlMode.ResumeIgnoringValidators);
        Assert.Equal(ChangeUrlStatus.Applied, applied.Status);
        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(90));
        Assert.Equal(a.ExpectedSha256Hex, await HashFileAsync(manager.Get(id)!.FinalPath!));

        // Sunucu yanıt durumunu kaydetmiyor; 206 şu şekilde dolaylı doğrulanır: B'ye giden TÜM içerik GET'leri Range + If-Range=B'nin ETag'i
        // taşır ve istenen toplam bayt kalan bayta yakındır (200 + tam içerik olsaydı sıfırdan istenirdi).
        var gets = b.Requests.Where(r => r.Method == "GET").ToList();
        Assert.NotEmpty(gets);
        Assert.All(gets, r => Assert.NotNull(r.GetHeader("Range")));
        var ranged = gets.Where(r => r.GetHeader("Range") != "bytes=0-0").ToList();
        Assert.NotEmpty(ranged);
        Assert.All(ranged, r => Assert.Equal("\"mirror-v2\"", r.GetHeader("If-Range")));
        var (starts, requested) = ContentRanges(b);
        Assert.True(starts.Min() > 0);
        Assert.True(requested < Size * 9 / 10, $"B'den çok bayt istendi: {requested}");
        Assert.True(requested >= Size - paused.PersistedBytes - Size / 4, "B'den beklenenden az bayt istendi.");
    }

    [Fact]
    public async Task Size_mismatch_changes_nothing_and_restart_downloads_from_scratch_to_same_path()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast(o => o.Size = Size + 1024 * 1024));
        var manager = NewManager();
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, Folder("size"))).Id;
        var paused = await PauseWithProgressAsync(manager, id);
        var finalPath = paused.FinalPath!;

        var refused = await manager.ChangeUrlAsync(id, UrlOf(b, "beta"), ChangeUrlMode.ResumeIgnoringValidators);

        Assert.Equal(ChangeUrlStatus.SizeMismatch, refused.Status);
        Assert.Equal(Size, refused.ExistingTotalBytes);
        Assert.Equal(oldUrl, manager.Get(id)!.Url);
        Assert.True(File.Exists(ResumeJournal.MetaPathFor(finalPath)));
        Assert.True(File.Exists(ResumeJournal.PartPathFor(finalPath)));

        var restarted = await manager.ChangeUrlAsync(id, UrlOf(b, "beta"), ChangeUrlMode.Restart);

        Assert.Equal(ChangeUrlStatus.AppliedRestart, restarted.Status);
        Assert.True(restarted.ExistingPersistedBytes > 0);
        var item = manager.Get(id)!;
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.Equal(finalPath, item.FinalPath);
        Assert.Equal(0, item.PersistedBytes);
        Assert.False(File.Exists(ResumeJournal.MetaPathFor(finalPath)));
        Assert.False(File.Exists(ResumeJournal.PartPathFor(finalPath)));

        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(90));
        var done = manager.Get(id)!;
        Assert.Equal(finalPath, done.FinalPath);
        Assert.Equal(Size + 1024 * 1024, new FileInfo(finalPath).Length);
        Assert.Equal(b.ExpectedSha256Hex, await HashFileAsync(finalPath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(finalPath)!, "* (1)*"));
    }

    [Fact]
    public async Task Target_without_range_support_is_not_resumable()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast(o => o.AcceptRanges = false));
        var manager = NewManager();
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, Folder("norange"))).Id;
        await PauseWithProgressAsync(manager, id);

        var result = await manager.ChangeUrlAsync(id, UrlOf(b, "beta"), ChangeUrlMode.ResumeIgnoringValidators);

        Assert.Equal(ChangeUrlStatus.NotResumable, result.Status);
        Assert.Equal(oldUrl, manager.Get(id)!.Url);
    }

    [Fact]
    public async Task Validation_and_state_rules()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        var manager = NewManager();
        var folder = Folder("rules");

        // Aktif öğe.
        var active = manager.Add(Req(UrlOf(a, "active"), folder)).Id;
        await WaitUntilAsync(() => manager.Get(active)!.State is DownloadState.Starting or DownloadState.Downloading, what: "aktif");
        Assert.Equal(ChangeUrlStatus.InvalidState, (await manager.ChangeUrlAsync(active, UrlOf(b, "x"))).Status);
        Assert.Equal(ChangeUrlStatus.NotFound, (await manager.ChangeUrlAsync(Guid.NewGuid(), UrlOf(b, "x"))).Status);

        // Hiç başlamamış iki öğe (probe yok: ulaşılamaz adres bile Applied).
        var first = manager.Add(Req(new Uri("http://127.0.0.1:1/one"), folder, start: false)).Id;
        var second = manager.Add(Req(new Uri("http://127.0.0.1:1/two"), folder, start: false)).Id;
        Assert.Equal(ChangeUrlStatus.InvalidUrl, (await manager.ChangeUrlAsync(first, new Uri("ftp://example.com/f"))).Status);
        Assert.Equal(ChangeUrlStatus.InvalidUrl, (await manager.ChangeUrlAsync(first, new Uri("http://user:pw@example.com/f"))).Status);
        Assert.Equal(ChangeUrlStatus.InvalidUrl, (await manager.ChangeUrlAsync(first, new Uri("/relative", UriKind.Relative))).Status);
        Assert.Equal(ChangeUrlStatus.SameUrl, (await manager.ChangeUrlAsync(first, new Uri("http://127.0.0.1:1/one"))).Status);
        Assert.Equal(ChangeUrlStatus.Conflict, (await manager.ChangeUrlAsync(first, new Uri("http://127.0.0.1:1/two"))).Status);
        Assert.Equal(new Uri("http://127.0.0.1:1/one"), manager.Get(first)!.Url);

        var changed = await manager.ChangeUrlAsync(first, new Uri("http://127.0.0.1:1/three"));
        Assert.Equal(ChangeUrlStatus.Applied, changed.Status);
        Assert.Null(changed.Preview);
        var item = manager.Get(first)!;
        Assert.Equal(new Uri("http://127.0.0.1:1/three"), item.Url);
        Assert.Equal(DownloadState.Paused, item.State);
        Assert.Equal(new Uri("http://127.0.0.1:1/two"), manager.Get(second)!.Url);

        // Sonra eski adres serbest kalır: ikinci öğe artık "three"ye alınamaz, ama "one"a alınabilir.
        Assert.Equal(ChangeUrlStatus.Conflict, (await manager.ChangeUrlAsync(second, new Uri("http://127.0.0.1:1/three"))).Status);
        Assert.Equal(ChangeUrlStatus.Applied, (await manager.ChangeUrlAsync(second, new Uri("http://127.0.0.1:1/one"))).Status);
        Assert.Contains("127.0.0.1:1/one", await ReadQueueFileAsync(manager));
    }

    [Fact]
    public async Task Failed_item_gets_new_url_becomes_paused_and_completes_on_resume()
    {
        var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        try
        {
            var manager = NewManager();
            var id = manager.Add(Req(UrlOf(a, "alpha"), Folder("failed"))).Id;
            await WaitUntilAsync(
                () => manager.Get(id) is { State: DownloadState.Downloading, PersistedBytes: >= 1024 * 1024 }, what: "ilerleme");
            await a.DisposeAsync(); // sunucu ölür: yeniden denemeler tükenir
            await WaitStateAsync(manager, id, DownloadState.Failed, TimeSpan.FromSeconds(90));
            var failed = manager.Get(id)!;
            Assert.True(File.Exists(ResumeJournal.MetaPathFor(failed.FinalPath!)));

            var result = await manager.ChangeUrlAsync(id, UrlOf(b, "beta"));

            Assert.Equal(ChangeUrlStatus.Applied, result.Status);
            var item = manager.Get(id)!;
            Assert.Equal(DownloadState.Paused, item.State);
            Assert.Null(item.ErrorCode);
            Assert.Null(item.ErrorMessage);
            Assert.Null(item.FinishedAt);
            Assert.True(manager.Resume(id));
            await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(90));
            Assert.Equal(b.ExpectedSha256Hex, await HashFileAsync(manager.Get(id)!.FinalPath!));
            Assert.Equal(failed.FinalPath, manager.Get(id)!.FinalPath);
        }
        finally
        {
            await a.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Secrets_are_dropped_on_other_origin_and_credentials_are_applied(bool withCredentials)
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        var manager = NewManager();
        var id = manager.Add(Req(
            UrlOf(a, "alpha"), Folder("secrets-cross" + withCredentials), headers: [new("Authorization", "Bearer s3cret"), new("X-Token", "tok")], cookie: "sid=abc")).Id;
        await PauseWithProgressAsync(manager, id);

        var credentials = withCredentials ? new ChangeUrlCredentials("fresh=1", new Uri("https://page.example/view"), UrlOf(b, "capture")) : null;
        Assert.Equal(ChangeUrlStatus.Applied, (await manager.ChangeUrlAsync(id, UrlOf(b, "beta"), credentials: credentials)).Status);
        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(90));

        Assert.NotEmpty(b.Requests);
        Assert.All(b.Requests, r =>
        {
            Assert.False(r.HasHeader("Authorization"));
            Assert.False(r.HasHeader("X-Token"));
            Assert.DoesNotContain("sid=abc", r.GetHeader("Cookie") ?? string.Empty);
            Assert.Equal(withCredentials ? "fresh=1" : null, r.GetHeader("Cookie"));
            Assert.Equal(withCredentials ? "https://page.example/view" : null, r.GetHeader("Referer"));
        });
        Assert.DoesNotContain("s3cret", await ReadQueueFileAsync(manager));
    }

    [Fact]
    public async Task Secrets_are_kept_on_same_origin()
    {
        await using var s = await MockDownloadServer.StartAsync(Slow());
        var manager = NewManager();
        var id = manager.Add(Req(
            UrlOf(s, "alpha"), Folder("secrets-same"), headers: [new("Authorization", "Bearer s3cret")], cookie: "sid=abc")).Id;
        await PauseWithProgressAsync(manager, id, 1024 * 1024);

        Assert.Equal(ChangeUrlStatus.Applied, (await manager.ChangeUrlAsync(id, UrlOf(s, "beta"))).Status);
        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(120));

        var toNew = s.Requests.Where(r => r.PathAndQuery.Contains("src=beta")).ToList();
        Assert.NotEmpty(toNew);
        Assert.All(toNew, r =>
        {
            Assert.Equal("Bearer s3cret", r.GetHeader("Authorization"));
            Assert.Equal("sid=abc", r.GetHeader("Cookie"));
        });
        Assert.Equal(s.ExpectedSha256Hex, await HashFileAsync(manager.Get(id)!.FinalPath!));
    }

    [Fact]
    public async Task Probe_failure_and_concurrent_remove_leave_journal_untouched()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var hung = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, HangFileRequestsAfter = 0 });
        var manager = NewManager(probeTimeout: TimeSpan.FromSeconds(2));
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, Folder("race"))).Id;
        var paused = await PauseWithProgressAsync(manager, id);
        var finalPath = paused.FinalPath!;
        var metaBefore = await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(finalPath));

        // Probe zaman aşımı: ProbeFailed, ileti URL/host içermez, hiçbir şey değişmez.
        var failed = await manager.ChangeUrlAsync(id, UrlOf(hung, "beta"));
        Assert.Equal(ChangeUrlStatus.ProbeFailed, failed.Status);
        Assert.False(string.IsNullOrEmpty(failed.Message));
        Assert.DoesNotContain("beta", failed.Message);
        Assert.DoesNotContain(hung.BaseUri.Authority, failed.Message);
        Assert.Equal(oldUrl, manager.Get(id)!.Url);
        Assert.Equal(metaBefore, await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(finalPath)));

        // Probe sürerken öğe kaldırılır: NotFound (ProbeFailed değil), journal'a dokunulmaz.
        var pending = manager.ChangeUrlAsync(id, UrlOf(hung, "gamma"));
        await Task.Delay(400);
        Assert.False(pending.IsCompleted);
        Assert.True(await manager.RemoveAsync(id, deleteFiles: false));
        Assert.Equal(ChangeUrlStatus.NotFound, (await pending).Status);
        Assert.Equal(metaBefore, await File.ReadAllTextAsync(ResumeJournal.MetaPathFor(finalPath)));
    }

    [Fact]
    public async Task Cancelled_probe_throws_and_changes_nothing()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var hung = await MockDownloadServer.StartAsync(new MockServerOptions { Size = Size, HangFileRequestsAfter = 0 });
        var manager = NewManager();
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, Folder("cancel"))).Id;
        await PauseWithProgressAsync(manager, id);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => manager.ChangeUrlAsync(id, UrlOf(hung, "beta"), cancellationToken: cts.Token));
        Assert.Equal(oldUrl, manager.Get(id)!.Url);

        // İptal sonrası bayrak kalkmış olmalı: yeni değiştirme reddedilmez.
        Assert.Equal(ChangeUrlStatus.AppliedRestart, (await manager.ChangeUrlAsync(id, UrlOf(a, "again"), ChangeUrlMode.Restart)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cookie_applies_only_when_source_has_same_origin_as_new_url(bool sourceOnOtherOrigin)
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        var manager = NewManager();
        var id = manager.Add(Req(UrlOf(a, "alpha"), Folder("cookie-source" + sourceOnOtherOrigin))).Id;
        await PauseWithProgressAsync(manager, id);

        // Source yok ya da başka kökte: cookie yok sayılır; Referer yine uygulanır.
        var credentials = new ChangeUrlCredentials("fresh=1", new Uri("https://page.example/view"), sourceOnOtherOrigin ? UrlOf(a, "capture") : null);
        Assert.Equal(ChangeUrlStatus.Applied, (await manager.ChangeUrlAsync(id, UrlOf(b, "beta"), credentials: credentials)).Status);
        Assert.True(manager.Resume(id));
        await WaitStateAsync(manager, id, DownloadState.Completed, TimeSpan.FromSeconds(90));

        Assert.NotEmpty(b.Requests);
        Assert.All(b.Requests, r =>
        {
            Assert.False(r.HasHeader("Cookie"));
            Assert.Equal("https://page.example/view", r.GetHeader("Referer"));
        });
    }

    [Fact]
    public async Task Resume_during_probe_is_refused_and_item_starts_with_old_url_without_failing()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        var manager = NewManager();
        var folder = Folder("race-resume");
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, folder)).Id;
        await PauseWithProgressAsync(manager, id);

        var gate = CloseGate(b);
        try
        {
            var task = manager.ChangeUrlAsync(id, UrlOf(b, "beta"));
            await _reached!.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(ChangeUrlStatus.InvalidState, (await manager.ChangeUrlAsync(id, UrlOf(b, "other"))).Status); // aynı anda ikinci değiştirme
            Assert.True(manager.Resume(id));
            Assert.Equal(DownloadState.Queued, manager.Get(id)!.State); // bayrak sürerken başlamaz
            gate.SetResult();

            Assert.Equal(ChangeUrlStatus.InvalidState, (await task).Status);
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Equal(oldUrl, manager.Get(id)!.Url);
        // Bayrak kalkınca öğe eski adresle başlar ve DownloadInProgress ile düşmez.
        await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading or DownloadState.Failed }, what: "yeniden başlama");
        var item = manager.Get(id)!;
        Assert.Equal(DownloadState.Downloading, item.State);
        Assert.Null(item.ErrorCode);
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(id));
        Assert.Empty(Directory.GetFiles(folder, "* (1)*"));
        Assert.DoesNotContain(b.Requests, r => r.Method == "GET" && r.GetHeader("Range") != "bytes=0-0");
    }

    [Fact]
    public async Task Retry_during_probe_is_refused_and_item_does_not_fail_with_download_in_progress()
    {
        var a = await MockDownloadServer.StartAsync(Slow());
        await using var b = await MockDownloadServer.StartAsync(Fast());
        var gate = CloseGate(b);
        try
        {
            var manager = NewManager();
            var folder = Folder("race-retry");
            var id = manager.Add(Req(UrlOf(a, "alpha"), folder)).Id;
            await WaitUntilAsync(() => manager.Get(id) is { State: DownloadState.Downloading, PersistedBytes: >= 1024 * 1024 }, what: "ilerleme");
            await a.DisposeAsync();
            await WaitStateAsync(manager, id, DownloadState.Failed, TimeSpan.FromSeconds(90));

            var task = manager.ChangeUrlAsync(id, UrlOf(b, "beta"));
            await _reached!.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(manager.Retry(id));
            Assert.Equal(DownloadState.Queued, manager.Get(id)!.State);
            gate.SetResult();

            Assert.Equal(ChangeUrlStatus.InvalidState, (await task).Status);
            // Eski (ölü) adresle başlar ve yeniden Failed olur; ama DownloadInProgress ile değil.
            await WaitStateAsync(manager, id, DownloadState.Failed, TimeSpan.FromSeconds(90));
            Assert.NotEqual(BoltFetchErrorCode.DownloadInProgress, manager.Get(id)!.ErrorCode);
            Assert.Empty(Directory.GetFiles(folder, "* (1)*"));
        }
        finally
        {
            gate.TrySetResult();
            await a.DisposeAsync();
        }
    }

    [Fact]
    public async Task Restart_refuses_when_files_cannot_be_deleted()
    {
        await using var a = await MockDownloadServer.StartAsync(Slow());
        var manager = NewManager();
        var oldUrl = UrlOf(a, "alpha");
        var id = manager.Add(Req(oldUrl, Folder("restart-locked"))).Id;
        var paused = await PauseWithProgressAsync(manager, id);

        using (new FileStream(ResumeJournal.PartPathFor(paused.FinalPath!), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = await manager.ChangeUrlAsync(id, new Uri("http://127.0.0.1:1/other"), ChangeUrlMode.Restart);

            Assert.Equal(ChangeUrlStatus.InvalidState, result.Status);
            Assert.Equal(oldUrl, manager.Get(id)!.Url);
            Assert.False(manager.Get(id)!.RestartedFromScratch);
        }
    }
}
