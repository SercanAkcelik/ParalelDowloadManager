using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

/// <summary>Faz 10: segment haritası + sayaçlar, hata kataloğu, ayarlar, silme sonucu, Mark-of-the-Web, nihai URL/doğrulayıcı.</summary>
[Collection("Queue")]
public sealed class Phase10Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase10-tests", Guid.NewGuid().ToString("N"));
    private readonly List<DownloadManager> _managers = [];

    public Phase10Tests() => Directory.CreateDirectory(_dir);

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

    private static DownloadEngineOptions FastOptions(Throttling.SharedTokenBucket? bucket = null) => new()
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(40),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
        RateLimitBaseDelay = TimeSpan.FromMilliseconds(20),
        RateLimitMaxDelay = TimeSpan.FromMilliseconds(100),
        RateLimitReduceCooldown = TimeSpan.FromMilliseconds(30),
        SharedBucket = bucket,
    };

    private DownloadManager NewManager(ISecretProtector? protector = null)
    {
        var manager = new DownloadManager(new DownloadManagerOptions
        {
            QueueFilePath = Path.Combine(_dir, "state", "queue.json"),
            SecretProtector = protector,
            DisableDefaultSecretProtector = protector is null,
            EngineOptionsFactory = bucket => FastOptions(bucket),
        });
        _managers.Add(manager);
        return manager;
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_dir, "dl", name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw new TimeoutException("Zaman aşımı: " + what);
            }

            await Task.Delay(15);
        }
    }

    private sealed class ListProgress(List<DownloadProgress> items) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            lock (items)
            {
                items.Add(value);
            }
        }
    }

    // ---- segment haritası ----

    private static void AssertMapCoversExactly(IReadOnlyList<SegmentSnapshot> map, long total)
    {
        Assert.NotEmpty(map);
        long pos = 0;
        foreach (var s in map)
        {
            Assert.Equal(pos, s.Start);
            Assert.True(s.Length > 0);
            Assert.InRange(s.Done, 0, s.Length);
            pos += s.Length;
        }

        Assert.Equal(total, pos);
    }

    [Fact]
    public void Map_covers_total_without_gaps_and_done_matches_persisted()
    {
        var manager = SegmentManager.CreateInitial(10L * 1024 * 1024, 4);
        Assert.True(manager.TryAcquire(out var a, out _));
        Assert.True(manager.TryAcquire(out var b, out _));
        manager.ReportReceived(a!, a!.Start + 1000);
        manager.ReportPersisted(a, a.Start + 1000);
        manager.ReportReceived(b!, b!.Start + 5000);
        manager.ReportPersisted(b, b.Start + 5000);

        var map = manager.GetMap();

        AssertMapCoversExactly(map, 10L * 1024 * 1024);
        Assert.Equal(4, map.Count);
        Assert.Equal(6000, map.Sum(static m => m.Done));
        Assert.Equal(manager.GetProgress().Persisted, map.Sum(static m => m.Done));
        Assert.Equal(SegmentSnapshotState.Active, map[0].State);
        Assert.Equal(SegmentSnapshotState.Pending, map[3].State);
    }

    [Fact]
    public void Map_is_capped_at_128_entries_and_merges_adjacent_segments()
    {
        const int count = 1000;
        const long size = 4096;
        var records = Enumerable.Range(0, count)
            .Select(i => new SegmentRecord { Start = i * size, End = (i + 1) * size, PersistedOffset = i < 500 ? (i + 1) * size : i * size })
            .ToList();
        var manager = SegmentManager.FromSnapshot(records);
        Assert.True(manager.TryAcquire(out var pending, out _)); // 500. segment Active olur
        Assert.NotNull(pending);

        var map = manager.GetMap();

        Assert.Equal(SegmentManager.MaxMapEntries, map.Count);
        AssertMapCoversExactly(map, count * size);
        Assert.Equal(500 * size, map.Sum(static m => m.Done));
        Assert.Equal(SegmentSnapshotState.Completed, map[0].State);
        Assert.Contains(map, static m => m.State == SegmentSnapshotState.Active); // Active içeren birleşik giriş Active sayılır
        Assert.Equal(SegmentSnapshotState.Pending, map[^1].State);
    }

    [Fact]
    public void Map_is_empty_when_total_is_unknown_and_single_when_known()
    {
        Assert.Empty(SegmentManager.CreateSingle(null).GetMap());
        var single = SegmentManager.CreateSingle(5000).GetMap();
        Assert.Single(single);
        Assert.Equal(5000, single[0].Length);
    }

    [Fact]
    public async Task Engine_progress_carries_segment_map_that_finishes_completed()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 4L * 1024 * 1024, BytesPerSecond = 2 * 1024 * 1024 });
        var items = new List<DownloadProgress>();

        var result = await new DownloadEngine(FastOptions()).DownloadAsync(
            new DownloadRequest { Uri = server.FileUri, Connections = 4, OutputPath = Path.Combine(_dir, "map.bin"), HttpVersion = HttpVersionPreference.Http11 },
            new ListProgress(items));

        Assert.Equal(server.ExpectedSha256Hex, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(result.FilePath))).ToLowerInvariant());
        List<DownloadProgress> copy;
        lock (items)
        {
            copy = [.. items];
        }

        Assert.NotEmpty(copy);
        Assert.All(copy.Where(static p => p.SegmentMap.Count > 0), p => AssertMapCoversExactly(p.SegmentMap, 4L * 1024 * 1024));
        Assert.Contains(copy, static p => p.SegmentMap.Count > 0 && p.SegmentMap.Any(static s => s.State == SegmentSnapshotState.Active));
        var last = copy[^1];
        Assert.All(last.SegmentMap, static s => Assert.Equal(SegmentSnapshotState.Completed, s.State));
        Assert.Equal(4L * 1024 * 1024, last.SegmentMap.Sum(static s => s.Done));
    }

    [Fact]
    public async Task Engine_progress_reports_rate_limit_counter_with_429_server()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
        {
            Size = 8L * 1024 * 1024,
            BytesPerSecond = 4 * 1024 * 1024,
            MaxConcurrentRequests = 3,
        });
        var items = new List<DownloadProgress>();

        var result = await new DownloadEngine(FastOptions()).DownloadAsync(
            new DownloadRequest { Uri = server.FileUri, Connections = 8, OutputPath = Path.Combine(_dir, "rl.bin"), HttpVersion = HttpVersionPreference.Http11 },
            new ListProgress(items));

        Assert.True(result.RateLimitCount > 0);
        lock (items)
        {
            Assert.True(items.Max(static p => p.RateLimits) > 0, "ilerleme olaylarında 429 sayacı hiç artmadı");
            Assert.True(items[^1].RateLimits >= 1);
            Assert.True(items[^1].Retries >= 0 && items[^1].Stalls >= 0);
        }
    }

    // ---- hata kataloğu ----

    [Fact]
    public void Every_error_code_has_message_and_defined_action()
    {
        foreach (var code in Enum.GetValues<BoltFetchErrorCode>())
        {
            var info = ErrorCatalog.Get(code);
            Assert.False(string.IsNullOrWhiteSpace(info.Message), $"{code}: mesaj yok");
            Assert.True(Enum.IsDefined(info.Action), $"{code}: eylem tanımsız");
            if (info.Action != SuggestedAction.None)
            {
                Assert.False(string.IsNullOrWhiteSpace(info.ActionLabel), $"{code}: eylem etiketi yok");
            }
        }
    }

    [Fact]
    public void Every_suggested_action_has_label_except_none()
    {
        foreach (var action in Enum.GetValues<SuggestedAction>())
        {
            Assert.Equal(action == SuggestedAction.None, string.IsNullOrEmpty(ErrorCatalog.LabelOf(action)));
        }
    }

    [Theory]
    [InlineData(BoltFetchErrorCode.RateLimited, SuggestedAction.RetryWithFewerConnections, "Daha az bağlantıyla devam et")]
    [InlineData(BoltFetchErrorCode.RemoteFileChanged, SuggestedAction.RestartFromScratch, "Baştan indir")]
    [InlineData(BoltFetchErrorCode.DiskFull, SuggestedAction.FreeDiskSpace, null)]
    public void Key_codes_map_to_expected_actions(BoltFetchErrorCode code, SuggestedAction action, string? label)
    {
        var info = ErrorCatalog.Get(code);
        Assert.Equal(action, info.Action);
        if (label is not null)
        {
            Assert.Equal(label, info.ActionLabel);
        }
    }

    [Theory]
    [InlineData(401, SuggestedAction.ReenterCredentials, "401")]
    [InlineData(403, SuggestedAction.CheckUrl, "403")]
    [InlineData(404, SuggestedAction.CheckUrl, "404")]
    [InlineData(429, SuggestedAction.RetryWithFewerConnections, "429")]
    [InlineData(503, SuggestedAction.Retry, "503")]
    [InlineData(418, SuggestedAction.Retry, "418")]
    public void Http_status_gives_status_specific_message(int status, SuggestedAction action, string contains)
    {
        var info = ErrorCatalog.Get(BoltFetchErrorCode.HttpStatus, status);
        Assert.Equal(action, info.Action);
        Assert.Contains(contains, info.Message);
        Assert.False(string.IsNullOrWhiteSpace(ErrorCatalog.Get(BoltFetchErrorCode.HttpStatus).Message));
    }

    // ---- ayarlar ----

    private sealed class XorProtector : ISecretProtector
    {
        public int ProtectCalls { get; private set; }

        public byte[] Protect(byte[] plain)
        {
            ProtectCalls++;
            return [.. plain.Select(static b => (byte)(b ^ 0x5A))];
        }

        public byte[] Unprotect(byte[] protectedData) => [.. protectedData.Select(static b => (byte)(b ^ 0x5A))];
    }

    private sealed class FailingProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plain) => plain;

        public byte[] Unprotect(byte[] protectedData) => throw new CryptographicException("başka kullanıcı");
    }

    private string SettingsPath => Path.Combine(_dir, "cfg", "settings.json");

    private static AppSettings Sample() => new()
    {
        DefaultFolder = @"C:\Downloads\BF",
        DefaultConnections = 6,
        MaxConcurrentDownloads = 5,
        HostConnectionBudget = 12,
        GlobalSpeedLimitBytesPerSecond = 2_000_000,
        GlobalSpeedLimitEnabled = true,
        ProxyMode = ProxyMode.Manual,
        ProxyAddress = "http://127.0.0.1:8080",
        ProxyUser = "proxy-kullanici-xyz",
        ProxyPassword = "p@rola-gizli-123",
        HttpVersion = HttpVersionPreference.Http11,
        UserAgent = "Test/1.0",
        ComputeHash = true,
    };

    [Fact]
    public void Settings_round_trip_preserves_values_including_proxy_credentials()
    {
        var store = new SettingsStore(SettingsPath, new XorProtector());
        store.Save(Sample());

        var loaded = new SettingsStore(SettingsPath, new XorProtector()).Load();

        Assert.Null(loaded.Warning);
        var s = loaded.Settings;
        Assert.Equal(@"C:\Downloads\BF", s.DefaultFolder);
        Assert.Equal(6, s.DefaultConnections);
        Assert.Equal(5, s.MaxConcurrentDownloads);
        Assert.Equal(12, s.HostConnectionBudget);
        Assert.Equal(2_000_000, s.GlobalSpeedLimitBytesPerSecond);
        Assert.True(s.GlobalSpeedLimitEnabled);
        Assert.Equal(ProxyMode.Manual, s.ProxyMode);
        Assert.Equal("http://127.0.0.1:8080", s.ProxyAddress);
        Assert.Equal("proxy-kullanici-xyz", s.ProxyUser);
        Assert.Equal("p@rola-gizli-123", s.ProxyPassword);
        Assert.False(s.ProxyCredentialsUnavailable);
        Assert.Equal(HttpVersionPreference.Http11, s.HttpVersion);
        Assert.Equal("Test/1.0", s.UserAgent);
        Assert.True(s.ComputeHash);
    }

    [Fact]
    public void Settings_file_has_no_plaintext_proxy_user_or_password()
    {
        var protector = new XorProtector();
        new SettingsStore(SettingsPath, protector).Save(Sample());

        var text = File.ReadAllText(SettingsPath);
        var raw = File.ReadAllBytes(SettingsPath);

        Assert.True(protector.ProtectCalls > 0);
        Assert.DoesNotContain("p@rola-gizli-123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("proxy-kullanici-xyz", text, StringComparison.Ordinal);
        Assert.DoesNotContain("gizli", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ProxyPassword", text, StringComparison.Ordinal);
        Assert.Contains("ProtectedProxyCredentials", text, StringComparison.Ordinal);
        Assert.Equal(-1, raw.AsSpan().IndexOf("p@rola-gizli-123"u8));
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public void Settings_without_protector_do_not_save_credentials_and_flag_it()
    {
        var store = new SettingsStore(SettingsPath, protector: null, disableDefaultProtector: true);
        var saved = store.Save(Sample());

        var text = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain("p@rola-gizli-123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("proxy-kullanici-xyz", text, StringComparison.Ordinal);
        Assert.True(saved.ProxyCredentialsUnavailable);

        var loaded = new SettingsStore(SettingsPath, null, disableDefaultProtector: true).Load().Settings;
        Assert.True(loaded.ProxyCredentialsUnavailable);
        Assert.Null(loaded.ProxyPassword);
        Assert.Null(loaded.ProxyUser);
        Assert.Equal(6, loaded.DefaultConnections); // diğer ayarlar korunur
    }

    [Fact]
    public void Settings_undecryptable_credentials_give_empty_password_and_flag()
    {
        new SettingsStore(SettingsPath, new XorProtector()).Save(Sample());

        var loaded = new SettingsStore(SettingsPath, new FailingProtector()).Load();

        Assert.Null(loaded.Settings.ProxyPassword);
        Assert.Null(loaded.Settings.ProxyUser);
        Assert.True(loaded.Settings.ProxyCredentialsUnavailable);
        Assert.Equal(ProxyMode.Manual, loaded.Settings.ProxyMode);
    }

    [Theory]
    [InlineData("{ bozuk json")]
    [InlineData("{\"FormatVersion\": 99, \"DefaultConnections\": 7}")]
    [InlineData("null")]
    [InlineData("{\"FormatVersion\":1,\"ProxyMode\":\"Saçma\"}")]
    public void Settings_corrupt_or_unsupported_file_is_backed_up_and_defaults_returned(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, content);

        var loaded = new SettingsStore(SettingsPath, new XorProtector()).Load();

        Assert.NotNull(loaded.Warning);
        Assert.Equal(8, loaded.Settings.DefaultConnections);
        Assert.False(File.Exists(SettingsPath));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(SettingsPath)!, "settings.json.bad-*"));
    }

    [Fact]
    public void Settings_missing_file_gives_defaults_without_warning()
    {
        var loaded = new SettingsStore(SettingsPath, new XorProtector()).Load();

        Assert.Null(loaded.Warning);
        Assert.Equal(8, loaded.Settings.DefaultConnections);
        Assert.Equal(3, loaded.Settings.MaxConcurrentDownloads);
        Assert.Equal(8, loaded.Settings.HostConnectionBudget);
        Assert.False(loaded.Settings.GlobalSpeedLimitEnabled);
        Assert.Equal(ProxyMode.System, loaded.Settings.ProxyMode);
    }

    [Fact]
    public void Settings_legacy_default_is_migrated_and_an_explicit_v2_four_survives()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """{"FormatVersion":1,"DefaultConnections":4,"HostConnectionBudget":12}""");
        var store = new SettingsStore(SettingsPath, new XorProtector());

        var loaded = store.Load();
        Assert.Null(loaded.Warning);
        Assert.Equal(8, loaded.Settings.DefaultConnections);
        Assert.Equal(12, loaded.Settings.HostConnectionBudget);
        using (var json = JsonDocument.Parse(File.ReadAllText(SettingsPath)))
        {
            Assert.Equal(2, json.RootElement.GetProperty("FormatVersion").GetInt32());
            Assert.Equal(8, json.RootElement.GetProperty("DefaultConnections").GetInt32());
        }

        loaded.Settings.DefaultConnections = 4;
        store.Save(loaded.Settings);
        Assert.Equal(4, store.Load().Settings.DefaultConnections);
    }

    [Theory]
    [InlineData(6, 6)]
    [InlineData(0, AppSettings.MinConnections)]
    [InlineData(99, AppSettings.MaxConnections)]
    public void Settings_legacy_connection_choices_are_retained_and_clamped(int stored, int expected)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, $$"""{"FormatVersion":1,"DefaultConnections":{{stored}}}""");

        var loaded = new SettingsStore(SettingsPath, new XorProtector()).Load();

        Assert.Null(loaded.Warning);
        Assert.Equal(expected, loaded.Settings.DefaultConnections);
    }

    [Fact]
    public void Settings_values_are_clamped_to_limits()
    {
        var s = new AppSettings
        {
            DefaultConnections = 999,
            MaxConcurrentDownloads = 0,
            HostConnectionBudget = -5,
            GlobalSpeedLimitBytesPerSecond = 3,
            GlobalSpeedLimitEnabled = true,
            UserAgent = "UA\r\nInjected: evil",
        }.Normalize();

        Assert.Equal(AppSettings.MaxConnections, s.DefaultConnections);
        Assert.Equal(AppSettings.MinConcurrentDownloads, s.MaxConcurrentDownloads);
        Assert.Equal(AppSettings.MinHostBudget, s.HostConnectionBudget);
        Assert.Equal(AppSettings.MinSpeedLimit, s.GlobalSpeedLimitBytesPerSecond);
        Assert.DoesNotContain('\r', s.UserAgent!);
        Assert.DoesNotContain('\n', s.UserAgent!);

        var off = new AppSettings { GlobalSpeedLimitEnabled = true, GlobalSpeedLimitBytesPerSecond = null }.Normalize();
        Assert.False(off.GlobalSpeedLimitEnabled);
        Assert.Equal(1, new AppSettings { DefaultConnections = 0 }.Normalize().DefaultConnections);
        Assert.Equal(20, new AppSettings { MaxConcurrentDownloads = 500 }.Normalize().MaxConcurrentDownloads);
        Assert.Equal(64, new AppSettings { HostConnectionBudget = 500 }.Normalize().HostConnectionBudget);
    }

    [Fact]
    public void Settings_proxy_userinfo_in_address_is_moved_to_protected_credentials()
    {
        var s = new AppSettings { ProxyMode = ProxyMode.Manual, ProxyAddress = "http://u:secretpw@127.0.0.1:8080" };
        new SettingsStore(SettingsPath, new XorProtector()).Save(s);

        var text = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain("secretpw", text, StringComparison.Ordinal);
        Assert.DoesNotContain("u:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("@", text, StringComparison.Ordinal);

        var loaded = new SettingsStore(SettingsPath, new XorProtector()).Load().Settings;
        Assert.Equal("http://127.0.0.1:8080/", loaded.ProxyAddress);
        Assert.Equal("u", loaded.ProxyUser);
        Assert.Equal("secretpw", loaded.ProxyPassword);
        Assert.True(loaded.CreateProxySettings().HasCredentials);

        // Açık kullanıcı/parola adresteki bilgiden önceliklidir.
        var explicitCreds = new AppSettings { ProxyMode = ProxyMode.Manual, ProxyAddress = "http://a:b@h:1", ProxyUser = "x", ProxyPassword = "y" }.Normalize();
        Assert.Equal("x", explicitCreds.ProxyUser);
        Assert.Equal("y", explicitCreds.ProxyPassword);
        Assert.DoesNotContain("@", explicitCreds.ProxyAddress, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_validate_rejects_bad_manual_proxy_and_accepts_good_one()
    {
        Assert.Single(new AppSettings { ProxyMode = ProxyMode.Manual, ProxyAddress = "not a url" }.Validate());
        Assert.Single(new AppSettings { ProxyMode = ProxyMode.Manual, ProxyAddress = "ftp://x:21" }.Validate());
        Assert.Single(new AppSettings { ProxyMode = ProxyMode.Manual, ProxyAddress = null }.Validate());
        Assert.Empty(new AppSettings { ProxyMode = ProxyMode.Manual, ProxyAddress = "http://127.0.0.1:3128" }.Validate());
        Assert.Empty(new AppSettings { ProxyMode = ProxyMode.System, ProxyAddress = "saçma" }.Validate());

        var proxy = Sample().CreateProxySettings();
        Assert.Equal(ProxyMode.Manual, proxy.Mode);
        Assert.True(proxy.HasCredentials);
        Assert.Equal(ProxyMode.None, new AppSettings { ProxyMode = ProxyMode.None }.CreateProxySettings().Mode);
    }

    [Fact]
    public void Settings_save_does_not_persist_credentials_when_proxy_mode_is_not_manual()
    {
        var s = Sample();
        s.ProxyMode = ProxyMode.System;

        new SettingsStore(SettingsPath, new XorProtector()).Save(s);

        var text = File.ReadAllText(SettingsPath);
        Assert.DoesNotContain("ProtectedProxyCredentials\": \"", text, StringComparison.Ordinal);
        var loaded = new SettingsStore(SettingsPath, new XorProtector()).Load().Settings;
        Assert.Null(loaded.ProxyUser);
        Assert.Null(loaded.ProxyPassword);
    }

    [Fact]
    public async Task Settings_apply_live_values_to_manager()
    {
        var manager = NewManager();
        var s = new AppSettings { MaxConcurrentDownloads = 7, HostConnectionBudget = 11, GlobalSpeedLimitEnabled = true, GlobalSpeedLimitBytesPerSecond = 500_000 };

        s.ApplyTo(manager);

        Assert.Equal(7, manager.MaxConcurrentDownloads);
        Assert.Equal(11, manager.HostConnectionBudget);
        Assert.Equal(500_000, manager.GlobalMaxBytesPerSecond);
        s.GlobalSpeedLimitEnabled = false;
        s.ApplyTo(manager);
        Assert.Null(manager.GlobalMaxBytesPerSecond);
        await Task.CompletedTask;
    }

    // ---- silme sonucu / Mark-of-the-Web / nihai URL ----

    private async Task<(DownloadManager Manager, DownloadItem Item, MockDownloadServer Server)> CompleteOneAsync(MockServerOptions options, string folder, string? queueName = null)
    {
        var server = await MockDownloadServer.StartAsync(options);
        var manager = NewManager();
        manager.Start();
        var item = manager.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = Folder(folder),
            Connections = 2,
            HttpVersion = HttpVersionPreference.Http11,
        });
        await WaitUntilAsync(() => manager.Get(item.Id)?.State == DownloadState.Completed, "tamamlanma");
        return (manager, manager.Get(item.Id)!, server);
    }

    [Fact]
    public async Task Remove_with_files_reports_locked_file_and_still_removes_item()
    {
        var (manager, item, server) = await CompleteOneAsync(new MockServerOptions { Size = 256 * 1024 }, "locked");
        await using var _ = server;
        Assert.True(File.Exists(item.FinalPath));

        RemoveResult result;
        using (new FileStream(item.FinalPath!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await manager.RemoveWithResultAsync(item.Id, deleteFiles: true);
        }

        Assert.True(result.Removed);
        Assert.Contains(item.FinalPath!, result.FailedPaths);
        Assert.Null(manager.Get(item.Id));
        Assert.True(File.Exists(item.FinalPath)); // kilit kalkınca hâlâ duruyor: gerçekten silinmemişti
    }

    [Fact]
    public async Task Remove_with_files_returns_no_failures_when_everything_is_deleted()
    {
        var (manager, item, server) = await CompleteOneAsync(new MockServerOptions { Size = 128 * 1024 }, "clean");
        await using var _ = server;

        var result = await manager.RemoveWithResultAsync(item.Id, deleteFiles: true);

        Assert.True(result.Removed);
        Assert.Empty(result.FailedPaths);
        Assert.False(File.Exists(item.FinalPath));
        Assert.False((await manager.RemoveWithResultAsync(item.Id, deleteFiles: true)).Removed); // artık yok
    }

    [Fact]
    public async Task Completed_download_gets_mark_of_the_web_without_query_or_userinfo()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // ADS yalnız Windows/NTFS
        }

        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 128 * 1024 });
        var output = Path.Combine(_dir, "motw.bin");
        var uri = new Uri(server.FileUri + "?token=gizli-token#frag");

        var result = await new DownloadEngine(FastOptions()).DownloadAsync(
            new DownloadRequest { Uri = uri, Connections = 2, OutputPath = output, HttpVersion = HttpVersionPreference.Http11 });

        Assert.DoesNotContain(result.Warnings, static w => w.Contains("Zone.Identifier", StringComparison.Ordinal));
        var ads = File.ReadAllText(result.FilePath + ":Zone.Identifier");
        Assert.StartsWith("[ZoneTransfer]", ads, StringComparison.Ordinal);
        Assert.Contains("ZoneId=3", ads, StringComparison.Ordinal);
        Assert.Contains($"HostUrl={server.FileUri.GetLeftPart(UriPartial.Path)}", ads, StringComparison.Ordinal);
        Assert.DoesNotContain("gizli-token", ads, StringComparison.Ordinal);
        Assert.DoesNotContain("frag", ads, StringComparison.Ordinal);
    }

    [Fact]
    public void Mark_of_the_web_content_strips_userinfo_query_and_fragment()
    {
        var content = MarkOfTheWeb.BuildContent(new Uri("https://user:pw@example.com:8443/a/b.zip?sig=abc#x"));

        Assert.Equal("[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com:8443/a/b.zip\r\n", content);
    }

    [Fact]
    public async Task Redirected_download_exposes_final_url_and_validator_but_final_url_is_not_persisted()
    {
        var (manager, item, server) = await CompleteOneAsync(
            new MockServerOptions { Size = 256 * 1024, RedirectStatusCode = 302, RedirectHops = 2 }, "redir");
        await using var _ = server;

        Assert.NotNull(item.FinalUrl);
        Assert.NotEqual(item.Url.AbsoluteUri, item.FinalUrl!.AbsoluteUri);
        Assert.Equal(ResumeValidatorKind.StrongETag, item.ValidatorKind);
        await manager.FlushAsync();

        var queueText = File.ReadAllText(Path.Combine(_dir, "state", "queue.json"));
        Assert.DoesNotContain(item.FinalUrl.AbsoluteUri, queueText, StringComparison.Ordinal);
        Assert.Contains("StrongETag", queueText, StringComparison.Ordinal);

        // yeniden yüklemede FinalUrl yok, doğrulayıcı var
        await manager.DisposeAsync();
        var reloaded = new DownloadManager(new DownloadManagerOptions { QueueFilePath = Path.Combine(_dir, "state", "queue.json"), DisableDefaultSecretProtector = true });
        _managers.Add(reloaded);
        var again = Assert.Single(reloaded.Items);
        Assert.Null(again.FinalUrl);
        Assert.Equal(ResumeValidatorKind.StrongETag, again.ValidatorKind);
    }

    // ---- revize 1 ----

    private async Task<(DownloadManager Manager, DownloadItem Item)> FailWith404Async(MockDownloadServer server, string folder)
    {
        var manager = NewManager();
        manager.Start();
        var item = manager.Add(new AddDownloadRequest
        {
            Uri = new Uri(server.BaseUri, "/yok-boyle-bir-dosya"),
            TargetFolder = Folder(folder),
            Connections = 2,
            HttpVersion = HttpVersionPreference.Http11,
        });
        await WaitUntilAsync(() => manager.Get(item.Id)?.State == DownloadState.Failed, "başarısız durum");
        return (manager, manager.Get(item.Id)!);
    }

    [Fact]
    public async Task Http_status_is_kept_on_failed_item_and_persisted_and_maps_to_check_url()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var (manager, item) = await FailWith404Async(server, "http404");

        Assert.Equal(BoltFetchErrorCode.HttpStatus, item.ErrorCode);
        Assert.Equal(404, item.HttpStatus);
        Assert.Equal(SuggestedAction.CheckUrl, ErrorCatalog.Get(item.ErrorCode!.Value, item.HttpStatus).Action);

        await manager.FlushAsync();
        await manager.DisposeAsync();
        var reloaded = new DownloadManager(new DownloadManagerOptions { QueueFilePath = Path.Combine(_dir, "state", "queue.json"), DisableDefaultSecretProtector = true });
        _managers.Add(reloaded);
        Assert.Equal(404, Assert.Single(reloaded.Items).HttpStatus);
    }

    [Fact]
    public async Task Undefined_error_code_in_queue_file_loads_as_unknown_and_catalog_does_not_throw()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 64 * 1024 });
        var (manager, _) = await FailWith404Async(server, "undef");
        await manager.FlushAsync();
        await manager.DisposeAsync();
        var queuePath = Path.Combine(_dir, "state", "queue.json");
        var text = File.ReadAllText(queuePath);
        Assert.Contains("\"ErrorCode\": \"HttpStatus\"", text, StringComparison.Ordinal);
        File.WriteAllText(queuePath, text.Replace("\"ErrorCode\": \"HttpStatus\"", "\"ErrorCode\": 99", StringComparison.Ordinal));

        var reloaded = new DownloadManager(new DownloadManagerOptions { QueueFilePath = queuePath, DisableDefaultSecretProtector = true });
        _managers.Add(reloaded);

        Assert.Equal(BoltFetchErrorCode.Unknown, Assert.Single(reloaded.Items).ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(ErrorCatalog.Get((BoltFetchErrorCode)99).Message));
        Assert.False(string.IsNullOrWhiteSpace(ErrorCatalog.Get((BoltFetchErrorCode)(-5), 404).Message));
    }

    [Fact]
    public async Task Remove_with_files_reports_skipped_paths_when_another_item_shares_the_path()
    {
        var (manager, item, server) = await CompleteOneAsync(new MockServerOptions { Size = 128 * 1024 }, "shared");
        await using var _ = server;
        await manager.FlushAsync();
        await manager.DisposeAsync();
        var queuePath = Path.Combine(_dir, "state", "queue.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(queuePath))!;
        var items = json["Items"]!.AsArray();
        var copy = System.Text.Json.Nodes.JsonNode.Parse(items[0]!.ToJsonString())!;
        copy["Id"] = Guid.NewGuid().ToString();
        items.Add(copy);
        File.WriteAllText(queuePath, json.ToJsonString());
        var reloaded = new DownloadManager(new DownloadManagerOptions { QueueFilePath = queuePath, DisableDefaultSecretProtector = true });
        _managers.Add(reloaded);

        var result = await reloaded.RemoveWithResultAsync(item.Id, deleteFiles: true);

        Assert.True(result.Removed);
        Assert.Empty(result.FailedPaths);
        Assert.Contains(item.FinalPath!, result.SkippedPaths);
        Assert.False(string.IsNullOrWhiteSpace(result.SkippedReason));
        Assert.True(File.Exists(item.FinalPath));
    }

    [Fact]
    public async Task Remove_with_files_reports_skipped_paths_when_journal_belongs_to_another_url()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 4L * 1024 * 1024, BytesPerSecond = 512 * 1024 });
        var manager = NewManager();
        manager.Start();
        var item = manager.Add(new AddDownloadRequest
        {
            Uri = server.FileUri,
            TargetFolder = Folder("otherjournal"),
            Connections = 1,
            HttpVersion = HttpVersionPreference.Http11,
        });
        await WaitUntilAsync(() => manager.Get(item.Id) is { State: DownloadState.Downloading, FinalPath: not null, PersistedBytes: > 0 }, "ilerleme");
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(item.Id));
        var finalPath = manager.Get(item.Id)!.FinalPath!;
        var metaPath = ResumeJournal.MetaPathFor(finalPath);
        Assert.True(File.Exists(metaPath));
        var meta = File.ReadAllText(metaPath);
        Assert.Contains(server.FileUri.AbsoluteUri, meta.Replace("\\/", "/"), StringComparison.Ordinal);
        File.WriteAllText(metaPath, meta.Replace(server.FileUri.AbsoluteUri, "http://baska.example/x.bin").Replace(server.FileUri.AbsoluteUri.Replace("/", "\\/"), "http:\\/\\/baska.example\\/x.bin"));

        var result = await manager.RemoveWithResultAsync(item.Id, deleteFiles: true);

        Assert.True(result.Removed);
        Assert.Contains(metaPath, result.SkippedPaths);
        Assert.False(string.IsNullOrWhiteSpace(result.SkippedReason));
        Assert.True(File.Exists(metaPath)); // başkasının journal'ına dokunulmadı
    }

    [Fact]
    public void Settings_unparsable_proxy_address_with_credentials_is_never_written_in_plain_text()
    {
        foreach (var mode in new[] { ProxyMode.System, ProxyMode.None, ProxyMode.Manual })
        {
            var path = Path.Combine(_dir, "cfg-" + mode, "settings.json");
            new SettingsStore(path, new XorProtector()).Save(new AppSettings { ProxyMode = mode, ProxyAddress = "kullanici:sifre123@proxy:8080" });

            var text = File.ReadAllText(path);
            Assert.DoesNotContain("sifre123", text, StringComparison.Ordinal);
            Assert.DoesNotContain("@", text, StringComparison.Ordinal);
        }

        // Elle olmayan modda geçersiz adres tamamen atılır; geçerli adres korunur.
        Assert.Null(new AppSettings { ProxyMode = ProxyMode.System, ProxyAddress = "saçma adres" }.Normalize().ProxyAddress);
        Assert.Equal("http://h:1/", new AppSettings { ProxyMode = ProxyMode.System, ProxyAddress = "http://h:1/" }.Normalize().ProxyAddress);
    }

    [Fact]
    public async Task Progress_map_done_sum_equals_persisted_bytes_in_every_report()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 4L * 1024 * 1024, BytesPerSecond = 2 * 1024 * 1024 });
        var items = new List<DownloadProgress>();

        await new DownloadEngine(FastOptions()).DownloadAsync(
            new DownloadRequest { Uri = server.FileUri, Connections = 4, OutputPath = Path.Combine(_dir, "sum.bin"), HttpVersion = HttpVersionPreference.Http11 },
            new ListProgress(items));

        lock (items)
        {
            var withMap = items.Where(static p => p.SegmentMap.Count > 0).ToList();
            Assert.NotEmpty(withMap);
            Assert.All(withMap, static p => Assert.Equal(p.PersistedBytes, p.SegmentMap.Sum(static s => s.Done)));
        }
    }
}
