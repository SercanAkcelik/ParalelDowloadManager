using Pdm.Integration;
using Pdm.Migration;
using Pdm.Queue;
using Pdm.Settings;

namespace Pdm.Tests;

/// <summary>
/// Faz 29: BoltFetch → PDM ad değişikliği geçişi. Tüm testler geçici bir LOCALAPPDATA kökü ve sahte kayıt depoları kullanır;
/// gerçek kullanıcı klasörüne ya da kayıt defterine dokunmaz.
/// </summary>
public sealed class Phase29Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PdmBench", "phase29-tests", Guid.NewGuid().ToString("N"));

    public Phase29Tests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Legacy => Path.Combine(_root, LegacyNames.DataDirectory);

    private string Current => Path.Combine(_root, DataDirectoryMigration.CurrentDirectoryName);

    private void SeedLegacy()
    {
        Directory.CreateDirectory(Path.Combine(Legacy, "tools", "ffmpeg"));
        Directory.CreateDirectory(Path.Combine(Legacy, "tools", "yt-dlp"));
        Directory.CreateDirectory(Path.Combine(Legacy, "empty"));
        File.WriteAllText(Path.Combine(Legacy, "settings.json"), "{\"a\":1}");
        File.WriteAllText(Path.Combine(Legacy, "theme.json"), "{\"theme\":\"dark\"}");
        File.WriteAllBytes(Path.Combine(Legacy, "queue.json"), [0xEF, 0xBB, 0xBF, 1, 2, 3, 4, 5]);
        File.WriteAllBytes(Path.Combine(Legacy, "tools", "ffmpeg", "ffmpeg.exe"), Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray());
        File.WriteAllBytes(Path.Combine(Legacy, "tools", "yt-dlp", "yt-dlp.exe"), [9, 8, 7]);
    }

    private static Dictionary<string, byte[]> Snapshot(string directory) =>
        Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(
                p => Path.GetRelativePath(directory, p),
                p => File.Exists(p) ? File.ReadAllBytes(p) : []);

    [Fact]
    public void Legacy_folder_is_copied_byte_for_byte_and_left_untouched()
    {
        SeedLegacy();
        var before = Snapshot(Legacy);

        var result = DataDirectoryMigration.Run(_root);

        Assert.Equal(DataMigrationStatus.Migrated, result.Status);
        Assert.Null(result.Error);
        var copied = Snapshot(Current);
        Assert.Equal(before.Keys.Order(), copied.Keys.Order());
        foreach (var (name, bytes) in before)
        {
            Assert.Equal(bytes, copied[name]);
        }

        Assert.True(Directory.Exists(Path.Combine(Current, "empty")));
        Assert.Equal(before.Keys.Order(), Snapshot(Legacy).Keys.Order());
        Assert.Empty(Directory.EnumerateDirectories(_root, DataDirectoryMigration.TempPrefix + "*"));
    }

    [Fact]
    public void Existing_current_folder_is_never_touched()
    {
        SeedLegacy();
        Directory.CreateDirectory(Current);
        File.WriteAllText(Path.Combine(Current, "settings.json"), "yeni");

        var result = DataDirectoryMigration.Run(_root);

        Assert.Equal(DataMigrationStatus.NotNeeded, result.Status);
        Assert.Equal("yeni", File.ReadAllText(Path.Combine(Current, "settings.json")));
        Assert.False(File.Exists(Path.Combine(Current, "queue.json")));
    }

    [Fact]
    public void Missing_legacy_folder_does_not_create_current_folder()
    {
        var result = DataDirectoryMigration.Run(_root);

        Assert.Equal(DataMigrationStatus.NotNeeded, result.Status);
        Assert.False(Directory.Exists(Current));
    }

    [Fact]
    public void Failed_copy_leaves_no_current_folder_and_no_temp_and_retries_next_time()
    {
        SeedLegacy();
        var locked = Path.Combine(Legacy, "tools", "ffmpeg", "ffmpeg.exe");
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = DataDirectoryMigration.Run(_root);

            Assert.Equal(DataMigrationStatus.Failed, result.Status);
            Assert.False(string.IsNullOrEmpty(result.Error));
            Assert.False(Directory.Exists(Current));
            Assert.Empty(Directory.EnumerateDirectories(_root, DataDirectoryMigration.TempPrefix + "*"));
        }

        Assert.Equal(DataMigrationStatus.Migrated, DataDirectoryMigration.Run(_root).Status);
        Assert.Equal(Snapshot(Legacy).Keys.Order(), Snapshot(Current).Keys.Order());
    }

    [Fact]
    public void Running_twice_changes_nothing()
    {
        SeedLegacy();
        Assert.Equal(DataMigrationStatus.Migrated, DataDirectoryMigration.Run(_root).Status);
        File.WriteAllText(Path.Combine(Current, "settings.json"), "değişti");
        var afterFirst = Snapshot(Current);

        Assert.Equal(DataMigrationStatus.NotNeeded, DataDirectoryMigration.Run(_root).Status);

        var afterSecond = Snapshot(Current);
        Assert.Equal(afterFirst.Keys.Order(), afterSecond.Keys.Order());
        Assert.All(afterFirst, kv => Assert.Equal(kv.Value, afterSecond[kv.Key]));
    }

    [Fact]
    public void Sweep_removes_only_stale_unlocked_temp_folders_with_exact_name()
    {
        string Temp() => Path.Combine(_root, DataDirectoryMigration.TempPrefix + Guid.NewGuid().ToString("N"));
        var old = TimeSpan.FromMinutes(5) + DataDirectoryMigration.StaleTempAge;
        var stale = Temp();
        var fresh = Temp();
        var locked = Temp();
        var userFolder = Path.Combine(_root, DataDirectoryMigration.TempPrefix + "kullanici-verisi");
        foreach (var d in new[] { stale, fresh, locked, userFolder })
        {
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "x"), "x");
        }

        foreach (var d in new[] { stale, locked, userFolder })
        {
            Directory.SetCreationTimeUtc(d, DateTime.UtcNow - old);
        }

        using (new FileStream(Path.Combine(locked, DataDirectoryMigration.LockFileName), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            DataDirectoryMigration.Run(_root);
        }

        Assert.False(Directory.Exists(stale));
        Assert.True(Directory.Exists(fresh));
        Assert.True(Directory.Exists(locked));
        Assert.True(File.Exists(Path.Combine(userFolder, "x")));
    }

    [Fact]
    public void File_symlinks_are_copied_by_content_and_dangling_ones_fail_the_migration()
    {
        SeedLegacy();
        var outside = Path.Combine(_root, "outside.json");
        File.WriteAllText(outside, "hedef içerik");
        var link = Path.Combine(Legacy, "linked.json");
        try
        {
            File.CreateSymbolicLink(link, outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return; // sembolik bağlantı yetkisi yok (Geliştirici Modu kapalı): ortam sınırı
        }

        Assert.Equal(DataMigrationStatus.Migrated, DataDirectoryMigration.Run(_root).Status);
        Assert.Equal("hedef içerik", File.ReadAllText(Path.Combine(Current, "linked.json")));

        Directory.Delete(Current, recursive: true);
        File.Delete(outside);
        var result = DataDirectoryMigration.Run(_root);
        Assert.Equal(DataMigrationStatus.Failed, result.Status);
        Assert.False(Directory.Exists(Current));
        Assert.Empty(Directory.EnumerateDirectories(_root, DataDirectoryMigration.TempPrefix + "*"));
    }

    [Fact]
    public void Legacy_instance_guard_detects_old_mutex_unless_current_one_exists()
    {
        var legacyName = "Local\\PdmTestLegacy." + Guid.NewGuid().ToString("N");
        var currentName = "Local\\PdmTestCurrent." + Guid.NewGuid().ToString("N");
        Assert.False(LegacyInstanceGuard.IsLegacyRunning(legacyName, currentName));
        using var legacy = LegacyInstanceGuard.TryHold(legacyName);
        Assert.NotNull(legacy);
        Assert.True(LegacyInstanceGuard.IsLegacyRunning(legacyName, currentName));
        using var current = new Mutex(false, currentName);
        Assert.False(LegacyInstanceGuard.IsLegacyRunning(legacyName, currentName));
    }

    [Fact]
    public void Default_locations_use_the_new_folder_name()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(local, "PDM", "queue.json"), DownloadManager.DefaultQueuePath());
        Assert.Equal(Path.Combine(local, "PDM", "settings.json"), SettingsStore.DefaultPath());
        Assert.Equal(Path.Combine(local, "PDM", "native-host"), BrowserRegistration.DefaultManifestDirectory());
        Assert.Equal("PDM", StartupRegistration.ValueName);
        Assert.Equal("com.pdm.host", Pdm.NativeMessaging.BrowserExtension.HostName);
    }

    // ---- tarayıcı köprüsü ----

    private BrowserRegistration NewRegistration(FakeRegistry registry, bool hostExists)
    {
        var host = Path.Combine(_root, "PDM.NativeHost.exe");
        if (hostExists)
        {
            File.WriteAllBytes(host, [1]);
        }

        return new BrowserRegistration(registry, Path.Combine(_root, "manifests"), host);
    }

    private static void SeedLegacyKeys(FakeRegistry registry)
    {
        foreach (var key in BrowserRegistration.LegacyRegistryKeyPaths)
        {
            registry.Keys[key] = @"C:\eski\com.boltfetch.host.json";
        }
    }

    [Fact]
    public void Legacy_bridge_keys_are_replaced_by_new_registration()
    {
        var registry = new FakeRegistry();
        SeedLegacyKeys(registry);
        var registration = NewRegistration(registry, hostExists: true);
        Directory.CreateDirectory(Path.Combine(_root, "manifests"));
        var oldJson = Path.Combine(_root, "manifests", "com.boltfetch.host.json");
        var oldFirefoxJson = Path.Combine(_root, "manifests", "com.boltfetch.host.firefox.json");
        File.WriteAllText(oldJson, "{}");
        File.WriteAllText(oldFirefoxJson, "{}");

        Assert.Null(registration.MigrateLegacyRegistration());

        Assert.Equal(BrowserRegistrationState.Registered, registration.GetState());
        Assert.All(BrowserRegistration.LegacyRegistryKeyPaths, key => Assert.Null(registry.GetDefaultValue(key)));
        Assert.False(File.Exists(oldJson));
        Assert.False(File.Exists(oldFirefoxJson));
        Assert.Equal(registration.ManifestPath, registry.Keys[@"Software\Google\Chrome\NativeMessagingHosts\com.pdm.host"]);
        Assert.Equal(registration.ManifestPath, registry.Keys[@"Software\Microsoft\Edge\NativeMessagingHosts\com.pdm.host"]);
        Assert.Equal(registration.FirefoxManifestPath, registry.Keys[@"Software\Mozilla\NativeMessagingHosts\com.pdm.host"]);

        var snapshot = registry.Keys.ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.Null(registration.MigrateLegacyRegistration());
        Assert.Equal(snapshot, registry.Keys);
    }

    [Fact]
    public void Legacy_bridge_keys_stay_when_new_registration_is_impossible()
    {
        var registry = new FakeRegistry();
        SeedLegacyKeys(registry);
        var registration = NewRegistration(registry, hostExists: false);

        Assert.NotNull(registration.MigrateLegacyRegistration());

        Assert.All(BrowserRegistration.LegacyRegistryKeyPaths, key => Assert.NotNull(registry.GetDefaultValue(key)));
        Assert.Equal(BrowserRegistrationState.NotRegistered, registration.GetState());
    }

    [Fact]
    public void Legacy_bridge_is_re_registered_even_when_new_state_already_looks_registered_and_failure_keeps_legacy()
    {
        var registry = new FakeRegistry();
        var registration = NewRegistration(registry, hostExists: true);
        Assert.Null(registration.Register());
        SeedLegacyKeys(registry);
        File.Delete(registration.ManifestPath); // durum Registered değil ama anahtarlar duruyor

        Assert.Null(registration.MigrateLegacyRegistration());
        Assert.True(File.Exists(registration.ManifestPath));
        Assert.Equal(BrowserRegistrationState.Registered, registration.GetState());

        // host exe sonradan kaybolursa Register hata verir ve eski anahtarlar yerinde kalır
        SeedLegacyKeys(registry);
        File.Delete(Path.Combine(_root, "PDM.NativeHost.exe"));
        Assert.NotNull(registration.MigrateLegacyRegistration());
        Assert.All(BrowserRegistration.LegacyRegistryKeyPaths, key => Assert.NotNull(registry.GetDefaultValue(key)));
    }

    [Fact]
    public void Unregister_also_removes_legacy_keys_and_they_are_not_recreated()
    {
        var registry = new FakeRegistry();
        SeedLegacyKeys(registry);
        var registration = NewRegistration(registry, hostExists: true);
        Assert.Null(registration.Register());

        Assert.Null(registration.Unregister());

        Assert.Empty(registry.Keys);
        Assert.Null(registration.MigrateLegacyRegistration());
        Assert.Empty(registry.Keys);
    }

    [Fact]
    public void Without_legacy_keys_bridge_migration_registers_nothing()
    {
        var registry = new FakeRegistry();
        var registration = NewRegistration(registry, hostExists: true);

        Assert.Null(registration.MigrateLegacyRegistration());

        Assert.Empty(registry.Keys);
        Assert.False(Directory.Exists(Path.Combine(_root, "manifests")));
    }

    // ---- başlangıç kaydı ----

    [Fact]
    public void Legacy_run_value_is_removed_and_new_value_written_when_enabled()
    {
        var store = new FakeRunStore();
        store.Values[LegacyNames.RunValueName] = "\"C:\\eski\\BoltFetch.exe\" --minimized";

        Assert.Null(StartupRegistration.Apply(store, enabled: true, @"C:\yeni\PDM.exe"));

        Assert.Null(store.Get(LegacyNames.RunValueName));
        Assert.Equal("\"C:\\yeni\\PDM.exe\" --minimized", store.Get("PDM"));
    }

    [Fact]
    public void Legacy_run_value_is_removed_and_nothing_written_when_disabled()
    {
        var store = new FakeRunStore();
        store.Values[LegacyNames.RunValueName] = "\"C:\\eski\\BoltFetch.exe\" --minimized";

        Assert.Null(StartupRegistration.Apply(store, enabled: false, @"C:\yeni\PDM.exe"));

        Assert.Empty(store.Values);
    }

    [Fact]
    public void Run_value_sync_without_legacy_value_does_not_delete_anything()
    {
        var store = new FakeRunStore();
        Assert.Null(StartupRegistration.Apply(store, enabled: true, @"C:\yeni\PDM.exe"));
        Assert.Null(StartupRegistration.Apply(store, enabled: true, @"C:\yeni\PDM.exe"));
        Assert.DoesNotContain("delete", store.Calls);
    }

    // ---- yt-dlp hazırlık klasörü ----

    [Fact]
    public void Legacy_youtube_staging_folder_is_moved_to_new_name()
    {
        var id = Guid.NewGuid();
        var legacy = Path.Combine(_root, LegacyNames.YouTubeStagingPrefix + id.ToString("N"));
        Directory.CreateDirectory(legacy);
        File.WriteAllBytes(Path.Combine(legacy, "media.mp4.part"), [1, 2, 3]);

        var staging = DownloadManager.YouTubeStagingDirectory(_root, id);

        Assert.Equal(Path.Combine(_root, ".pdm-" + id.ToString("N")), staging);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(Path.Combine(staging, "media.mp4.part")));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Existing_new_youtube_staging_folder_wins_over_legacy_one()
    {
        var id = Guid.NewGuid();
        var legacy = Path.Combine(_root, LegacyNames.YouTubeStagingPrefix + id.ToString("N"));
        var current = Path.Combine(_root, ".pdm-" + id.ToString("N"));
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(current);

        Assert.Equal(current, DownloadManager.YouTubeStagingDirectory(_root, id));
        Assert.True(Directory.Exists(legacy));
    }

    [Fact]
    public void Youtube_staging_without_any_folder_returns_new_name_and_creates_nothing()
    {
        var id = Guid.NewGuid();
        var staging = DownloadManager.YouTubeStagingDirectory(_root, id);

        Assert.EndsWith(".pdm-" + id.ToString("N"), staging);
        Assert.False(Directory.Exists(staging));
    }

    private sealed class FakeRegistry : IBrowserRegistryStore
    {
        public Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetDefaultValue(string subKeyPath) => Keys.GetValueOrDefault(subKeyPath);

        public void SetDefaultValue(string subKeyPath, string value) => Keys[subKeyPath] = value;

        public void DeleteSubKeyTree(string subKeyPath) => Keys.Remove(subKeyPath);
    }

    private sealed class FakeRunStore : IRunValueStore
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Calls { get; } = [];

        public string? Get(string name) => Values.GetValueOrDefault(name);

        public void Set(string name, string value)
        {
            Calls.Add("set");
            Values[name] = value;
        }

        public void Delete(string name)
        {
            Calls.Add("delete");
            Values.Remove(name);
        }
    }
}
