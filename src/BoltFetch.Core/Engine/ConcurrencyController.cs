namespace BoltFetch.Engine;

/// <summary>
/// Uyarlamalı bağlantı sınırının tek sahibi: hem 429 hem de "sessiz" eşzamanlılık sinyali (ilk bayttan önce stall, başka worker'lar
/// ilerlerken) aynı yoldan geçer. Sinyalde (bekleme süresi dolduysa) sınır yarıya iner; sınır düşünce geri çekilme üssü sıfırlanır;
/// "tek bağlantıda vazgeç" sayacı yalnız sınır 1 iken BAŞLAYAN ve biten denemelerin sinyallerini sayar (düşürmeden önce uçuşta
/// olan eşzamanlı denemelerin geç gelen 429'ları tek bağlantı denemesi sayılmaz).
/// </summary>
internal sealed class ConcurrencyController(int max, DownloadEngineOptions options, int? initialLimit = null)
{
    /// <param name="BackoffStreak">Geri çekilme üssü için ardışık sinyal sayısı (sınır düşürüldüyse 1'e döner).</param>
    /// <param name="SoloStreak">Sınır 1 iken yapılan, ilerlemesiz ardışık tek-bağlantı denemesi sinyalleri.</param>
    /// <param name="Reduced">Bu sinyal sınırı düşürdü.</param>
    public readonly record struct SignalResult(int BackoffStreak, int SoloStreak, bool Reduced);

    private readonly Lock _lock = new();
    private readonly TimeProvider _time = options.TimeProvider;
    private int _backoffStreak;
    private int _soloStreak;
    private int _reductions;
    private long _lastSignalTimestamp;
    private long _lastReduceTimestamp;
    private bool _hasReduced;

    public ConcurrencyGate Gate { get; } = new(max, initialLimit);

    public int Reductions => Volatile.Read(ref _reductions);

    /// <param name="soloAttempt">Sinyali veren deneme sınır 1 iken başlamıştı (gerçekten tek bağlantıydı).</param>
    public SignalResult OnSignal(bool soloAttempt)
    {
        var now = _time.GetTimestamp();
        SignalResult result;
        bool reduced;
        int limit = 0, userLimit = 0;
        lock (_lock)
        {
            _lastSignalTimestamp = now;
            _backoffStreak++;
            if (soloAttempt && Gate.Limit <= 1)
            {
                _soloStreak++;
            }

            reduced = false;
            if (!_hasReduced || _time.GetElapsedTime(_lastReduceTimestamp, now) >= options.RateLimitReduceCooldown)
            {
                _hasReduced = true;
                _lastReduceTimestamp = now;
                if (Gate.TryReduce())
                {
                    reduced = true;
                    Interlocked.Increment(ref _reductions);
                    _backoffStreak = 1; // yeni (düşük) sınırda geri çekilme baştan başlar
                }
            }

            result = new SignalResult(_backoffStreak, _soloStreak, reduced);
            if (options.Trace is not null)
            {
                // Sınırlar geçişle aynı kilit altında alınır; yazım kilit dışındadır.
                limit = Gate.Limit;
                userLimit = Gate.UserLimit;
            }
        }

        options.Trace?.Write(
            "concurrency", -1, -1, 0,
            ("dir", reduced ? "down" : "signal_no_change"), ("limit", limit), ("user_limit", userLimit),
            ("backoff_streak", result.BackoffStreak), ("solo_streak", result.SoloStreak), ("solo_attempt", soloAttempt));
        return result;
    }

    /// <summary>Diske bayt yazıldı: ilerlemesiz sinyal serileri sıfırlanır.</summary>
    public void NoteProgress()
    {
        if (Volatile.Read(ref _backoffStreak) == 0 && Volatile.Read(ref _soloStreak) == 0)
        {
            return;
        }

        lock (_lock)
        {
            _backoffStreak = 0;
            _soloStreak = 0;
        }
    }

    /// <summary>Uzun süre sinyal gelmediyse sınırı 1 artırır (monitor çağırır). Artırdıysa true.</summary>
    public bool TryRecover()
    {
        var now = _time.GetTimestamp();
        int limit = 0, userLimit = 0;
        lock (_lock)
        {
            if (!_hasReduced || _time.GetElapsedTime(_lastSignalTimestamp, now) < options.RateLimitRecoveryInterval)
            {
                return false;
            }

            if (!Gate.TryIncrease())
            {
                return false;
            }

            _lastSignalTimestamp = now; // sonraki artış için yeniden bekle
            if (options.Trace is not null)
            {
                limit = Gate.Limit;
                userLimit = Gate.UserLimit;
            }
        }

        options.Trace?.Write("concurrency", -1, -1, 0, ("dir", "up"), ("limit", limit), ("user_limit", userLimit));
        return true;
    }
}
