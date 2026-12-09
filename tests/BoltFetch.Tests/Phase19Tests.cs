using System.Threading.Channels;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Scheduling;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;
using Microsoft.Extensions.Time.Testing;

namespace BoltFetch.Tests;

[Collection("Queue")]
public sealed class Phase19Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase19", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Older_settings_keep_schedule_defaults(int version)
    {
        Directory.CreateDirectory(_dir);
        var store = NewSettingsStore();
        File.WriteAllText(store.Path, $$"""{"FormatVersion":{{version}},"DefaultConnections":4}""");

        var result = store.Load();

        Assert.Null(result.Warning);
        Assert.False(result.Settings.ScheduleEnabled);
        Assert.Null(result.Settings.ScheduleStart);
        Assert.Null(result.Settings.ScheduleStop);
        Assert.Equal(ScheduleDays.All, result.Settings.Days);
        Assert.Equal(QueueCompletionAction.None, result.Settings.OnQueueComplete);
        Assert.True(result.Settings.PreventSleepWhileDownloading);
    }

    [Theory]
    [InlineData(QueueCompletionAction.Sleep)]
    [InlineData(QueueCompletionAction.Shutdown)]
    public void Settings_round_trip_schedule_and_completion_action(QueueCompletionAction action)
    {
        var store = NewSettingsStore();
        var saved = store.Save(new AppSettings
        {
            ScheduleEnabled = true,
            ScheduleStart = new TimeOnly(23, 0),
            ScheduleStop = new TimeOnly(2, 0),
            Days = ScheduleDays.Monday | ScheduleDays.Friday,
            OnQueueComplete = action,
            PreventSleepWhileDownloading = false,
        });

        var result = store.Load();

        Assert.Null(result.Warning);
        var loaded = result.Settings;
        Assert.True(loaded.ScheduleEnabled);
        Assert.Equal(saved.ScheduleStart, loaded.ScheduleStart);
        Assert.Equal(saved.ScheduleStop, loaded.ScheduleStop);
        Assert.Equal(saved.Days, loaded.Days);
        Assert.Equal(action, loaded.OnQueueComplete);
        Assert.False(loaded.PreventSleepWhileDownloading);
    }

    [Fact]
    public void Settings_validate_enabled_schedule_and_normalize_undefined_enums()
    {
        var settings = new AppSettings { ScheduleEnabled = true, Days = ScheduleDays.None };
        Assert.Contains("En az bir gün seçin", settings.Validate());
        settings.Days = ScheduleDays.Monday;
        Assert.Single(settings.Validate());
        settings.ScheduleStart = new TimeOnly(8, 0);
        Assert.Empty(settings.Validate());

        settings.Days = ScheduleDays.Monday | (ScheduleDays)128;
        settings.OnQueueComplete = (QueueCompletionAction)99;
        settings.Normalize();
        Assert.Equal(ScheduleDays.All, settings.Days);
        Assert.Equal(QueueCompletionAction.None, settings.OnQueueComplete);
    }

    [Fact]
    public void Undefined_persisted_enums_use_defaults_without_losing_other_settings()
    {
        Directory.CreateDirectory(_dir);
        var store = NewSettingsStore();
        File.WriteAllText(store.Path, """{"FormatVersion":2,"Days":128,"OnQueueComplete":99,"ScheduleStart":"08:00:00"}""");

        var result = store.Load();

        Assert.Null(result.Warning);
        Assert.Equal(ScheduleDays.All, result.Settings.Days);
        Assert.Equal(QueueCompletionAction.None, result.Settings.OnQueueComplete);
        Assert.Equal(new TimeOnly(8, 0), result.Settings.ScheduleStart);
    }

    [Fact]
    public void Overnight_stop_belongs_to_the_start_day()
    {
        var schedule = new QueueSchedule(new TimeOnly(23, 0), new TimeOnly(2, 0), ScheduleDays.Monday);
        var mondayStart = Utc(12, 7, 23);
        var tuesdayStop = Utc(12, 8, 2);

        Assert.Equal(new(ScheduleTransitionKind.Start, mondayStart), schedule.Next(mondayStart.AddTicks(-1), TimeZoneInfo.Utc));
        Assert.Equal(new(ScheduleTransitionKind.Stop, tuesdayStop), schedule.Next(mondayStart, TimeZoneInfo.Utc));
        Assert.True(schedule.IsInsideWindow(mondayStart, TimeZoneInfo.Utc));
        Assert.True(schedule.IsInsideWindow(tuesdayStop.AddTicks(-1), TimeZoneInfo.Utc));
        Assert.False(schedule.IsInsideWindow(tuesdayStop, TimeZoneInfo.Utc));
        Assert.False(schedule.IsInsideWindow(Utc(12, 8, 23), TimeZoneInfo.Utc));
        Assert.Equal(new(ScheduleTransitionKind.Start, mondayStart.AddDays(7)), schedule.Next(tuesdayStop, TimeZoneInfo.Utc));
    }

    [Theory]
    [InlineData(ScheduleTransitionKind.Start)]
    [InlineData(ScheduleTransitionKind.Stop)]
    public void Single_transition_skips_unselected_days(ScheduleTransitionKind kind)
    {
        var hour = new TimeOnly(8, 0);
        var schedule = kind == ScheduleTransitionKind.Start
            ? new QueueSchedule(hour, null, ScheduleDays.Friday | ScheduleDays.Monday)
            : new QueueSchedule(null, hour, ScheduleDays.Friday | ScheduleDays.Monday);

        Assert.Equal(new(kind, Utc(12, 7, 8)), schedule.Next(Utc(12, 4, 8), TimeZoneInfo.Utc));
        Assert.False(schedule.IsInsideWindow(Utc(12, 7, 8), TimeZoneInfo.Utc));
        Assert.Null((schedule with { Days = ScheduleDays.None }).Next(Utc(12, 4, 8), TimeZoneInfo.Utc));
    }

    [Fact]
    public void Equal_hours_make_a_full_day_window()
    {
        var hour = new TimeOnly(8, 0);
        var schedule = new QueueSchedule(hour, hour, ScheduleDays.Monday);
        var start = Utc(12, 7, 8);
        var stop = start.AddDays(1);

        Assert.Empty(new AppSettings { ScheduleEnabled = true, ScheduleStart = hour, ScheduleStop = hour }.Validate());
        Assert.False(schedule.IsInsideWindow(start.AddTicks(-1), TimeZoneInfo.Utc));
        Assert.True(schedule.IsInsideWindow(start, TimeZoneInfo.Utc));
        Assert.True(schedule.IsInsideWindow(stop.AddTicks(-1), TimeZoneInfo.Utc));
        Assert.False(schedule.IsInsideWindow(stop, TimeZoneInfo.Utc));
        Assert.Equal(new(ScheduleTransitionKind.Stop, stop), schedule.Next(start, TimeZoneInfo.Utc));
        Assert.Equal(new(ScheduleTransitionKind.Start, stop), (schedule with { Days = ScheduleDays.All }).Next(start, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Spring_gap_moves_transition_to_the_first_valid_instant()
    {
        var zone = CentralEuropeanTestZone();
        var schedule = new QueueSchedule(new TimeOnly(2, 30), new TimeOnly(4, 0), ScheduleDays.Sunday);
        var now = new FakeTimeProvider(Utc(3, 29, 0));
        var firstValid = Utc(3, 29, 1);

        Assert.Equal(new(ScheduleTransitionKind.Start, firstValid), schedule.Next(now.GetUtcNow(), zone));
        Assert.False(schedule.IsInsideWindow(firstValid.AddTicks(-1), zone));
        Assert.True(schedule.IsInsideWindow(firstValid, zone));
    }

    [Fact]
    public void Autumn_overlap_uses_the_earlier_utc_instant_once()
    {
        var zone = CentralEuropeanTestZone();
        var schedule = new QueueSchedule(new TimeOnly(2, 30), null, ScheduleDays.Sunday);
        var now = new FakeTimeProvider(Utc(10, 25, 0));

        Assert.Equal(new(ScheduleTransitionKind.Start, Utc(10, 25, 0, 30)), schedule.Next(now.GetUtcNow(), zone));
        now.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(new(ScheduleTransitionKind.Start, Utc(11, 1, 1, 30)), schedule.Next(now.GetUtcNow(), zone));
    }

    [Theory]
    [InlineData(QueueCompletionAction.Shutdown)]
    [InlineData(QueueCompletionAction.Sleep)]
    [InlineData(QueueCompletionAction.ExitApp)]
    public void Countdown_executes_selected_action_once_after_sixty_seconds(QueueCompletionAction action)
    {
        var time = new FakeTimeProvider();
        var power = new FakePowerActions();
        using var countdown = new PowerCountdown(time, power);
        var ticks = new List<int>();
        countdown.Tick += () => ticks.Add(countdown.RemainingSeconds);

        countdown.Start(action);
        time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(1, countdown.RemainingSeconds);
        Assert.Empty(power.Actions);
        time.Advance(TimeSpan.FromSeconds(1));
        time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(0, countdown.RemainingSeconds);
        Assert.Equal(60, ticks[0]);
        Assert.Equal(0, ticks[^1]);
        Assert.Equal([action], power.Actions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_and_none_prevent_pending_actions(bool useNone)
    {
        var time = new FakeTimeProvider();
        var power = new FakePowerActions();
        using var countdown = new PowerCountdown(time, power);
        countdown.Start(QueueCompletionAction.Shutdown);
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(30, countdown.RemainingSeconds);

        if (useNone)
        {
            countdown.Start(QueueCompletionAction.None);
        }
        else
        {
            countdown.Cancel();
        }

        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(0, countdown.RemainingSeconds);
        Assert.Empty(power.Actions);
    }

    [Fact]
    public void Second_start_replaces_the_pending_action_and_deadline()
    {
        var time = new FakeTimeProvider();
        var power = new FakePowerActions();
        using var countdown = new PowerCountdown(time, power);
        countdown.Start(QueueCompletionAction.Shutdown);
        time.Advance(TimeSpan.FromSeconds(30));
        countdown.Start(QueueCompletionAction.ExitApp);
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Empty(power.Actions);
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal([QueueCompletionAction.ExitApp], power.Actions);
    }

    [Fact]
    public void Cancelling_from_the_final_tick_suppresses_the_action()
    {
        var time = new FakeTimeProvider();
        var power = new FakePowerActions();
        using var countdown = new PowerCountdown(time, power);
        countdown.Tick += () =>
        {
            if (countdown.RemainingSeconds == 0)
            {
                countdown.Cancel();
            }
        };

        countdown.Start(QueueCompletionAction.Shutdown);
        time.Advance(TimeSpan.FromSeconds(60));

        Assert.Empty(power.Actions);
    }

    [Fact]
    public async Task Two_downloads_trigger_one_completion_even_with_a_paused_item_and_rearm_for_a_new_cycle()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions());
        await using var manager = NewManager();
        using var monitor = new QueueCompletionMonitor(manager);
        var time = new FakeTimeProvider();
        var power = new FakePowerActions();
        using var countdown = new PowerCountdown(time, power);
        var firstCycle = new TaskCompletionSource<DownloadState[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondCycle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var paused = manager.Add(Request(server.FileUri, "paused", start: false));
        manager.Add(Request(server.FileUri, "first"));
        manager.Add(Request(server.FileUri, "second"));
        monitor.QueueCompleted += () =>
        {
            countdown.Start(QueueCompletionAction.Shutdown);
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstCycle.TrySetResult([.. manager.Items.Select(item => item.State)]);
            }
            else
            {
                secondCycle.TrySetResult();
            }
        };

        manager.Start();

        Assert.Equal([DownloadState.Paused, DownloadState.Completed, DownloadState.Completed], await firstCycle.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        time.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal([QueueCompletionAction.Shutdown], power.Actions);
        Assert.True(await manager.RemoveAsync(paused.Id, deleteFiles: false));
        Assert.Equal(1, Volatile.Read(ref calls));

        manager.Add(Request(server.FileUri, "third"));
        await secondCycle.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task Pausing_an_active_item_suppresses_completion_until_a_new_cycle_finishes()
    {
        await using var fast = await MockDownloadServer.StartAsync(new MockServerOptions());
        var slowOptions = new MockServerOptions { BytesPerSecond = 16 * 1024 };
        await using var slow = await MockDownloadServer.StartAsync(slowOptions);
        await using var manager = NewManager();
        using var monitor = new QueueCompletionMonitor(manager);
        var first = manager.Add(Request(fast.FileUri, "first"));
        var second = manager.Add(Request(slow.FileUri, "second"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        monitor.QueueCompleted += () => Interlocked.Increment(ref calls);
        manager.ItemChanged += item =>
        {
            if (item.Id != second.Id)
            {
                return;
            }

            switch (item.State)
            {
                case DownloadState.Downloading: started.TrySetResult(); break;
                case DownloadState.Paused: paused.TrySetResult(); break;
                case DownloadState.Completed: completed.TrySetResult(); break;
            }
        };

        manager.Start();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(DownloadState.Completed, manager.Get(first.Id)!.State);
        await manager.PauseAllAsync(allowProgressLoss: true);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, Volatile.Read(ref calls));

        slowOptions.BytesPerSecond = null;
        Assert.True(manager.Resume(second.Id));
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(1, Volatile.Read(ref calls));
    }

    [Theory]
    [InlineData(QueueCompletionAction.None, false, false)]
    [InlineData(QueueCompletionAction.ExitApp, false, false)]
    [InlineData(QueueCompletionAction.Sleep, true, false)]
    [InlineData(QueueCompletionAction.Shutdown, true, false)]
    [InlineData(QueueCompletionAction.Shutdown, true, true)]
    public async Task Desktop_queue_completion_shows_warning_and_runs_or_cancels_the_fake_action(
        QueueCompletionAction action, bool warns, bool cancel)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions());
        await using var manager = NewManager();
        var time = new FakeTimeProvider();
        var power = new FakePowerActions();
        var ui = Channel.CreateUnbounded<Action>();
        using var vm = new QueueAutomationViewModel(manager, new AppSettings { OnQueueComplete = action },
            time, TimeZoneInfo.Utc, work => ui.Writer.TryWrite(work), power, new FakeExecutionStateGuard());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var item = manager.Add(Request(server.FileUri, "desktop"));
        var completionDelivered = false;
        manager.ItemChanged += changed =>
        {
            if (changed.Id == item.Id && changed.State == DownloadState.Completed)
            {
                ui.Writer.TryWrite(() => completionDelivered = true);
            }
        };

        Assert.Equal(warns, vm.CompletionWarning is not null);
        manager.Start();
        while (!completionDelivered)
        {
            (await ui.Reader.ReadAsync(timeout.Token))();
        }

        Assert.Equal(action == QueueCompletionAction.None ? 0 : 60, vm.RemainingSeconds);
        time.Advance(TimeSpan.FromSeconds(30));
        if (cancel)
        {
            vm.CancelCountdownCommand.Execute(null);
            Assert.Equal(0, vm.RemainingSeconds);
        }

        Assert.Empty(power.Actions);
        time.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(0, vm.RemainingSeconds);
        Assert.Equal(action == QueueCompletionAction.None || cancel ? [] : [action], power.Actions);
    }

    [Fact]
    public async Task Desktop_set_completion_action_updates_status_text_and_notifies()
    {
        await using var manager = NewManager();
        using var vm = new QueueAutomationViewModel(manager, new AppSettings(), new FakeTimeProvider(), TimeZoneInfo.Utc,
            work => work(), new FakePowerActions(), new FakeExecutionStateGuard());
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Null(vm.CompletionStatusText);
        vm.SetCompletionActionCommand.Execute(QueueCompletionAction.Sleep);

        Assert.Equal(QueueCompletionAction.Sleep, vm.CompletionAction);
        Assert.Equal("Bitince: Uyku", vm.CompletionStatusText);
        Assert.Contains(nameof(QueueAutomationViewModel.CompletionStatusText), changed);
        vm.SetCompletionActionCommand.Execute(QueueCompletionAction.None);
        Assert.Null(vm.CompletionStatusText);
    }

    [Fact]
    public async Task Desktop_schedule_resumes_and_pauses_the_queue_and_can_be_disabled()
    {
        await using var manager = NewManager();
        var item = manager.Add(Request(new Uri("http://localhost/file"), "schedule", start: false));
        var time = new FakeTimeProvider(Utc(12, 7, 8));
        var settings = new AppSettings
        {
            ScheduleEnabled = true,
            ScheduleStart = new TimeOnly(8, 1),
            ScheduleStop = new TimeOnly(8, 2),
        };
        using var vm = new QueueAutomationViewModel(manager, settings, time, TimeZoneInfo.Utc,
            _ => { }, new FakePowerActions(), new FakeExecutionStateGuard());
        vm.ApplyScheduleSettings(settings);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(DownloadState.Queued, manager.Get(item.Id)!.State);
        time.Advance(TimeSpan.FromMinutes(1));
        await vm.PendingPause;
        Assert.Equal(DownloadState.Paused, manager.Get(item.Id)!.State);

        settings.ScheduleEnabled = false;
        vm.ApplyScheduleSettings(settings);
        time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(DownloadState.Paused, manager.Get(item.Id)!.State);
    }

    [Fact]
    public async Task Desktop_sleep_guard_tracks_downloads_and_live_setting_changes()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { BytesPerSecond = 16 * 1024 });
        await using var manager = NewManager();
        var ui = Channel.CreateUnbounded<Action>();
        var guard = new FakeExecutionStateGuard();
        var settings = new AppSettings();
        using var vm = new QueueAutomationViewModel(manager, settings, new FakeTimeProvider(), TimeZoneInfo.Utc,
            work => ui.Writer.TryWrite(work), new FakePowerActions(), guard);
        vm.ApplyScheduleSettings(settings);
        var item = manager.Add(Request(server.FileUri, "guard"));
        Assert.Empty(guard.Changes);

        manager.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!guard.Busy)
        {
            (await ui.Reader.ReadAsync(timeout.Token))();
        }

        settings.PreventSleepWhileDownloading = false;
        vm.ApplyScheduleSettings(settings);
        settings.PreventSleepWhileDownloading = true;
        vm.ApplyScheduleSettings(settings);
        Assert.Equal([true, false, true], guard.Changes);

        await manager.PauseAsync(item.Id, allowProgressLoss: true);
        while (guard.Busy)
        {
            (await ui.Reader.ReadAsync(timeout.Token))();
        }

        Assert.Equal([true, false, true, false], guard.Changes);
        vm.Dispose();
        Assert.True(guard.Disposed);
    }

    [Fact]
    public void Desktop_schedule_editor_maps_times_days_and_sleep_preference()
    {
        var draft = new AppSettings { ScheduleStart = new TimeOnly(23, 0, 30), Days = ScheduleDays.Monday };
        var editor = new ScheduleSettingsViewModel(draft);
        Assert.Equal("23:00", editor.Start);
        Assert.Empty(editor.Stop);
        Assert.Equal([ScheduleDays.Monday], editor.Days.Where(day => day.Selected).Select(day => day.Day));
        Assert.Null(editor.ApplyTo(draft));
        Assert.Equal(new TimeOnly(23, 0, 30), draft.ScheduleStart);

        editor.Enabled = true;
        editor.Start = string.Empty;
        editor.Stop = "24:00";
        editor.PreventSleep = false;
        Assert.NotNull(editor.ApplyTo(draft));
        Assert.Equal(new TimeOnly(23, 0, 30), draft.ScheduleStart);

        editor.Stop = "02:00";
        editor.Days.Single(day => day.Day == ScheduleDays.Friday).Selected = true;
        Assert.Null(editor.ApplyTo(draft));
        Assert.Empty(draft.Validate());
        Assert.True(draft.ScheduleEnabled);
        Assert.Null(draft.ScheduleStart);
        Assert.Equal(new TimeOnly(2, 0), draft.ScheduleStop);
        Assert.Equal(ScheduleDays.Monday | ScheduleDays.Friday, draft.Days);
        Assert.False(draft.PreventSleepWhileDownloading);
    }

    [Fact]
    public async Task Failed_and_cancelled_queue_does_not_signal_completion()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions());
        await using var manager = NewManager();
        using var monitor = new QueueCompletionMonitor(manager);
        var calls = 0;
        monitor.QueueCompleted += () => Interlocked.Increment(ref calls);
        var cancelled = manager.Add(Request(server.FileUri, "cancelled"));
        Assert.True(await manager.CancelAsync(cancelled.Id));
        var failed = manager.Add(Request(new Uri(server.FileUri, "/missing"), "failed"));
        var failedEvent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.ItemChanged += item =>
        {
            if (item.Id == failed.Id && item.State == DownloadState.Failed)
            {
                failedEvent.TrySetResult();
            }
        };

        manager.Start();
        await failedEvent.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(0, Volatile.Read(ref calls));
    }

    [Fact]
    public void Scheduler_calls_start_and_stop_in_order_and_honors_update_and_dispose()
    {
        var time = new FakeTimeProvider(Utc(12, 7, 8));
        var schedule = new QueueSchedule(new TimeOnly(8, 1), new TimeOnly(8, 3), ScheduleDays.All);
        var calls = new List<ScheduleTransitionKind>();
        using var scheduler = NewScheduler(time, schedule, calls);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([ScheduleTransitionKind.Start], calls);
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal([ScheduleTransitionKind.Start, ScheduleTransitionKind.Stop], calls);

        scheduler.Update(schedule, enabled: false);
        time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(2, calls.Count);
        var newWindow = schedule with { Stop = new TimeOnly(8, 5) };
        scheduler.Update(newWindow, enabled: true);
        scheduler.Update(newWindow, enabled: true);
        Assert.Equal([ScheduleTransitionKind.Start, ScheduleTransitionKind.Stop, ScheduleTransitionKind.Start], calls);

        scheduler.Dispose();
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(3, calls.Count);
    }

    [Theory]
    [InlineData(12, ScheduleTransitionKind.Start)]
    [InlineData(20, ScheduleTransitionKind.Stop)]
    public void Scheduler_applies_only_the_latest_transition_after_a_long_jump(int hour, ScheduleTransitionKind expected)
    {
        var time = new FakeTimeProvider(Utc(12, 7, hour));
        var schedule = new QueueSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), ScheduleDays.All);
        var calls = new List<ScheduleTransitionKind>();
        using var scheduler = NewScheduler(time, schedule, calls);
        Assert.Equal(hour == 12 ? [ScheduleTransitionKind.Start] : Array.Empty<ScheduleTransitionKind>(), calls);
        calls.Clear();

        time.Advance(TimeSpan.FromDays(3));

        Assert.Equal([expected], calls);
    }

    [Fact]
    public void Scheduler_rechecks_within_one_minute_of_a_wall_clock_adjustment()
    {
        var time = new FakeTimeProvider(Utc(12, 7, 8));
        var schedule = new QueueSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), ScheduleDays.All);
        var calls = new List<ScheduleTransitionKind>();
        using var scheduler = NewScheduler(time, schedule, calls);

        time.AdjustTime(Utc(12, 10, 10));
        time.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal([ScheduleTransitionKind.Start], calls);
    }

    private SettingsStore NewSettingsStore() => new(Path.Combine(_dir, "settings.json"), disableDefaultProtector: true);

    private DownloadManager NewManager() => new(new DownloadManagerOptions
    {
        QueueFilePath = Path.Combine(_dir, "queue.json"),
        DisableDefaultSecretProtector = true,
        MaxConcurrentDownloads = 1,
    });

    private AddDownloadRequest Request(Uri uri, string folder, bool start = true) => new()
    {
        Uri = uri,
        TargetFolder = Path.Combine(_dir, folder),
        Connections = 1,
        HttpVersion = HttpVersionPreference.Http11,
        StartImmediately = start,
    };

    private static QueueScheduler NewScheduler(FakeTimeProvider time, QueueSchedule schedule, List<ScheduleTransitionKind> calls) =>
        new(time, schedule, TimeZoneInfo.Utc, () => calls.Add(ScheduleTransitionKind.Start), () => calls.Add(ScheduleTransitionKind.Stop));

    private static DateTimeOffset Utc(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    private static TimeZoneInfo CentralEuropeanTestZone()
    {
        var spring = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday);
        var autumn = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31),
            TimeSpan.FromHours(1), spring, autumn);
        return TimeZoneInfo.CreateCustomTimeZone("Phase19-CET", TimeSpan.FromHours(1), "CET/CEST", "CET", "CEST", [rule]);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeExecutionStateGuard : IExecutionStateGuard
    {
        public List<bool> Changes { get; } = [];
        public bool Busy => Changes.Count > 0 && Changes[^1];
        public bool Disposed { get; private set; }

        public void SetBusy(bool busy)
        {
            if (Busy != busy)
            {
                Changes.Add(busy);
            }
        }
        public void Dispose() => Disposed = true;
    }

    private sealed class FakePowerActions : IPowerActions
    {
        public List<QueueCompletionAction> Actions { get; } = [];

        public void Shutdown() => Actions.Add(QueueCompletionAction.Shutdown);

        public void Sleep() => Actions.Add(QueueCompletionAction.Sleep);

        public void RequestExitApp() => Actions.Add(QueueCompletionAction.ExitApp);
    }
}
