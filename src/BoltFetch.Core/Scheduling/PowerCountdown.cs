using BoltFetch.Settings;

namespace BoltFetch.Scheduling;

/// <summary>Seçilen eylemi 60 saniyelik iptal edilebilir geri sayımın sonunda çağırır.</summary>
public sealed class PowerCountdown : IDisposable
{
    private const int DurationSeconds = 60;
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly IPowerActions _power;
    private readonly ITimer _timer;
    private long _startedAt;
    private long _generation;
    private QueueCompletionAction _action;
    private int _remainingSeconds;
    private bool _disposed;

    public PowerCountdown(TimeProvider time, IPowerActions power)
    {
        _time = time;
        _power = power;
        _timer = time.CreateTimer(_ => Advance(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Başlangıçta, saniye değiştiğinde ve iptalde bildirilir. Bildirim zamanlayıcı iş parçacığından da gelebilir.</summary>
    public event Action? Tick;

    public int RemainingSeconds
    {
        get { lock (_gate) { return _remainingSeconds; } }
    }

    public void Start(QueueCompletionAction action)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (action == QueueCompletionAction.None || !Enum.IsDefined(action))
            {
                Cancel();
                return;
            }

            _generation++;
            _action = action;
            _startedAt = _time.GetTimestamp();
            _remainingSeconds = DurationSeconds;
            _timer.Change(TickInterval, TickInterval);
            Tick?.Invoke();
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var notify = _remainingSeconds != 0;
            _generation++;
            _action = QueueCompletionAction.None;
            _remainingSeconds = 0;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            if (notify)
            {
                Tick?.Invoke();
            }
        }
    }

    private void Advance()
    {
        lock (_gate)
        {
            if (_disposed || _action == QueueCompletionAction.None)
            {
                return;
            }

            var remaining = (int)Math.Clamp(Math.Ceiling(DurationSeconds - _time.GetElapsedTime(_startedAt).TotalSeconds), 0, DurationSeconds);
            if (remaining == _remainingSeconds)
            {
                return;
            }

            _remainingSeconds = remaining;
            if (remaining > 0)
            {
                Tick?.Invoke();
                return;
            }

            var action = _action;
            var generation = _generation;
            _action = QueueCompletionAction.None;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Tick?.Invoke();
            // Son bildirim sırasında da iptal edilebilir veya yeni bir geri sayım başlatılabilir.
            if (_disposed || generation != _generation)
            {
                return;
            }

            switch (action)
            {
                case QueueCompletionAction.ExitApp:
                    _power.RequestExitApp();
                    break;
                case QueueCompletionAction.Sleep:
                    _power.Sleep();
                    break;
                case QueueCompletionAction.Shutdown:
                    _power.Shutdown();
                    break;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _action = QueueCompletionAction.None;
            _remainingSeconds = 0;
            _timer.Dispose();
        }
    }
}
