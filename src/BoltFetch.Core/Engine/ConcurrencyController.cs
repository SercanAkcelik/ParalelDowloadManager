namespace BoltFetch.Engine;

/// <summary>
/// Uyarlamalı bağlantı sınırının tek sahibi. Başlık öncesi kapanış ve geçerli kapasite gözlemi taşıyan 429 sinyalleri
/// sınırı gözlenen kapasiteye indirir. Yalnız başlık bekleyen isteklere dayanan 429 düşüşleri, dalganın başlangıç sınırının
/// yarısıyla sınırlıdır. Diğer 429 ve sessiz stall sinyalleri, bekleme süresi dolduysa sınırı yarıya indirir.
/// Sınır düşünce geri çekilme üssü sıfırlanır;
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
    private long _cooldownStartTimestamp;
    private int _cooldownStartLimit;

    public ConcurrencyGate Gate { get; } = new(max, initialLimit);

    public int Reductions => Volatile.Read(ref _reductions);

    /// <param name="soloAttempt">Sinyali veren deneme sınır 1 iken başlamıştı (gerçekten tek bağlantıydı).</param>
    /// <param name="observedCapacity">Başlık öncesi kapanış veya 429 anındaki başarılı ve süren yanıt sayısı.</param>
    /// <param name="rateLimited">Sinyalin kaynağı HTTP 429.</param>
    /// <param name="awaitingHeaders">429 anında başlık bekleyen diğer istekler.</param>
    public SignalResult OnSignal(bool soloAttempt, int? observedCapacity = null, bool rateLimited = false, int awaitingHeaders = 0)
    {
        SignalResult result;
        var streaming = rateLimited ? observedCapacity.GetValueOrDefault() : 0;
        var unconfirmed = rateLimited && streaming == 0 && awaitingHeaders > 0;
        var observed = rateLimited ? streaming + awaitingHeaders : observedCapacity;
        bool reduced, rateLimitCapacity;
        var floored = false;
        int limit = 0, userLimit = 0;
        lock (_lock)
        {
            var now = _time.GetTimestamp();
            _lastSignalTimestamp = now;
            _backoffStreak++;
            var currentLimit = Gate.Limit;
            if (soloAttempt && currentLimit <= 1)
            {
                _soloStreak++;
            }

            var cooldownExpired = _cooldownStartLimit == 0
                || _time.GetElapsedTime(_cooldownStartTimestamp, now) >= options.RateLimitReduceCooldown;
            rateLimitCapacity = rateLimited && observed > 0 && observed < currentLimit;
            if (rateLimitCapacity || (cooldownExpired && (rateLimited || observed is null)))
            {
                if (cooldownExpired)
                {
                    _cooldownStartLimit = currentLimit;
                    _cooldownStartTimestamp = now;
                }

                var target = rateLimitCapacity ? observed : null;
                if (rateLimitCapacity && unconfirmed)
                {
                    var floor = _cooldownStartLimit - _cooldownStartLimit / 2;
                    floored = observed < floor;
                    target = Math.Max(awaitingHeaders, floor);
                }

                reduced = Gate.TryReduce(target);
            }
            else if (!rateLimited && observed is not null)
            {
                reduced = Gate.TryReduce(observed);
            }
            else
            {
                reduced = false;
            }

            if (reduced)
            {
                Interlocked.Increment(ref _reductions);
                _backoffStreak = 1; // yeni (düşük) sınırda geri çekilme baştan başlar
            }

            result = new SignalResult(_backoffStreak, _soloStreak, reduced);
            if (options.Trace is not null)
            {
                // Sınırlar geçişle aynı kilit altında alınır; yazım kilit dışındadır.
                limit = Gate.Limit;
                userLimit = Gate.UserLimit;
            }
        }

        if (options.Trace is { } trace)
        {
            var direction = reduced ? "down" : "signal_no_change";
            if (rateLimitCapacity && unconfirmed)
            {
                trace.Write("concurrency", -1, -1, 0,
                    ("dir", direction), ("limit", limit), ("user_limit", userLimit), ("reason", "capacity"),
                    ("observed", observed), ("signal", "rate_limit"), ("streaming", streaming),
                    ("awaiting_headers", awaitingHeaders), ("floored", floored),
                    ("backoff_streak", result.BackoffStreak), ("solo_streak", result.SoloStreak), ("solo_attempt", soloAttempt));
            }
            else if (rateLimitCapacity && reduced)
            {
                trace.Write("concurrency", -1, -1, 0,
                    ("dir", direction), ("limit", limit), ("user_limit", userLimit), ("reason", "capacity"),
                    ("observed", observed), ("signal", "rate_limit"),
                    ("backoff_streak", result.BackoffStreak), ("solo_streak", result.SoloStreak), ("solo_attempt", soloAttempt));
            }
            else if (!rateLimited && observed is not null)
            {
                trace.Write("concurrency", -1, -1, 0,
                    ("dir", direction), ("limit", limit), ("user_limit", userLimit), ("reason", "capacity"), ("observed", observed),
                    ("backoff_streak", result.BackoffStreak), ("solo_streak", result.SoloStreak), ("solo_attempt", soloAttempt));
            }
            else
            {
                trace.Write("concurrency", -1, -1, 0,
                    ("dir", direction), ("limit", limit), ("user_limit", userLimit),
                    ("backoff_streak", result.BackoffStreak), ("solo_streak", result.SoloStreak), ("solo_attempt", soloAttempt));
            }
        }
        return result;
    }

    /// <summary>
    /// Faz 28.2: yeni çalıştırma host için öğrenilmiş sınırla başlar (kullanıcı sınırı değişmez; <see cref="TryRecover"/> sınırı yine artırabilir).
    /// Worker'lar başlamadan, <see cref="DownloadControl"/> bağlanmadan önce çağrılır.
    /// </summary>
    public void SeedLearned(int learnedLimit)
    {
        lock (_lock)
        {
            if (!Gate.TryReduce(learnedLimit))
            {
                return;
            }

            // Geri kazanım (TryRecover) bu çalıştırmada da işlesin: sanki sınır bir 429 ile düşmüş gibi.
            _cooldownStartLimit = Math.Max(_cooldownStartLimit, Gate.UserLimit);
            _lastSignalTimestamp = _time.GetTimestamp();
        }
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

    /// <summary>
    /// Uzun süre sinyal gelmediyse sınırı 1 artırır (monitor çağırır). Artırdıysa true.
    /// <paramref name="serverPacing"/> (sunucunun Retry-After aralığı) varsa ve <see cref="DownloadEngineOptions.RateLimitRecoveryInterval"/>'dan
    /// kısaysa bekleme o kadar olur: sunucu "her N sn'de bir yeni istek" diyorsa bağlantılar N sn'de bir eklenebilir.
    /// </summary>
    public bool TryRecover(TimeSpan? interval = null)
    {
        var needed = interval is { } given && given > TimeSpan.Zero ? given : options.RateLimitRecoveryInterval;
        var now = _time.GetTimestamp();
        int limit = 0, userLimit = 0;
        lock (_lock)
        {
            if ((_cooldownStartLimit == 0 && _reductions == 0)
                || _time.GetElapsedTime(_lastSignalTimestamp, now) < needed)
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
