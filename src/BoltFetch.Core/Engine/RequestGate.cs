namespace BoltFetch.Engine;

/// <summary>
/// İndirme içi ortak Retry-After kapısı (Faz 27b). Bir istek 429 alınca YENİ istekler (worker'ların ilk/yeniden denemeleri,
/// URL yenileme re-probe'ları) kapanma süresi dolana kadar bekler; akmakta olan gövdelere dokunulmaz.
/// Süre dolunca kapı "aralıklı" çalışır: yeni istekler TEK TEK ve aralarında en az son Retry-After
/// (yoksa <see cref="DownloadEngineOptions.RateLimitBaseDelay"/>) kadar açılır; bir istek yanıtını başarıyla akıtmaya başlayınca
/// (ya da başarısız olunca) bilet bırakılır ve sıradaki beklemeyi sürdürür. Aralık, biletin verildiği (isteğin gönderildiği) andan ölçülür.
/// <para>
/// Hiç 429 görülmediyse kapı senkron bir no-op'tur (<see cref="AcquireAsync"/> bekletmeden <c>null</c> döner). Aralıklı kip,
/// bekleyen yoksa ve <c>3 × aralık</c> boyunca olay (429/yeni istek) olmadıysa kendiliğinden biter.
/// </para>
/// <para>
/// <see cref="ConcurrencyController"/>'a dokunmaz: yalnız "ne zaman yeni istek atılabilir" kuralını ekler. Tek istisna,
/// <see cref="RecoveryInterval"/>: sunucu Retry-After verdiyse bağlantı sınırının geri kazanım aralığı bu süreye indirilir
/// (sınır her Retry-After süresinde bir artar; 30 sn beklenmez) — yalnız son 429'dan sonra en az bir istek gövde akıtmaya
/// başladıysa (<see cref="NoteStreamStarted"/>) ya da hâlâ akan bir yanıt varsa; kalıcı 429'da hızlandırma yoktur, böylece tek-bağlantı hata serisi ilerler.
/// </para>
/// </summary>
internal sealed class RequestGate(DownloadEngineOptions options)
{
    private static readonly double IdleHorizonFactor = 3;

    private readonly TimeProvider _time = options.TimeProvider;
    private readonly long _origin = options.TimeProvider.GetTimestamp();
    private readonly Lock _lock = new();
    private TimeSpan _closedUntil;
    private TimeSpan _spacing;
    private bool _spacingFromServer;
    private bool _streamedSinceLimit;
    private int _activeBodies;
    private TimeSpan? _lastOpen;
    private TimeSpan _lastEvent;
    private bool _ticketOut;
    private int _waiters;
    private int _opened;
    private TaskCompletionSource _changed = NewSignal();

    /// <summary>Faz 28.2: 429 bilgisinin yazılacağı host belleği (null = yazılmaz).</summary>
    public HostMemory? Hosts { get; set; }

    /// <summary>Bellek kaydına yazılacak etkin bağlantı sınırı (oturum yokken, ör. ilk probe: null → mevcut sınır korunur).</summary>
    public Func<int?>? LimitProvider { get; set; }

    /// <summary>Bu kapının yazdığı kayıt sürümü bildirimi (oturum, geri kazanım artışını yalnız kendi gördüğü sürüme yazar).</summary>
    public Action<Uri, long>? Recorded { get; set; }

    /// <summary>Retry-After kapanışının bitmesine kalan süre (kapalı değilse sıfır). Probe zaman aşımı bu beklemeyi yememeli.</summary>
    public TimeSpan ClosedRemaining
    {
        get
        {
            lock (_lock)
            {
                var now = Now;
                return _closedUntil > now ? _closedUntil - now : TimeSpan.Zero;
            }
        }
    }

    private TimeSpan Now => _time.GetElapsedTime(_origin);

    /// <summary>Aralıklı kipte (kapıdan geçen) bilet verilen istek sayısı; test/teşhis içindir.</summary>
    public int PacedOpens => Volatile.Read(ref _opened);

    /// <summary>
    /// Sunucunun gerçek bir Retry-After değeriyle aralıklı kip sürüyorsa o süre; aksi halde null
    /// (bağlantı sınırı geri kazanımı bu süreyi, varsayılan aralıktan kısaysa, kullanır).
    /// </summary>
    /// <summary>
    /// Bağlantı sınırı geri kazanım aralığı. Son 429'dan sonra gövde akışı başladıysa (ya da şu an akan gövde varsa; başlık değil, ilk pozitif okuma)
    /// ve sunucu Retry-After verdiyse <c>min(varsayılan, Retry-After)</c> (hızlandırılmış). Akış başlamadıysa kalıcı 429'da döngüyü
    /// sürdürmemek için <c>max(varsayılan, son Retry-After)</c>.
    /// </summary>
    public TimeSpan RecoveryInterval(TimeSpan defaultInterval)
    {
        lock (_lock)
        {
            if (!_spacingFromServer || !PacedLocked(Now))
            {
                return defaultInterval;
            }

            return _streamedSinceLimit || _activeBodies > 0
                ? (_spacing < defaultInterval ? _spacing : defaultInterval)
                : (_spacing > defaultInterval ? _spacing : defaultInterval);
        }
    }

    /// <summary>Aralıklı kip şu an geçerli mi (kapalı süre dahil).</summary>
    public bool IsPaced
    {
        get
        {
            lock (_lock)
            {
                return PacedLocked(Now);
            }
        }
    }

    /// <summary>
    /// 429 alındı (bilet bırakılmadan önce, tek yerde hesaplanır). Yeni istekler en az <paramref name="wait"/> süresince kapanır;
    /// kapanma ve aralık en az <see cref="DownloadEngineOptions.RateLimitBaseDelay"/> (Retry-After: 0/eksik sıkı döngü yapmaz) ve en çok
    /// <see cref="DownloadEngineOptions.MaxRetryAfter"/> olur. Aralık = Retry-After (yoksa taban). Eşzamanlı 429'lar en geç kapanma süresini korur.
    /// </summary>
    /// <param name="host">429'u veren yanıtın (yönlendirme sonrası) gerçek adresi; verilirse <see cref="Hosts"/> belleğine yazılır (Faz 28.2).</param>
    public void OnRateLimited(TimeSpan wait, TimeSpan? retryAfter, Uri? host = null)
    {
        if (!options.RetryAfterGate)
        {
            return;
        }

        var floor = options.RateLimitBaseDelay;
        var cap = options.MaxRetryAfter > TimeSpan.Zero && options.MaxRetryAfter >= floor ? options.MaxRetryAfter : TimeSpan.MaxValue;
        wait = wait < floor ? floor : wait > cap ? cap : wait;
        if (retryAfter is { } rawRetryAfter)
        {
            retryAfter = rawRetryAfter > cap ? cap : rawRetryAfter;
        }

        if (host is not null && Hosts is { } hosts)
        {
            var version = hosts.RecordRateLimit(host, LimitProvider?.Invoke(), wait, retryAfter);
            Recorded?.Invoke(host, version);
        }

        lock (_lock)
        {
            _streamedSinceLimit = false;
            var now = Now;
            var until = now + wait;
            if (until > _closedUntil)
            {
                _closedUntil = until;
            }

            var spacing = retryAfter is { } ra && ra > options.RateLimitBaseDelay ? ra : options.RateLimitBaseDelay;
            if (retryAfter is not null || _spacing <= TimeSpan.Zero || !PacedLocked(now))
            {
                _spacing = spacing;
                _spacingFromServer = retryAfter is { } real && real > TimeSpan.Zero;
            }

            _lastEvent = _closedUntil > now ? _closedUntil : now;
        }

        Signal();
    }

    /// <summary>Bir istek yanıtının gövdesini akıtmaya başladı (ilk pozitif okuma): hızlandırılmış bağlantı geri kazanımına izin verir.</summary>
    public void NoteStreamStarted()
    {
        lock (_lock)
        {
            _streamedSinceLimit = true;
            _activeBodies++;
        }
    }

    /// <summary>İlk pozitif okumayla başlayan gövde akışı bitti (başarı, hata ya da iptal).</summary>
    public void NoteStreamEnded()
    {
        lock (_lock)
        {
            if (_activeBodies > 0)
            {
                _activeBodies--;
            }
        }
    }

    /// <summary>Kapı dışında (ör. ilk probe) bir istek sunucuya gitti: aralık bu andan sayılır.</summary>
    public void NoteOpened()
    {
        lock (_lock)
        {
            if (PacedLocked(Now))
            {
                _lastOpen = Now;
                _lastEvent = _lastOpen.Value;
            }
        }
    }

    /// <summary>
    /// Yeni bir istek göndermeden önce çağrılır. Aralıklı kip yoksa hemen <c>null</c> döner. Aksi halde sıra gelince bir bilet verir;
    /// çağıran <see cref="Ticket.Dispose"/> ile (yanıt akmaya başlayınca ya da başarısızlıkta) bırakmalıdır.
    /// </summary>
    public ValueTask<Ticket?> AcquireAsync(CancellationToken ct)
    {
        lock (_lock)
        {
            if (!PacedLocked(Now))
            {
                return new ValueTask<Ticket?>((Ticket?)null);
            }
        }

        return new ValueTask<Ticket?>(AcquireSlowAsync(ct));
    }

    private async Task<Ticket?> AcquireSlowAsync(CancellationToken ct)
    {
        var registered = false;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                Task signal;
                TimeSpan wait;
                lock (_lock)
                {
                    if (registered)
                    {
                        _waiters--;
                        registered = false;
                    }

                    var now = Now;
                    if (!PacedLocked(now))
                    {
                        return null;
                    }

                    if (!_ticketOut)
                    {
                        var earliest = _closedUntil;
                        if (_lastOpen is { } last && last + _spacing > earliest)
                        {
                            earliest = last + _spacing;
                        }

                        if (now >= earliest)
                        {
                            _ticketOut = true;
                            _lastOpen = now;
                            _lastEvent = now;
                            _opened++;
                            return new Ticket(this);
                        }

                        wait = earliest - now;
                    }
                    else
                    {
                        wait = Timeout.InfiniteTimeSpan;
                    }

                    signal = Volatile.Read(ref _changed).Task;
                    _waiters++;
                    registered = true;
                }

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                try
                {
                    if (wait == Timeout.InfiniteTimeSpan)
                    {
                        await signal.WaitAsync(ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await Task.WhenAny(signal, Task.Delay(wait, _time, cts.Token)).ConfigureAwait(false);
                    }
                }
                finally
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (registered)
            {
                lock (_lock)
                {
                    _waiters--;
                }
            }
        }
    }

    private bool PacedLocked(TimeSpan now) =>
        _spacing > TimeSpan.Zero
        && (_ticketOut || _waiters > 0 || now < _closedUntil
            || now - _lastEvent < TimeSpan.FromTicks((long)(_spacing.Ticks * IdleHorizonFactor)));

    private void Release()
    {
        lock (_lock)
        {
            if (!_ticketOut)
            {
                return;
            }

            _ticketOut = false;
            var now = Now;
            if (now > _lastEvent)
            {
                _lastEvent = now;
            }
        }

        Signal();
    }

    private void Signal() => Interlocked.Exchange(ref _changed, NewSignal()).TrySetResult();

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Aralıklı kipte bir isteğin sırası; bırakılınca sıradaki istek (aralık dolunca) geçer. Tekrar bırakmak zararsızdır.</summary>
    public sealed class Ticket : IDisposable
    {
        private RequestGate? _gate;

        internal Ticket(RequestGate gate) => _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
