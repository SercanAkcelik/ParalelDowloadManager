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
/// K6 kararları (saf mantık). <paramref name="maxSpeedActive"/> (--max-speed) doluyken yavaşlık kuralı TAMAMEN kapalıdır;
/// yalnız mutlak sıfır-ilerleme (durma) denetlenir.
/// </summary>
public sealed class WorkerWatchdog(DownloadEngineOptions options, bool maxSpeedActive)
{
    public WatchdogVerdict Evaluate(
        TimeSpan sinceLastByte, double workerBytesPerSecond, double medianBytesPerSecond,
        int activePeers, TimeSpan now, ref TimeSpan? slowSince)
    {
        if (sinceLastByte >= options.StallTimeout)
        {
            slowSince = null;
            return WatchdogVerdict.Stalled;
        }

        if (maxSpeedActive
            || activePeers < options.SlowRuleMinWorkers
            || medianBytesPerSecond <= 0
            || workerBytesPerSecond >= options.SlowRatio * medianBytesPerSecond)
        {
            slowSince = null;
            return WatchdogVerdict.Ok;
        }

        slowSince ??= now;
        if (now - slowSince.Value >= options.SlowDuration)
        {
            slowSince = null;
            return WatchdogVerdict.Slow;
        }

        return WatchdogVerdict.Ok;
    }
}
