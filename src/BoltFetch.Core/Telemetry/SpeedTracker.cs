namespace BoltFetch.Telemetry;

/// <summary>
/// Kayan pencere hız ölçümü: toplam, worker başı, medyan worker hızı ve ETA. 100 ms'lik kovalarla çalışır.
/// <see cref="TimeProvider"/> ile test edilebilir; tek kilit (çağrılar küçük ve kısa).
/// </summary>
public sealed class SpeedTracker
{
    private const int BucketMillis = 100;

    private sealed class Series(int bucketCount)
    {
        public readonly long[] Bytes = new long[bucketCount];
        public readonly long[] Index = new long[bucketCount];
        public long FirstTimestamp;
        public long LastTimestamp;
        public bool Started;
    }

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly int _bucketCount;
    private readonly TimeSpan _window;
    private readonly Series _total;
    private readonly Dictionary<int, Series> _workers = [];

    public SpeedTracker(TimeSpan? window = null, TimeProvider? timeProvider = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _window = window ?? TimeSpan.FromSeconds(5);
        _bucketCount = Math.Max(2, (int)(_window.TotalMilliseconds / BucketMillis));
        _total = new Series(_bucketCount);
    }

    /// <summary>Worker <paramref name="workerId"/> için alınan baytı kaydeder.</summary>
    public void Record(int workerId, long bytes)
    {
        if (bytes <= 0)
        {
            return;
        }

        var now = _time.GetTimestamp();
        var idx = BucketIndex(now);
        lock (_gate)
        {
            Add(_total, idx, now, bytes);
            if (!_workers.TryGetValue(workerId, out var series))
            {
                series = new Series(_bucketCount);
                _workers[workerId] = series;
            }

            Add(series, idx, now, bytes);
        }
    }

    /// <summary>Worker'ın hız geçmişini sıfırlar (yeni segmente/bağlantıya geçerken).</summary>
    public void ResetWorker(int workerId)
    {
        lock (_gate) { _workers.Remove(workerId); }
    }

    public double TotalBytesPerSecond
    {
        get
        {
            var now = _time.GetTimestamp();
            lock (_gate) { return Rate(_total, now); }
        }
    }

    public double GetWorkerBytesPerSecond(int workerId)
    {
        var now = _time.GetTimestamp();
        lock (_gate) { return _workers.TryGetValue(workerId, out var s) ? Rate(s, now) : 0; }
    }

    /// <summary>Verilen worker'ların hızlarının medyanı; liste boşsa 0.</summary>
    public double MedianWorkerBytesPerSecond(IReadOnlyCollection<int> workerIds)
    {
        ArgumentNullException.ThrowIfNull(workerIds);
        var now = _time.GetTimestamp();
        var speeds = new List<double>(workerIds.Count);
        lock (_gate)
        {
            foreach (var id in workerIds)
            {
                speeds.Add(_workers.TryGetValue(id, out var s) ? Rate(s, now) : 0);
            }
        }

        return Median(speeds);
    }

    public static double Median(List<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return 0;
        }

        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }

    public static TimeSpan? EstimateEta(long remainingBytes, double bytesPerSecond)
    {
        if (remainingBytes <= 0)
        {
            return TimeSpan.Zero;
        }

        if (bytesPerSecond < 1)
        {
            return null;
        }

        var seconds = remainingBytes / bytesPerSecond;
        return seconds > TimeSpan.MaxValue.TotalSeconds ? null : TimeSpan.FromSeconds(seconds);
    }

    private long BucketIndex(long timestamp) =>
        (long)(_time.GetElapsedTime(0, timestamp).TotalMilliseconds / BucketMillis);

    private static void Add(Series s, long idx, long now, long bytes)
    {
        if (!s.Started)
        {
            s.Started = true;
            s.FirstTimestamp = now;
        }

        s.LastTimestamp = now;
        var slot = (int)(idx % s.Bytes.Length);
        if (s.Index[slot] != idx)
        {
            s.Index[slot] = idx;
            s.Bytes[slot] = 0;
        }

        s.Bytes[slot] += bytes;
    }

    private double Rate(Series s, long now)
    {
        if (!s.Started)
        {
            return 0;
        }

        var nowIdx = BucketIndex(now);
        long sum = 0;
        for (var i = 0; i < s.Bytes.Length; i++)
        {
            var idx = s.Index[i];
            if (s.Bytes[i] > 0 && idx > nowIdx - _bucketCount && idx <= nowIdx)
            {
                sum += s.Bytes[i];
            }
        }

        // Pencereden genç seri için gerçek süreyle böl (en az 1 kova), yoksa hız hep düşük görünür.
        var age = _time.GetElapsedTime(s.FirstTimestamp, now);
        var span = TimeSpan.FromTicks(Math.Min(_window.Ticks, Math.Max(age.Ticks, TimeSpan.FromMilliseconds(BucketMillis).Ticks)));
        return sum / span.TotalSeconds;
    }
}
