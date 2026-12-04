namespace BoltFetch.Engine;

/// <summary>
/// Eşzamanlı aktif bağlantı sınırı (uyarlamalı): worker'lar segment almadan önce yuva alır. Sınır 429 sonrası düşürülür,
/// uzun süre 429 gelmezse yavaşça geri artırılır. Sınır düşünce çalışan istekler kesilmez; yeni yuva/steal sınırı aşamaz.
/// </summary>
internal sealed class ConcurrencyGate(int max)
{
    private readonly Lock _gate = new();
    private readonly List<TaskCompletionSource> _waiters = [];
    private int _limit = Math.Max(1, max);
    private int _inUse;

    public int Max { get; } = Math.Max(1, max);

    public int Limit
    {
        get { lock (_gate) { return _limit; } }
    }

    public async Task EnterAsync(CancellationToken ct)
    {
        while (true)
        {
            TaskCompletionSource tcs;
            lock (_gate)
            {
                if (_inUse < _limit)
                {
                    _inUse++;
                    return;
                }

                tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add(tcs);
            }

            try
            {
                await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                lock (_gate) { _waiters.Remove(tcs); }
                throw;
            }
        }
    }

    public void Leave()
    {
        lock (_gate)
        {
            _inUse--;
            WakeAllLocked();
        }
    }

    /// <summary>Sınırı yarıya indirir (en az 1). Değiştiyse true.</summary>
    public bool TryReduce()
    {
        lock (_gate)
        {
            var next = Math.Max(1, _limit / 2);
            if (next == _limit)
            {
                return false;
            }

            _limit = next;
            return true;
        }
    }

    /// <summary>Sınırı 1 artırır (en çok başlangıç değeri). Değiştiyse true.</summary>
    public bool TryIncrease()
    {
        lock (_gate)
        {
            if (_limit >= Max)
            {
                return false;
            }

            _limit++;
            WakeAllLocked();
            return true;
        }
    }

    private void WakeAllLocked()
    {
        foreach (var w in _waiters)
        {
            w.TrySetResult();
        }

        _waiters.Clear();
    }
}
