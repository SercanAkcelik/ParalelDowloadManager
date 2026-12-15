namespace BoltFetch.Engine;

/// <summary>
/// Faz 28.2: host (scheme+host+port) başına, uygulama ömrü boyunca bellekte tutulan "öğrenilmiş sınır". Duraklat→Devam (ya da aynı
/// host'a yeni indirme) her çalıştırmada <see cref="RequestGate"/> ve <see cref="ConcurrencyController"/> sıfırdan kurulduğundan
/// 429 bilgisini unutup tüm bağlantılarla patlıyordu. Sahibi <see cref="DownloadEngine"/>'dir (yönetici tek motor kullanır, bu yüzden
/// kuyruktaki tüm çalıştırmalar paylaşır); diske yazılmaz. Yalnız 429 görülen host'larda kayıt oluşur; başka host'lar etkilenmez.
/// </summary>
internal sealed class HostMemory(DownloadEngineOptions options)
{
    /// <summary>Bir host için öğrenilmiş durum.</summary>
    /// <param name="Limit">Son gözlenen etkin bağlantı sınırı.</param>
    /// <param name="Remaining">Son Retry-After kapanışının bitmesine kalan süre (dolduysa sıfır).</param>
    /// <param name="RetryAfter">Sunucunun son verdiği Retry-After (aralık için); yoksa null.</param>
    public readonly record struct Learned(int Limit, TimeSpan Remaining, TimeSpan? RetryAfter, long Version = 0);

    private sealed class Entry
    {
        public int Limit;
        public long Version; // her 429 kaydında artar; geri kazanım artışı yalnız kayıt değişmediyse yazılır
        public long LastRateLimit;
        public long ClosedUntil;
        public TimeSpan? RetryAfter;
    }

    private readonly TimeProvider _time = options.TimeProvider;
    private readonly Lock _lock = new();
    private long _versionCounter; // küresel artan: TTL ile silinip yeniden yaratılan kayıt eski sürüme dönmez
    private readonly Dictionary<(string Scheme, string Host, int Port), Entry> _hosts = [];

    private static (string, string, int) KeyOf(Uri uri) => (uri.Scheme, uri.IdnHost, uri.Port);

    /// <summary>429 alındı: sınır, kapanış bitişi ve Retry-After kaydedilir; "son 429" zamanı yenilenir.</summary>
    public long RecordRateLimit(Uri uri, int? limit, TimeSpan wait, TimeSpan? retryAfter)
    {
        var now = _time.GetTimestamp();
        lock (_lock)
        {
            var key = KeyOf(uri);
            if (!_hosts.TryGetValue(key, out var entry))
            {
                entry = new Entry { Limit = limit is { } l ? Math.Max(1, l) : int.MaxValue };
                _hosts[key] = entry;
            }

            if (limit is { } current)
            {
                entry.Limit = Math.Max(1, current); // çağıran 429 sonrası etkin sınırı verir: son değer geçerli
            }
            entry.LastRateLimit = now;
            var closed = now + (long)(wait.TotalSeconds * _time.TimestampFrequency);
            if (closed > entry.ClosedUntil)
            {
                entry.ClosedUntil = closed;
            }

            if (retryAfter is not null)
            {
                entry.RetryAfter = retryAfter;
            }

            return entry.Version = ++_versionCounter;
        }
    }

    /// <summary>
    /// Bağlantı sınırı geri kazanımla arttı: yalnız kayıt, bu oturumun son gördüğü sürümden (<paramref name="expectedVersion"/>) beri
    /// değişmediyse yazılır; başka oturumun daha yeni 429 kaydı ezilmez. ("Son 429" zamanı değişmez.) Azaltma her zaman
    /// <see cref="RecordRateLimit"/> ile yazılır.
    /// </summary>
    public bool RecordLimit(Uri uri, int limit, long expectedVersion)
    {
        lock (_lock)
        {
            if (_hosts.TryGetValue(KeyOf(uri), out var entry) && entry.Version == expectedVersion)
            {
                entry.Limit = Math.Max(1, limit);
                return true;
            }

            return false;
        }
    }

    /// <summary>Host için öğrenilmiş durum; kayıt yoksa ya da <see cref="DownloadEngineOptions.HostMemoryTtl"/> boyunca 429 görülmediyse null (kayıt silinir).</summary>
    public Learned? Lookup(Uri uri)
    {
        var now = _time.GetTimestamp();
        lock (_lock)
        {
            var key = KeyOf(uri);
            if (!_hosts.TryGetValue(key, out var entry))
            {
                return null;
            }

            if (_time.GetElapsedTime(entry.LastRateLimit, now) >= options.HostMemoryTtl)
            {
                _hosts.Remove(key);
                return null;
            }

            var remaining = entry.ClosedUntil > now ? _time.GetElapsedTime(now, entry.ClosedUntil) : TimeSpan.Zero;
            return new Learned(entry.Limit, remaining, entry.RetryAfter, entry.Version);
        }
    }
}
