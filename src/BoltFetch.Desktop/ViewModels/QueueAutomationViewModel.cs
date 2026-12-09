using BoltFetch.Queue;
using BoltFetch.Scheduling;
using BoltFetch.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>Komutlar ve zamanlayıcı bildirimleri UI iş parçacığında çalışır. Yönetici olayları UI kuyruğuna aktarılır.</summary>
public sealed partial class QueueAutomationViewModel : ObservableObject, IDisposable
{
    private readonly DownloadManager _manager;
    private readonly Action<Action> _post;
    private readonly QueueCompletionMonitor _monitor;
    private readonly PowerCountdown _countdown;
    private readonly QueueScheduler _scheduler;
    private readonly IExecutionStateGuard _guard;
    private bool _preventSleep;
    private bool _disposed;
    private int _scheduleVersion;
    private QueueSchedule? _schedule;
    private bool _scheduleEnabled;
    private Task _scheduledPause = Task.CompletedTask;

    public QueueAutomationViewModel(DownloadManager manager, AppSettings settings, TimeProvider uiTime,
        TimeZoneInfo zone, Action<Action> post, IPowerActions power, IExecutionStateGuard guard)
    {
        _manager = manager;
        _post = post;
        _guard = guard;
        _completionAction = settings.OnQueueComplete;
        _countdown = new PowerCountdown(uiTime, power);
        _countdown.Tick += OnCountdownTick;
        _monitor = new QueueCompletionMonitor(manager);
        _monitor.QueueCompleted += OnQueueCompleted;
        _scheduler = new QueueScheduler(uiTime, new QueueSchedule(null, null, ScheduleDays.None), zone,
            () => ApplyScheduleTransition(start: true), () => ApplyScheduleTransition(start: false), enabled: false);
        _manager.ItemChanged += OnQueueItemChanged;
        _manager.ItemRemoved += OnQueueItemRemoved;
    }

    public sealed record ActionChoice(QueueCompletionAction Value, string Label);

    public IReadOnlyList<ActionChoice> CompletionActions { get; } =
    [
        new(QueueCompletionAction.None, "Hiçbiri"),
        new(QueueCompletionAction.ExitApp, "Çık"),
        new(QueueCompletionAction.Sleep, "Uyku"),
        new(QueueCompletionAction.Shutdown, "Kapat"),
    ];

    public event Action<QueueCompletionAction>? CompletionActionChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletionWarning))]
    [NotifyPropertyChangedFor(nameof(CountdownMessage))]
    [NotifyPropertyChangedFor(nameof(CompletionStatusText))]
    [NotifyPropertyChangedFor(nameof(CompletionIndicatorText))]
    private QueueCompletionAction _completionAction;

    /// <summary>Durum çubuğu göstergesi: eylem yoksa null, aksi halde "Bitince: {Label}".</summary>
    public string? CompletionStatusText => CompletionAction != QueueCompletionAction.None
        && CompletionActions.FirstOrDefault(c => c.Value == CompletionAction) is { } choice
            ? "Bitince: " + choice.Label
            : null;

    /// <summary>Durum çubuğunda tek gösterge: Uyku/Kapat iken uyarı metni, Çık iken durum metni.</summary>
    public string? CompletionIndicatorText => CompletionAction is QueueCompletionAction.Sleep or QueueCompletionAction.Shutdown
        ? CompletionWarning
        : CompletionStatusText;

    /// <summary>Zamanlayıcı açık mı (ayarlardan; durum çubuğu göstergesi).</summary>
    public bool ScheduleEnabled => _scheduleEnabled;

    [RelayCommand]
    private void SetCompletionAction(QueueCompletionAction value)
    {
        if (Enum.IsDefined(value))
        {
            CompletionAction = value;
        }
    }

    [ObservableProperty]
    private int _remainingSeconds;

    public string? CompletionWarning => CompletionAction switch
    {
        QueueCompletionAction.Sleep => "Kuyruk tamamlanınca bilgisayar uykuya geçecek.",
        QueueCompletionAction.Shutdown => "Kuyruk tamamlanınca bilgisayar kapanacak.",
        _ => null,
    };

    public string? CountdownMessage => CompletionAction switch
    {
        QueueCompletionAction.ExitApp => "BoltFetch kapanacak.",
        QueueCompletionAction.Sleep => "Bilgisayar uykuya geçecek.",
        QueueCompletionAction.Shutdown => "Bilgisayar kapanacak.",
        _ => null,
    };

    partial void OnCompletionActionChanged(QueueCompletionAction value)
    {
        CancelCountdown();
        CompletionActionChanged?.Invoke(value);
    }

    [RelayCommand]
    public void CancelCountdown() => _countdown.Cancel();

    public void ApplyScheduleSettings(AppSettings settings)
    {
        var schedule = new QueueSchedule(settings.ScheduleStart, settings.ScheduleStop, settings.Days);
        if (_schedule != schedule || _scheduleEnabled != settings.ScheduleEnabled)
        {
            var enabledChanged = _scheduleEnabled != settings.ScheduleEnabled;
            _schedule = schedule;
            _scheduleEnabled = settings.ScheduleEnabled;
            _scheduleVersion++;
            _scheduler.Update(schedule, _scheduleEnabled);
            if (enabledChanged)
            {
                OnPropertyChanged(nameof(ScheduleEnabled));
            }
        }

        _preventSleep = settings.PreventSleepWhileDownloading;
        RefreshSleepGuard();
    }

    private async void ApplyScheduleTransition(bool start)
    {
        var version = ++_scheduleVersion;
        await _scheduledPause;
        if (_disposed || version != _scheduleVersion)
        {
            return;
        }

        if (start)
        {
            _manager.ResumeAll();
        }
        else
        {
            _scheduledPause = _manager.PauseAllAsync(allowProgressLoss: true);
            try
            {
                await _scheduledPause;
            }
            finally
            {
                _scheduledPause = Task.CompletedTask;
            }
        }
    }

    private void OnQueueCompleted() => _post(() =>
    {
        if (!_disposed && !HasActiveQueueItems())
        {
            _countdown.Start(CompletionAction);
        }
    });

    private void OnQueueItemChanged(DownloadItem item) => _post(() =>
    {
        if (_disposed)
        {
            return;
        }

        if (IsQueueActive(item))
        {
            CancelCountdown();
        }

        RefreshSleepGuard();
    });

    private void OnQueueItemRemoved(Guid _) => _post(() =>
    {
        if (!_disposed)
        {
            RefreshSleepGuard();
        }
    });

    private void OnCountdownTick()
    {
        if (_countdown.RemainingSeconds == 0 && HasActiveQueueItems())
        {
            // Son tick ile güç eylemi arasında, UI olayı henüz iletilmemiş yeni bir indirme olabilir.
            CancelCountdown();
        }

        RemainingSeconds = _countdown.RemainingSeconds;
    }

    private bool HasActiveQueueItems() => _manager.Items.Any(IsQueueActive);

    private static bool IsQueueActive(DownloadItem item) => item.IsActive || item.State == DownloadState.Queued;

    private void RefreshSleepGuard() =>
        _guard.SetBusy(_preventSleep && _manager.Items.Any(static item => item.IsActive));

    public Task PendingPause => _scheduledPause;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _manager.ItemChanged -= OnQueueItemChanged;
        _manager.ItemRemoved -= OnQueueItemRemoved;
        _scheduler.Dispose();
        _monitor.Dispose();
        _countdown.Dispose();
        RemainingSeconds = 0;
        _guard.Dispose();
    }
}
