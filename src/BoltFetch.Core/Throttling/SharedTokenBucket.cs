namespace BoltFetch.Throttling;

/// <summary>
/// Tüm worker'ların paylaştığı hız kovası. Her çağrı tokenı sırayla rezerve eder (borç modeli):
/// bakiye eksiye düşerse çağıran, borcu kapatacak süre kadar bekler; böylece sıra ve toplam hız adil kalır.
/// Hız çalışırken <see cref="SetRate"/> ile değiştirilebilir; "sınırsız" (null) bir durumdur, kova her zaman vardır.
/// </summary>
public sealed class SharedTokenBucket
{
    /// <summary>En küçük patlama: worker'ın düşük hızdaki en küçük okuma boyutu (4 KiB).</summary>
    public const int MinBurstBytes = 4096;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private double _ratePerSecond;
    private double _capacity;
    private double _tokens;
    private long _lastTimestamp;
    private volatile bool _limited;
    private CancellationTokenSource _changed = new();

    public SharedTokenBucket(long bytesPerSecond, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bytesPerSecond, 0);
        _time = timeProvider ?? TimeProvider.System;
        ApplyRateLocked(bytesPerSecond);
        _tokens = _capacity;
        _lastTimestamp = _time.GetTimestamp();
    }

    private SharedTokenBucket(TimeProvider? timeProvider)
    {
        _time = timeProvider ?? TimeProvider.System;
        _lastTimestamp = _time.GetTimestamp();
    }

    /// <summary>Başlangıçta sınırsız kova; sonradan <see cref="SetRate"/> ile sınırlanabilir.</summary>
    public static SharedTokenBucket CreateUnlimited(TimeProvider? timeProvider = null) => new(timeProvider);

    /// <summary>Bir hız sınırı uygulanıyor mu (sınırsız değil).</summary>
    public bool IsLimited => _limited;

    /// <summary>Geçerli hız (bayt/sn); sınırsızsa 0.</summary>
    public long BytesPerSecond
    {
        get { lock (_gate) { return _limited ? (long)_ratePerSecond : 0; } }
    }

    /// <summary>Kova: rate &lt;= 0 veya null ise sınırsız (null döner).</summary>
    public static SharedTokenBucket? Create(long? bytesPerSecond, TimeProvider? timeProvider = null) =>
        bytesPerSecond is > 0 ? new SharedTokenBucket(bytesPerSecond.Value, timeProvider) : null;

    /// <summary>
    /// Hızı değiştirir (null = sınırsız). Bekleyen çağıranlar uyandırılıp yeni hıza göre yeniden hesaplar.
    /// Sınırsızdan sınırlıya geçişte patlama (birikmiş token) verilmez; yeni sınır hemen geçerlidir.
    /// </summary>
    public void SetRate(long? bytesPerSecond)
    {
        if (bytesPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytesPerSecond), "Hız pozitif olmalı; sınırsız için null verin.");
        }

        CancellationTokenSource old;
        lock (_gate)
        {
            var wasLimited = _limited;
            if (wasLimited)
            {
                Refill(); // eski hızla biriken token'lar
            }

            _lastTimestamp = _time.GetTimestamp();
            if (bytesPerSecond is { } rate)
            {
                ApplyRateLocked(rate);
                _tokens = wasLimited ? Math.Min(_tokens, _capacity) : 0;
            }
            else
            {
                _limited = false;
                _tokens = 0;
            }

            old = _changed;
            _changed = new CancellationTokenSource();
        }

        old.Cancel();
        old.Dispose(); // iptal edildi; bekleyenler token'ı kendi linked kaynaklarına çoktan kaydettiği için güvenli
    }

    private void ApplyRateLocked(double rate)
    {
        _ratePerSecond = rate;
        _capacity = Math.Max(rate, MinBurstBytes);
        _limited = true;
    }

    /// <summary>Okunan bayt kadar token harcar; gerekirse hız sınırına uyacak kadar bekler (sınırsızsa beklemez).</summary>
    public async ValueTask ConsumeAsync(int bytes, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes == 0)
        {
            return;
        }

        while (true)
        {
            TimeSpan wait;
            CancellationToken changed;
            lock (_gate)
            {
                if (!_limited)
                {
                    return;
                }

                Refill();
                _tokens -= bytes;
                wait = _tokens >= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(-_tokens / _ratePerSecond);
                changed = _changed.Token;
            }

            if (wait <= TimeSpan.Zero)
            {
                return;
            }

            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, changed);
                await Task.Delay(wait, _time, linked.Token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException)
            {
                lock (_gate)
                {
                    _tokens = Math.Min(_capacity, _tokens + bytes); // kullanılmayan rezervasyonu iade et
                }

                cancellationToken.ThrowIfCancellationRequested();
                // Aksi halde hız değişti: yeni hıza göre yeniden rezerve et.
            }
        }
    }

    private void Refill()
    {
        var now = _time.GetTimestamp();
        var elapsed = _time.GetElapsedTime(_lastTimestamp, now);
        _lastTimestamp = now;
        if (elapsed > TimeSpan.Zero)
        {
            _tokens = Math.Min(_capacity, _tokens + elapsed.TotalSeconds * _ratePerSecond);
        }
    }
}
