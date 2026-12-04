namespace BoltFetch.Engine;

public enum WatchdogVerdict
{
    Ok,

    /// <summary>K6(a): StallTimeout boyunca hiç bayt yok; bağlantı iptal edilip yeniden denenmeli.</summary>
    Stalled,

    /// <summary>K6(b): worker hızı medyanın çok altında yeterince uzun süre kaldı; segmenti çalmaya açık işaretle.</summary>
    Slow,
}

/// <summary>
/// K6 kararları (saf mantık). maxSpeedActive (--max-speed / çalışma anı hız sınırı) doluyken yavaşlık kuralı TAMAMEN kapalıdır;
/// yalnız mutlak sıfır-ilerleme (durma) denetlenir.
/// </summary>
public sealed class WorkerWatchdog
{
    private readonly DownloadEngineOptions _options;
    private readonly Func<bool> _maxSpeedActive;

    public WorkerWatchdog(DownloadEngineOptions options, bool maxSpeedActive)
        : this(options, () => maxSpeedActive)
    {
    }

    /// <summary>Hız sınırı çalışırken değişebildiğinden "max-speed aktif" her değerlendirmede yeniden sorulur.</summary>
    public WorkerWatchdog(DownloadEngineOptions options, Func<bool> maxSpeedActive)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _maxSpeedActive = maxSpeedActive ?? throw new ArgumentNullException(nameof(maxSpeedActive));
    }

    public WatchdogVerdict Evaluate(
        TimeSpan sinceLastByte, double workerBytesPerSecond, double medianBytesPerSecond,
        int activePeers, TimeSpan now, ref TimeSpan? slowSince)
    {
        if (sinceLastByte >= _options.StallTimeout)
        {
            slowSince = null;
            return WatchdogVerdict.Stalled;
        }

        if (_maxSpeedActive()
            || activePeers < _options.SlowRuleMinWorkers
            || medianBytesPerSecond <= 0
            || workerBytesPerSecond >= _options.SlowRatio * medianBytesPerSecond)
        {
            slowSince = null;
            return WatchdogVerdict.Ok;
        }

        slowSince ??= now;
        if (now - slowSince.Value >= _options.SlowDuration)
        {
            slowSince = null;
            return WatchdogVerdict.Slow;
        }

        return WatchdogVerdict.Ok;
    }
}
