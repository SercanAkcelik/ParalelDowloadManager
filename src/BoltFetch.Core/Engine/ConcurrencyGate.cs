namespace BoltFetch.Engine;

/// <summary>
/// Eşzamanlı aktif bağlantı sınırı (uyarlamalı): worker'lar segment almadan önce yuva alır. Sınır 429 sonrası düşürülür,
/// uzun süre 429 gelmezse yavaşça geri artırılır. Uyarlamalı düşüşler yalnızca yeni yuvaları sınırlar.
/// </summary>
internal sealed class ConcurrencyGate(int max, int? initialLimit = null)
{
    private readonly Lock _gate = new();
    private readonly List<TaskCompletionSource> _waiters = [];
    private int _limit = Math.Clamp(initialLimit ?? max, 1, Math.Max(1, max));
    private int _userLimit = Math.Clamp(initialLimit ?? max, 1, Math.Max(1, max));
    private int _inUse;
    private int _yielding;

    /// <summary>Tavan (kullanıcının seçebileceği en büyük değer); kullanıcı sınırından ayrıdır.</summary>
    public int Max { get; } = Math.Max(1, max);

    /// <summary>Kullanıcının istediği sınır; 429 sonrası geri artırma bunu aşamaz.</summary>
    public int UserLimit
    {
        get { lock (_gate) { return _userLimit; } }
    }

    /// <summary>
    /// Kullanıcı sınırını ayarlar (1..<see cref="Max"/> arasına kırpılır). Kurallar:
    /// değer değişmediyse hiçbir şey değişmez (aynı değerin tekrarı uyarlamalı düşüşü sıfırlamaz);
    /// değer düşüyorsa etkin sınır yalnızca yeni değerin üstündeyse ona iner (429 ile zaten daha düşükse yükselmez);
    /// değer artıyorsa açık bir kullanıcı isteğidir: etkin sınır yeni değere çıkar (429 gelirse denetleyici yeniden düşürür).
    /// Kullanıcı sınırını aşan worker'lar okuma döngüsündeki güvenli noktada yuvalarını bırakır. Etkin sınır değişmişse true.
    /// </summary>
    public bool SetUserLimit(int value)
    {
        lock (_gate)
        {
            var clamped = Math.Clamp(value, 1, Max);
            if (clamped == _userLimit)
            {
                return false;
            }

            var previous = _limit;
            _limit = clamped < _userLimit ? Math.Min(_limit, clamped) : clamped;
            _userLimit = clamped;
            WakeAllLocked();
            return _limit != previous;
        }
    }

    public int Limit
    {
        get { lock (_gate) { return _limit; } }
    }

    /// <param name="onQueued">Yalnız teşhis için: sıraya ilk girişte (bekleme başlarken) bir kez çağrılır; null = yok.</param>
    public async Task EnterAsync(CancellationToken ct, Action? onQueued = null)
    {
        var notified = false;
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

            if (onQueued is not null && !notified)
            {
                notified = true;
                onQueued();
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

    public bool TryReserveYield()
    {
        if (Volatile.Read(ref _inUse) <= Volatile.Read(ref _userLimit))
        {
            return false;
        }

        lock (_gate)
        {
            // Kapanmakta olan HTTP istekleri Leave'e kadar yuva tutar. Onları yeniden seçme.
            if (_inUse - _yielding <= _userLimit)
            {
                return false;
            }

            _yielding++;
            return true;
        }
    }

    public void Leave(bool yielding = false)
    {
        lock (_gate)
        {
            if (yielding)
            {
                _yielding--;
            }

            _inUse--;
            WakeAllLocked();
        }
    }

    /// <summary>Sınırı gözlenen kapasiteye ya da mevcut sınırın yarısına indirir (en az 1). Değiştiyse true.</summary>
    public bool TryReduce(int? observedCapacity = null)
    {
        lock (_gate)
        {
            var next = Math.Max(1, observedCapacity ?? _limit / 2);
            if (next >= _limit)
            {
                return false;
            }

            // Yalnızca yeni yuvaları sınırla; eldeki yuvaları ve HTTP havuzundaki TCP bağlantılarını açık bırak.
            _limit = next;
            return true;
        }
    }

    /// <summary>Sınırı 1 artırır (en çok kullanıcı sınırı). Değiştiyse true.</summary>
    public bool TryIncrease()
    {
        lock (_gate)
        {
            if (_limit >= _userLimit)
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
