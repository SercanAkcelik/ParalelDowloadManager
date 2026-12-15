namespace BoltFetch.Desktop.Services;

/// <summary>
/// Faz 28 revize 2: <c>App</c>'in bekleyen istek kuyruğu + Pump mantığı (UI iş parçacığı), test edilebilsin diye ayrıldı.
/// Kabul edilmiş ama işlenmemiş istek sayacı (<see cref="Outstanding"/>), onay isteklerinin birbirini ezmesi (yalnız sonuncusu kalır),
/// açık onayın iptali ve yeniden girişsiz sıralı işleme burada. Davranış eski <c>App.Pump</c> ile aynıdır.
/// </summary>
public sealed class PendingRequestPump<T>(Func<T, bool> isSupersedable)
{
    private readonly SupersedingQueue<T> _queue = new(isSupersedable);
    private int _outstanding;
    private bool _pumping;

    /// <summary>Pump çalışabilir mi (pencere/görünüm modeli hazır).</summary>
    public Func<bool> CanRun { get; init; } = static () => true;

    public Func<bool> IsClosing { get; init; } = static () => false;

    /// <summary>Ana pencere bir modal yüzünden devre dışıysa true; <see cref="OnBlocked"/> yeniden deneme zamanlar.</summary>
    public Func<bool> IsBlocked { get; init; } = static () => false;

    public Action OnBlocked { get; init; } = static () => { };

    /// <summary>Kuyruğun başındaki istek şimdilik beklemeli mi (ör. pencere henüz gösterilmedi).</summary>
    public Func<T, bool> MustWait { get; init; } = static _ => false;

    public Action<T> Process { get; init; } = static _ => { };

    /// <summary>Yeni supersedable istek eklenince açık duran eski onayı iptal eder (false → açık yoktu).</summary>
    public Action CancelOpenSupersedable { get; init; } = static () => { };

    public int Outstanding => Volatile.Read(ref _outstanding);

    public int Count => _queue.Count;

    /// <summary>Sayacı koşulsuz artırır (UI iş parçacığından gelen istekler).</summary>
    public void Reserve() => Interlocked.Increment(ref _outstanding);

    /// <summary>Üst sınır altındaysa sayacı artırır (sunucu iş parçacığı); aksi halde false.</summary>
    public bool TryReserve(int max)
    {
        while (true)
        {
            var current = Volatile.Read(ref _outstanding);
            if (current >= max)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref _outstanding, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    public void Release() => Interlocked.Decrement(ref _outstanding);

    /// <summary>Ekler; düşen eski onay istekleri sayaçtan düşülür ve (yeni istek supersedable ise) açık onay iptal edilir. Pump çağırmaz.</summary>
    public void Enqueue(T item)
    {
        var dropped = _queue.Enqueue(item);
        if (dropped > 0)
        {
            Interlocked.Add(ref _outstanding, -dropped);
        }

        if (isSupersedable(item))
        {
            CancelOpenSupersedable();
        }
    }

    /// <summary>İstekleri sırayla işler; yeniden giriş (bir Process modal açıkken) engellidir, yeni gelenler döngüde sırayla işlenir.</summary>
    public void Pump()
    {
        if (!CanRun() || _pumping)
        {
            return;
        }

        _pumping = true;
        try
        {
            while (_queue.Count > 0)
            {
                if (IsClosing())
                {
                    Interlocked.Add(ref _outstanding, -_queue.Count);
                    _queue.Clear();
                    return;
                }

                if (IsBlocked())
                {
                    OnBlocked();
                    return;
                }

                if (MustWait(_queue.Peek()))
                {
                    return;
                }

                var request = _queue.Dequeue();
                Interlocked.Decrement(ref _outstanding);
                Process(request);
            }
        }
        finally
        {
            _pumping = false;
        }
    }
}
