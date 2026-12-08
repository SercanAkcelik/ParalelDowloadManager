namespace BoltFetch.Scheduling;

/// <summary>Haftalık geçişleri çalıştırır. Geri çağrılar zamanlayıcı iş parçacığından da gelebilir.</summary>
public sealed class QueueScheduler : IDisposable
{
    private static readonly TimeSpan RecheckInterval = TimeSpan.FromMinutes(1);
    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _tz;
    private readonly Action _onStart;
    private readonly Action _onStop;
    private readonly ITimer _timer;
    private QueueSchedule _schedule;
    private bool _enabled;
    private bool _disposed;
    private DateTimeOffset _lastCheck;

    public QueueScheduler(TimeProvider time, QueueSchedule schedule, TimeZoneInfo tz, Action onStart, Action onStop, bool enabled = true)
    {
        _time = time;
        _schedule = schedule;
        _tz = tz;
        _onStart = onStart;
        _onStop = onStop;
        _timer = time.CreateTimer(_ => Check(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            Update(schedule, enabled);
        }
        catch
        {
            _timer.Dispose();
            throw;
        }
    }

    public void Update(QueueSchedule schedule, bool enabled)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_schedule == schedule && _enabled == enabled)
            {
                return;
            }

            _schedule = schedule;
            _enabled = enabled;
            if (!_enabled)
            {
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                return;
            }

            _lastCheck = _time.GetUtcNow();
            Arm(_lastCheck);
            if (_schedule.IsInsideWindow(_lastCheck, _tz))
            {
                _onStart();
            }
        }
    }

    private void Check()
    {
        lock (_gate)
        {
            if (!_enabled || _disposed)
            {
                return;
            }

            var now = _time.GetUtcNow();
            var latest = now > _lastCheck ? _schedule.Latest(now, _tz) : null;
            var previousCheck = _lastCheck;
            _lastCheck = now;
            Arm(now);

            if (latest is { } transition && transition.AtUtc > previousCheck)
            {
                var callback = transition.Kind == ScheduleTransitionKind.Start ? _onStart : _onStop;
                callback();
            }
        }
    }

    private void Arm(DateTimeOffset now)
    {
        var delay = _schedule.Next(now, _tz) is { } next ? next.AtUtc - now : RecheckInterval;
        _timer.Change(delay < RecheckInterval ? delay : RecheckInterval, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }
}
