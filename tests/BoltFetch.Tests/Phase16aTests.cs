using BoltFetch.Desktop.ViewModels;
using BoltFetch.Queue;
using BoltFetch.Settings;

namespace BoltFetch.Tests;

/// <summary>Faz 16a: tamamlanma penceresi ViewModel'i ve <c>ShowCompletionDialog</c> ayarı.</summary>
public sealed class Phase16aTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bolt-16a-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static DownloadItem Item(string path = @"C:\Downloads\film.mkv", long? bytes = 10 * 1024 * 1024, int seconds = 5) => new()
    {
        Id = Guid.NewGuid(),
        Url = new Uri("https://example.com/film.mkv"),
        TargetFolder = @"C:\Downloads",
        FinalPath = path,
        TotalBytes = bytes,
        State = DownloadState.Completed,
        AddedAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero),
        FinishedAt = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero).AddSeconds(seconds),
    };

    private sealed class Probe
    {
        public bool Exists = true;
        public List<string> Opened = [];
        public List<string> Revealed = [];
        public List<bool> ShowSettings = [];
        public Exception? OpenThrows;

        public CompletionViewModel Create() => new(
            _ => Exists,
            p =>
            {
                if (OpenThrows is not null)
                {
                    throw OpenThrows;
                }

                Opened.Add(p);
            },
            Revealed.Add,
            ShowSettings.Add);
    }

    private static TransferStats Stats(double seconds = 5, long? bytes = 10 * 1024 * 1024) => new(TimeSpan.FromSeconds(seconds), bytes);

    [Fact]
    public void Entry_formats_name_size_path_duration_and_speed()
    {
        var vm = new Probe().Create();
        Assert.True(vm.Add(Item(), Stats()));

        var e = vm.Current!;
        Assert.Equal("film.mkv", e.Name);
        Assert.Equal(@"C:\Downloads\film.mkv", e.FullPath);
        Assert.Contains("MB", e.SizeText);
        Assert.Equal("5 sn", e.DurationText);
        Assert.Contains("MB/sn", e.SpeedText); // 10 MB / 5 sn = 2 MB/sn
        Assert.True(vm.HasDuration);
        Assert.True(vm.HasSpeed);
        Assert.False(vm.HasMultiple);
        Assert.Equal("1/1", vm.CounterText);
    }

    [Fact]
    public void Speed_uses_observed_active_time_not_queue_time()
    {
        // Öğe 1 saat önce eklenmiş olsa da hız etkin süreden (2 sn) hesaplanır.
        var vm = new Probe().Create();
        var item = Item(seconds: 3600);
        vm.Add(item, Stats(seconds: 2, bytes: 4 * 1024 * 1024));

        Assert.Equal("2 sn", vm.Current!.DurationText);
        Assert.StartsWith("2 MB/sn", vm.Current.SpeedText);
    }

    [Fact]
    public void Missing_or_too_short_stats_hide_duration_and_speed()
    {
        var none = new Probe().Create();
        none.Add(Item()); // bu oturumda Running gözlenmedi
        Assert.False(none.HasDuration);
        Assert.False(none.HasSpeed);

        var tooShort = new Probe().Create();
        tooShort.Add(Item(), Stats(seconds: 0.4));
        Assert.False(tooShort.HasDuration);
        Assert.False(tooShort.HasSpeed);

        var noBytes = new Probe().Create();
        noBytes.Add(Item(bytes: null), Stats(bytes: null));
        Assert.True(noBytes.HasDuration);
        Assert.False(noBytes.HasSpeed);
        Assert.Equal("—", noBytes.Current!.SizeText);
    }

    [Fact]
    public void Queue_is_capped_at_50_dropping_oldest_and_counter_stays_correct()
    {
        var vm = new Probe().Create();
        for (var i = 0; i < 55; i++)
        {
            vm.Add(Item($@"C:\d\f{i}.zip"));
        }

        Assert.Equal(CompletionViewModel.MaxEntries, vm.Entries.Count);
        Assert.Equal("f5.zip", vm.Current!.Name); // en eski 5 düştü
        Assert.Equal("1/50", vm.CounterText);

        for (var i = 0; i < 10; i++)
        {
            vm.NextCommand.Execute(null);
        }

        Assert.Equal("f15.zip", vm.Current!.Name);
        vm.Add(Item(@"C:\d\f55.zip")); // gösterilen kayıt aynı kalır
        Assert.Equal("f15.zip", vm.Current!.Name);
        Assert.Equal("10/50", vm.CounterText);
    }

    [Fact]
    public void Item_without_final_path_or_duplicate_is_not_added()
    {
        var vm = new Probe().Create();
        Assert.False(vm.Add(Item() with { FinalPath = null }));
        var item = Item();
        Assert.True(vm.Add(item));
        Assert.False(vm.Add(item));
        Assert.Single(vm.Entries);
    }

    [Fact]
    public void Queue_navigation_and_counter()
    {
        var vm = new Probe().Create();
        vm.Add(Item(@"C:\d\a.zip"));
        Assert.False(vm.NextCommand.CanExecute(null));
        vm.Add(Item(@"C:\d\b.zip"));
        vm.Add(Item(@"C:\d\c.zip"));

        Assert.True(vm.HasMultiple);
        Assert.Equal("1/3", vm.CounterText); // yeni tamamlanma gösterileni değiştirmez
        Assert.Equal("a.zip", vm.Current!.Name);
        Assert.False(vm.PreviousCommand.CanExecute(null));

        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
        Assert.Equal("3/3", vm.CounterText);
        Assert.Equal("c.zip", vm.Current!.Name);
        Assert.False(vm.NextCommand.CanExecute(null));

        vm.PreviousCommand.Execute(null);
        Assert.Equal("b.zip", vm.Current!.Name);
    }

    [Fact]
    public void Open_and_reveal_use_only_the_current_final_path()
    {
        var p = new Probe();
        var vm = p.Create();
        vm.Add(Item(@"C:\d\a.zip"));
        vm.Add(Item(@"C:\d\b.zip"));
        Assert.Empty(p.Opened); // kullanıcı tıklamadan hiçbir şey açılmaz

        vm.NextCommand.Execute(null);
        vm.OpenCommand.Execute(null);
        vm.RevealCommand.Execute(null);

        Assert.Equal([@"C:\d\b.zip"], p.Opened);
        Assert.Equal([@"C:\d\b.zip"], p.Revealed);
        Assert.Null(vm.Warning);
    }

    [Fact]
    public void Missing_file_shows_warning_instead_of_opening()
    {
        var p = new Probe { Exists = false };
        var vm = p.Create();
        vm.Add(Item());

        vm.OpenCommand.Execute(null);
        Assert.NotNull(vm.Warning);
        vm.Warning = null;
        vm.RevealCommand.Execute(null);

        Assert.NotNull(vm.Warning);
        Assert.Empty(p.Opened);
        Assert.Empty(p.Revealed);
    }

    [Fact]
    public void Launch_failure_becomes_warning_and_navigation_clears_it()
    {
        var p = new Probe { OpenThrows = new System.ComponentModel.Win32Exception("ilişkili uygulama yok") };
        var vm = p.Create();
        vm.Add(Item());
        vm.Add(Item(@"C:\d\b.zip"));

        vm.OpenCommand.Execute(null);
        Assert.Contains("ilişkili uygulama yok", vm.Warning);
        vm.NextCommand.Execute(null);
        Assert.Null(vm.Warning);
    }

    [Fact]
    public void Dont_show_again_writes_setting_both_ways()
    {
        var p = new Probe();
        var vm = p.Create();
        vm.Add(Item());

        vm.DontShowAgain = true;
        vm.DontShowAgain = false;

        Assert.Equal([false, true], p.ShowSettings);
    }

    [Fact]
    public void Close_command_raises_event()
    {
        var vm = new Probe().Create();
        var closed = 0;
        vm.CloseRequested += () => closed++;
        vm.CloseCommand.Execute(null);
        Assert.Equal(1, closed);
    }

    // ---- Ayar ----

    [Fact]
    public void ShowCompletionDialog_defaults_to_true()
    {
        Assert.True(new AppSettings().ShowCompletionDialog);
        Assert.True(new AppSettings().Clone().ShowCompletionDialog);
    }

    [Fact]
    public void Settings_file_without_field_loads_true_and_format_stays_2()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{\"FormatVersion\":2,\"DefaultConnections\":6}");

        var loaded = new SettingsStore(path, null, disableDefaultProtector: true).Load();
        Assert.Null(loaded.Warning);
        Assert.True(loaded.Settings.ShowCompletionDialog);
        Assert.Equal(6, loaded.Settings.DefaultConnections);

        new SettingsStore(path, null, disableDefaultProtector: true).Save(loaded.Settings);
        Assert.Contains("\"FormatVersion\": 2", File.ReadAllText(path));
    }

    [Fact]
    public void ShowCompletionDialog_round_trips_both_values()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path, null, disableDefaultProtector: true);

        store.Save(new AppSettings { ShowCompletionDialog = false });
        Assert.False(new SettingsStore(path, null, disableDefaultProtector: true).Load().Settings.ShowCompletionDialog);

        store.Save(new AppSettings { ShowCompletionDialog = true });
        Assert.True(new SettingsStore(path, null, disableDefaultProtector: true).Load().Settings.ShowCompletionDialog);
    }
}
