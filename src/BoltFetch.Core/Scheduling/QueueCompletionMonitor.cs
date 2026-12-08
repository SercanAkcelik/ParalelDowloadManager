using BoltFetch.Queue;

namespace BoltFetch.Scheduling;

/// <summary>Aktif çevrimde en az bir indirme tamamlanırsa, aktif öğeler tükendiğinde bir kez bildirir.</summary>
/// <remarks>Çevrim sırasında duraklatılan bir öğe bildirimi engeller. Önceden duraklatılmış öğeler çevrime katılmaz.</remarks>
public sealed class QueueCompletionMonitor : IDisposable
{
    private readonly DownloadManager _manager;
    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _active = [];
    private bool _completedInCycle;
    private bool _pausedInCycle;
    private bool _disposed;

    public QueueCompletionMonitor(DownloadManager manager)
    {
        _manager = manager;
        lock (_gate)
        {
            _manager.ItemChanged += OnItemChanged;
            _manager.ItemRemoved += OnItemRemoved;
            foreach (var item in _manager.Items)
            {
                if (IsActive(item))
                {
                    _active.Add(item.Id);
                }
            }
        }
    }

    public event Action? QueueCompleted;

    private static bool IsActive(DownloadItem item) =>
        item.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading or DownloadState.Pausing;

    private void OnItemChanged(DownloadItem item)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (IsActive(item))
            {
                _active.Add(item.Id);
            }
            else if (_active.Remove(item.Id))
            {
                _completedInCycle |= item.State == DownloadState.Completed;
                _pausedInCycle |= item.State == DownloadState.Paused;
                CheckCompletion();
            }
        }
    }

    private void OnItemRemoved(Guid id)
    {
        lock (_gate)
        {
            if (!_disposed && _active.Remove(id))
            {
                CheckCompletion();
            }
        }
    }

    private void CheckCompletion()
    {
        // Olay teslimi sırasında yönetici yeni bir aktif öğe eklemiş olabilir.
        if (_active.Count != 0 || (!_pausedInCycle && _manager.Items.Any(IsActive)))
        {
            return;
        }

        var notify = _completedInCycle && !_pausedInCycle;
        _completedInCycle = false;
        _pausedInCycle = false;
        if (notify)
        {
            QueueCompleted?.Invoke();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _manager.ItemChanged -= OnItemChanged;
            _manager.ItemRemoved -= OnItemRemoved;
        }
    }
}
