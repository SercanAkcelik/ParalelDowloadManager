using BoltFetch.Throttling;

namespace BoltFetch.Engine;

/// <summary>
/// Çalışan bir indirmenin canlı denetim nesnesi (<see cref="DownloadEngine.DownloadAsync"/> son parametresi).
/// Değerler indirme başlamadan da verilebilir (başlangıçta uygulanır). Bir nesne aynı anda tek indirmede kullanılır.
/// </summary>
public sealed class DownloadControl
{
    private readonly Lock _lock = new();
    private int? _connections;
    private long? _maxSpeed;
    private bool _maxSpeedSet;
    private bool _inUse;
    private ConcurrencyGate? _gate;
    private SharedTokenBucket? _bucket;
    private Action<int>? _ensureWorkers;

    /// <summary>
    /// Nihai hedef yolu seçildiğinde, ilk bayt (ve .part) yazılmadan ÖNCE, indirmeyi yürüten iş parçacığında eşzamanlı çağrılır.
    /// İşleyici hızlı olmalıdır; fırlatırsa indirme o hatayla başarısız olur (kilitler bırakılır).
    /// </summary>
    public event Action<TargetSelectedInfo>? TargetSelected;

    /// <summary>
    /// İlk probe yeniden denenirken (bağlanılamadı / sunucu meşgul) indirmeyi yürüten iş parçacığında çağrılır; işleyici hızlı olmalı
    /// ve fırlatmamalıdır (fırlatırsa yok sayılır). <see cref="TargetSelected"/> gelince durum kendiliğinden biter.
    /// </summary>
    public event Action<ProbeStatusInfo>? ProbeStatus;

    /// <summary>
    /// İndirme sürerken (probe sonrası) bekleme durumu: tüm bağlantılar veri alamıyor ve yeniden deneniyor ya da 429 kapısı bekliyor.
    /// Metin yalnız DEĞİŞİNCE gelir; null = not temizlendi (bayt akmaya başladı). İşleyici hızlı olmalı, fırlatırsa yok sayılır.
    /// </summary>
    public event Action<string?>? WaitStatus;

    /// <summary>İstenen en çok eşzamanlı bağlantı (<see cref="SetConnections"/>); hiç verilmediyse null.</summary>
    public int? RequestedConnections
    {
        get { lock (_lock) { return _connections; } }
    }

    /// <summary>
    /// Şu an geçerli eşzamanlı bağlantı sınırı. 429 sonrası uyarlamalı düşürme nedeniyle istenen değerden küçük olabilir;
    /// indirme çalışmıyorsa null.
    /// </summary>
    public int? CurrentConnectionLimit
    {
        get { lock (_lock) { return _gate?.Limit; } }
    }

    /// <summary>Geçerli hız sınırı (bayt/sn) ya da null (sınırsız / hiç verilmedi).</summary>
    public long? MaxBytesPerSecond
    {
        get { lock (_lock) { return _bucket is { } b ? (b.IsLimited ? b.BytesPerSecond : null) : (_maxSpeedSet ? _maxSpeed : null); } }
    }

    /// <summary>
    /// En çok eşzamanlı bağlantıyı ayarlar (1..tavan; tavan <see cref="DownloadEngineOptions.MaxConnectionsCeiling"/>).
    /// Düşürme, fazla worker'ların bir sonraki güvenli okuma sınırında yuvalarını bırakmasını sağlar. Artırma, 429 nedeniyle
    /// düşürülmüş uyarlamalı sınırı da bu değere çeker. Sıralı (Range'siz) indirmede etkisizdir.
    /// </summary>
    public void SetConnections(int connections)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(connections, 1);
        ConcurrencyGate? gate;
        Action<int>? ensure;
        lock (_lock)
        {
            _connections = connections;
            gate = _gate;
            ensure = _ensureWorkers;
            gate?.SetUserLimit(connections);
        }

        if (gate is not null)
        {
            ensure?.Invoke(Math.Min(connections, gate.Max));
        }
    }

    /// <summary>Hız sınırını bayt/sn olarak ayarlar; null = sınırsız. Çalışırken ve indirme öncesi çağrılabilir.</summary>
    public void SetMaxSpeed(long? bytesPerSecond)
    {
        if (bytesPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytesPerSecond), "Hız pozitif olmalı; sınırsız için null verin.");
        }

        SharedTokenBucket? bucket;
        lock (_lock)
        {
            _maxSpeed = bytesPerSecond;
            _maxSpeedSet = true;
            bucket = _bucket;
        }

        bucket?.SetRate(bytesPerSecond);
    }

    internal void RaiseTargetSelected(TargetSelectedInfo info) => TargetSelected?.Invoke(info);

    internal void RaiseProbeStatus(ProbeStatusInfo info)
    {
        try
        {
            ProbeStatus?.Invoke(info);
        }
        catch (Exception)
        {
            // Durum bildirimi indirmeyi düşürmemeli.
        }
    }

    internal void RaiseWaitStatus(string? text)
    {
        try
        {
            WaitStatus?.Invoke(text);
        }
        catch (Exception)
        {
            // Durum bildirimi indirmeyi düşürmemeli.
        }
    }

    /// <summary>Başlamadan verilen bağlantı değeri (yoksa null).</summary>
    internal int? PendingConnections => RequestedConnections;

    /// <summary>İndirme girişinde (ağa çıkmadan önce) çağrılır: başka bir indirme kullanıyorsa false.</summary>
    internal bool TryBeginUse()
    {
        lock (_lock)
        {
            if (_inUse)
            {
                return false;
            }

            _inUse = true;
            return true;
        }
    }

    internal void EndUse()
    {
        lock (_lock)
        {
            _inUse = false;
        }
    }

    internal void Attach(ConcurrencyGate gate, SharedTokenBucket bucket, Action<int> ensureWorkers, long? requestMaxSpeed)
    {
        lock (_lock)
        {
            _gate = gate;
            _bucket = bucket;
            _ensureWorkers = ensureWorkers;
            if (_connections is { } requested)
            {
                gate.SetUserLimit(requested); // başlangıç hesabı ile Attach arasında verilmiş olabilir
            }

            if (_maxSpeedSet)
            {
                bucket.SetRate(_maxSpeed); // kullanıcı değeri istek başlangıç değerini ezer
            }
            else
            {
                _maxSpeed = requestMaxSpeed;
            }
        }
    }

    internal void Detach()
    {
        lock (_lock)
        {
            _gate = null;
            _bucket = null;
            _ensureWorkers = null;
        }
    }
}
