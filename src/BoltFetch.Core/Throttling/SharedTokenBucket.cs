namespace BoltFetch.Throttling;

/// <summary>
/// Tüm worker'ların paylaştığı tek hız kovası. Her çağrı tokenı sırayla rezerve eder (borç modeli):
/// bakiye eksiye düşerse çağıran, borcu kapatacak süre kadar bekler; böylece sıra ve toplam hız adil kalır.
/// </summary>
public sealed class SharedTokenBucket
{
    /// <summary>En küçük patlama: worker'ın düşük hızdaki en küçük okuma boyutu (4 KiB).</summary>
    public const int MinBurstBytes = 4096;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly double _ratePerSecond;
    private readonly double _capacity;
    private double _tokens;
    private long _lastTimestamp;

    public SharedTokenBucket(long bytesPerSecond, TimeProvider? timeProvider = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bytesPerSecond, 0);
        _time = timeProvider ?? TimeProvider.System;
        _ratePerSecond = bytesPerSecond;
        _capacity = Math.Max(bytesPerSecond, MinBurstBytes);
        _tokens = _capacity;
        _lastTimestamp = _time.GetTimestamp();
    }

    public long BytesPerSecond => (long)_ratePerSecond;

    /// <summary>Kova: rate &lt;= 0 veya null ise sınırsız (null döner).</summary>
    public static SharedTokenBucket? Create(long? bytesPerSecond, TimeProvider? timeProvider = null) =>
        bytesPerSecond is > 0 ? new SharedTokenBucket(bytesPerSecond.Value, timeProvider) : null;

    /// <summary>Okunan bayt kadar token harcar; gerekirse hız sınırına uyacak kadar bekler.</summary>
    public async ValueTask ConsumeAsync(int bytes, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes == 0)
        {
            return;
        }

        TimeSpan wait;
        lock (_gate)
        {
            Refill();
            _tokens -= bytes;
            wait = _tokens >= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(-_tokens / _ratePerSecond);
        }

        if (wait <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                _tokens = Math.Min(_capacity, _tokens + bytes); // kullanılmayan rezervasyonu iade et
            }

            throw;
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
