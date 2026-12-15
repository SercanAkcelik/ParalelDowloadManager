using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Throttling;

namespace BoltFetch.Engine;

/// <summary>Motorun ayarlanabilir iç parametreleri (varsayılanlar üretim değerleridir; testler kısaltır).</summary>
public sealed class DownloadEngineOptions
{
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Bölme için en az kalan bayt ve ilk bölmedeki en küçük segment (K3).</summary>
    public long MinSplitBytes { get; init; } = SegmentManager.DefaultMinSplitBytes;

    /// <summary>
    /// Dinamik bölmede kuyruk eşiği: boştaki worker için, ötekilerden belirgin yavaş bir segment (hız &lt;= <see cref="TailSlowRatio"/> x referans hız,
    /// tahmini bitiş maliyetin 2 katı ve en az 250 ms) bu kadar küçük kalana dek bölünür. 0 = kapalı. İlk parça sayısını etkilemez; hız sınırı etkinken çalışmaz.
    /// </summary>
    public long TailMinSplitBytes { get; init; } = 64 * 1024;

    /// <summary>Kuyruk bölmesi için kurban hızının referans hızlı hıza oranı üst sınırı.</summary>
    public double TailSlowRatio { get; init; } = 0.5;

    /// <summary>Bölme eşiğinde bağlantı maliyeti çarpanı k (K3). 0 = yalnız MinSplitBytes.</summary>
    public double ConnectionCostFactor { get; init; } = 2;

    /// <summary>K6(a): bu süre hiç bayt gelmezse istek iptal edilip yeniden denenir.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// TCP/TLS bağlantı kurma süresi (<c>SocketsHttpHandler.ConnectTimeout</c>). Yanıt beklemeyi etkilemez (o <see cref="StallTimeout"/>).
    /// Sunucu IP'yi düşürünce her deneme bu kadar bekler; kısa tutmak <c>AllStalled</c> hatasına daha çabuk varır.
    /// </summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>K6(b): worker hızı medyanın bu oranının altındaysa "yavaş" sayılır.</summary>
    public double SlowRatio { get; init; } = 0.10;

    /// <summary>K6(b): yavaşlığın sürmesi gereken süre.</summary>
    public TimeSpan SlowDuration { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Yavaşlık kuralı için en az bu kadar worker aynı anda indiriyor olmalı (medyan anlamlı olsun).</summary>
    public int SlowRuleMinWorkers { get; init; } = 3;

    /// <summary>403/410 sonrası re-probe için en uzun bekleme (G2); aşılırsa geçici hata sayılır.</summary>
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// İlk probe (indirme başlangıcı/devam) için en çok deneme sayısı. Bağlanamama, zaman aşımı, 429 ve 503 hepsi aynı bütçeyi paylaşır.
    /// Ön izleme probe'u (<see cref="DownloadEngine.ProbeAsync"/>) tek denemedir.
    /// </summary>
    public int ProbeMaxAttempts { get; init; } = 3;

    /// <summary>
    /// İlk probe'un deneme başına süresi: n. deneme <c>min(<see cref="ProbeTimeout"/>, ProbeAttemptTimeout × n)</c> alır
    /// (10 sn → 20 sn → 30 sn). Bağlanamayan sunucuda ilk vazgeçiş hızlı olur, yavaş ama canlı sunucu sonraki denemelerde yine yetişir.
    /// </summary>
    public TimeSpan ProbeAttemptTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>İlk probe denemeleri arasındaki bekleme (1→2. ve 2→3. deneme arası; kısa liste son değerle sürer). Sunucu Retry-After'ı daha uzunsa o geçerlidir.</summary>
    public IReadOnlyList<TimeSpan> ProbeRetryDelays { get; init; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    /// <summary>İlerlemesiz ardışık geçici hata sınırı (segment başına).</summary>
    public int MaxRetries { get; init; } = 5;

    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Aynı segment için ilerlemesiz ardışık 403/410 + re-probe sınırı.</summary>
    public int MaxReProbes { get; init; } = 3;

    /// <summary>429/503 Retry-After için üst sınır.</summary>
    public TimeSpan MaxRetryAfter { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Retry-After yoksa 429 sonrası geri çekilme tabanı/üst sınırı.</summary>
    public TimeSpan RateLimitBaseDelay { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan RateLimitMaxDelay { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>İki bağlantı sınırı düşürmesi arasındaki en kısa süre (eşzamanlı 429 patlaması tek düşürme sayılır).</summary>
    public TimeSpan RateLimitReduceCooldown { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// true (varsayılan): 429 sonrası aynı indirmedeki YENİ istekler (diğer worker'ların istekleri, re-probe) Retry-After süresince bekler ve sonra
    /// tek tek, aralıklı açılır (<c>RequestGate</c>). false: eski davranış, yalnız 429 alan worker bekler (eşzamanlılık sınırlı sunucu
    /// modelleyen testler ve olası bir acil kapatma için).
    /// </summary>
    public bool RetryAfterGate { get; init; } = true;

    /// <summary>
    /// Faz 28.2: bir host'ta bu süre 429 görülmezse öğrenilmiş sınır/Retry-After bilgisi unutulur (uygulama ömrü boyunca bellekte; diske yazılmaz).
    /// </summary>
    public TimeSpan HostMemoryTtl { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Bu süre 429 gelmezse bağlantı sınırı 1 artırılır.</summary>
    public TimeSpan RateLimitRecoveryInterval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Hiçbir worker ilerlemeden ve tek bağlantıdayken üst üste bu kadar 429'dan sonra RateLimited ile durulur.</summary>
    public int MaxRateLimitRetries { get; init; } = 5;

    /// <summary>Watchdog/progress/snapshot döngüsü aralığı.</summary>
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Durum sink'ine (journal) anlık görüntü verme aralığı.</summary>
    public TimeSpan SnapshotInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// <see cref="DownloadControl"/> verilen indirmelerde <c>SetConnections</c> için bağlantı tavanı (handler MaxConnectionsPerServer ve
    /// eşzamanlılık sınırının üst sınırı). Kullanıcının seçtiği sınırdan ayrıdır; başlangıç sınırı yine <c>DownloadRequest.Connections</c>'tır.
    /// </summary>
    public int MaxConnectionsCeiling { get; init; } = 32;

    /// <summary>
    /// Paylaşılan (küresel) hız kovası: birden çok indirme aynı örneği verirse toplam hız tek sınıra tabi olur.
    /// İndirme başına kova ile birlikte uygulanır (önce indirme kovası, sonra küresel). null = küresel sınır yok.
    /// </summary>
    public SharedTokenBucket? SharedBucket { get; init; }

    /// <summary>Disk bilgisi sağlayıcısı (test için); null = sistem.</summary>
    public IDriveInfoProvider? DriveInfo { get; init; }

    /// <summary>Ek durum alıcısı (ör. test/telemetri); ResumeJournal her zaman motor tarafından ayrıca çağrılır. Varsayılan no-op.</summary>
    public IDownloadStateSink StateSink { get; init; } = NullDownloadStateSink.Instance;

    /// <summary>İsteğe bağlı teşhis kaydı (CLI <c>--trace</c>); null = kapalı (motor hiçbir kayıt nesnesi üretmez). Davranışı değiştirmez.</summary>
    public IDownloadTrace? Trace { get; init; }

    /// <summary>Test kancası (yalnız iç kullanım): .part yazıcısını üretir (varsayılan <see cref="RandomAccessFileWriter.Open"/>); hatalı flush/yazma simülasyonu için.</summary>
    internal Func<string, long, long, IDriveInfoProvider?, RandomAccessFileWriter>? WriterFactory { get; init; }

    /// <summary>Test kancası: <see cref="ConnectionFactory"/> el değmeden önce SocketsHttpHandler'ı özelleştirir (ör. self-signed sertifika). Varsayılan null (davranış değişmez).</summary>
    public Action<System.Net.Http.SocketsHttpHandler>? ConfigureHandler { get; init; }
}
