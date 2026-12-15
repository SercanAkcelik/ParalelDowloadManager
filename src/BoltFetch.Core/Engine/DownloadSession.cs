using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Throttling;

namespace BoltFetch.Engine;

/// <summary>Bir indirme boyunca worker'ların paylaştığı durum (motorun iç ayrıntısı).</summary>
internal sealed class DownloadSession(
    DownloadRequest request,
    DownloadEngineOptions options,
    HttpProbe probe,
    UrlRefresher refresher,
    RandomAccessFileWriter writer,
    SegmentManager manager,
    SharedTokenBucket bucket,
    SpeedTracker speed,
    long? totalBytes,
    bool rangeMode,
    string? ifRange,
    bool resumed,
    int connectionCeiling,
    int initialConnections,
    RequestGate? requestGate = null,
    Action<string?>? waitStatus = null,
    HostMemory? hosts = null)
{
    private int _rangeHonored;
    private readonly Lock _waitLock = new();
    private string? _waitText;
    private int _waitShown;
    private int _unreachableAttempt;

    private readonly Lock _ttfbGate = new();
    private double _ttfbSeconds;
    private int _retries;
    private int _stalls;
    private int _slowMarks;
    private int _connectionsUsed;
    private int _rateLimits;
    private readonly Lock _responseGate = new();
    private int _awaitingHeaders;
    private int _streamingResponses;
    private long _lastByteTimestamp;
    private long _lastPersistedTimestamp = long.MinValue;
    private static readonly TimeSpan PreHeaderCloseWindow = TimeSpan.FromSeconds(2);
    private readonly Lock _preHeaderCloseGate = new();
    private readonly Dictionary<(string Scheme, string Host, int Port), long> _preHeaderCloses = [];
    private int _idleWorkers;
    private TaskCompletionSource _workChanged = NewSignal();

    /// <summary>Uyarlamalı eşzamanlı bağlantı sınırı (429 ve sessiz eşzamanlılık sinyali sonrası düşer).</summary>
    public ConcurrencyController Concurrency { get; } = new(rangeMode ? connectionCeiling : 1, options, rangeMode ? initialConnections : 1);

    public ConcurrencyGate Gate => Concurrency.Gate;

    /// <summary>Retry-After kapısı: 429 sonrası yeni isteklerin ne zaman atılabileceğini belirler (bağlantı sınırından bağımsız).</summary>
    public RequestGate RequestGate { get; } = requestGate ?? new RequestGate(options);

    /// <summary>Worker başlatıcı (<c>DownloadEngine.RunAsync</c> atar): etkin sınır artınca eksik worker'lar açılır.</summary>
    public Action<int>? EnsureWorkers { get; set; }

    private readonly Lock _versionLock = new();
    private readonly Dictionary<string, long> _hostVersions = [];

    private static string HostKey(Uri uri) => $"{uri.Scheme}://{uri.IdnHost}:{uri.Port}";

    /// <summary>Bu oturumun host kaydı için en son gördüğü sürüm (kendi 429 yazımı ya da başlangıçta okuduğu).</summary>
    public void NoteHostVersion(Uri uri, long version)
    {
        lock (_versionLock)
        {
            _hostVersions[HostKey(uri)] = version;
        }
    }

    private bool TryGetHostVersion(Uri uri, out long version)
    {
        lock (_versionLock)
        {
            return _hostVersions.TryGetValue(HostKey(uri), out version);
        }
    }

    /// <summary>Probe sonrası nihai (yönlendirme sonrası) adres; host belleği geri kazanım güncellemesi için.</summary>
    public Uri? FinalUri { get; set; }

    public int RateLimitCount => Volatile.Read(ref _rateLimits);

    public int ConcurrencyReductions => Concurrency.Reductions;

    /// <summary>429 alındı: sayaçları artırır, eşzamanlılık sinyali verir.</summary>
    public ConcurrencyController.SignalResult OnRateLimited(bool soloAttempt, int streaming, int awaitingHeaders)
    {
        Interlocked.Increment(ref _rateLimits);
        return Concurrency.OnSignal(soloAttempt, streaming, rateLimited: true, awaitingHeaders: awaitingHeaders);
    }

    /// <summary>Sessiz eşzamanlılık sınırı (yanıt gelmedi) — 429 ile aynı yol, ama <see cref="RateLimitCount"/>'a girmez.</summary>
    public ConcurrencyController.SignalResult OnSilentLimit(bool soloAttempt, int? observedCapacity) =>
        Concurrency.OnSignal(soloAttempt, observedCapacity);

    public int StreamingResponses => Volatile.Read(ref _streamingResponses);

    public void StartAwaitingHeaders(AttemptState attempt)
    {
        lock (_responseGate)
        {
            _awaitingHeaders++;
            attempt.AwaitingHeaders = true;
        }
    }

    public (int Streaming, int AwaitingHeaders) EndAwaitingHeaders(AttemptState attempt, bool streaming = false)
    {
        lock (_responseGate)
        {
            _awaitingHeaders--;
            attempt.AwaitingHeaders = false;
            if (streaming)
            {
                Volatile.Write(ref _streamingResponses, _streamingResponses + 1);
                attempt.HasStreamingResponse = true;
            }

            return (_streamingResponses, _awaitingHeaders);
        }
    }

    public void EndStreamingResponse()
    {
        int remaining;
        lock (_responseGate)
        {
            remaining = _streamingResponses - 1;
            Volatile.Write(ref _streamingResponses, remaining);
        }

        if (remaining == 0 && waitStatus is not null)
        {
            ReportServerBusyIfClosed(); // 429 anında açık gövde yüzünden atlanan "sunucu meşgul" notu: akış bitti, kapı hâlâ kapalıysa
        }
    }

    /// <summary>Diske bayt yazıldı: ilerlemesiz sinyal serileri sıfırlanır.</summary>
    public void NoteProgress()
    {
        var now = Options.TimeProvider.GetTimestamp();
        long last;
        do
        {
            last = Volatile.Read(ref _lastPersistedTimestamp);
        }
        while (now > last && Interlocked.CompareExchange(ref _lastPersistedTimestamp, now, last) != last);

        Concurrency.NoteProgress();
    }

    /// <summary>Aynı HTTP ucundaki tekrarlanan kapanışı, deneme sürerken diske yazılan baytlarla doğrular.</summary>
    public bool IsRepeatedPreHeaderClose(Uri uri, long attemptStart)
    {
        var endpoint = (uri.Scheme, uri.IdnHost, uri.Port);
        lock (_preHeaderCloseGate)
        {
            var now = Options.TimeProvider.GetTimestamp();
            var repeated = _preHeaderCloses.TryGetValue(endpoint, out var previous)
                && Options.TimeProvider.GetElapsedTime(previous, now) <= PreHeaderCloseWindow;
            // İlk ret, diğer worker'lar henüz diske yazmadıysa bile sonraki kapanış için kanıttır.
            _preHeaderCloses[endpoint] = now;
            var persisted = Volatile.Read(ref _lastPersistedTimestamp);
            return repeated && persisted > attemptStart
                && Options.TimeProvider.GetElapsedTime(persisted) < PreHeaderCloseWindow;
        }
    }

    /// <summary>Uzun süre sinyal gelmediyse sınırı 1 artırır (monitor çağırır).</summary>
    public void TryRecoverLimit()
    {
        if (Concurrency.TryRecover(RequestGate.RecoveryInterval(Options.RateLimitRecoveryInterval)))
        {
            if (hosts is not null)
            {
                foreach (var uri in new[] { Request.Uri, FinalUri })
                {
                    if (uri is not null && TryGetHostVersion(uri, out var version))
                    {
                        hosts.RecordLimit(uri, Gate.Limit, version);
                    }
                }
            }

            EnsureWorkers?.Invoke(Gate.Limit); // sınır arttı: (öğrenilmiş sınırla az worker başlamış olabilir) worker sayısı da artar
            NotifyWorkChanged();
        }
    }

    /// <summary>Herhangi bir worker'dan bayt geldi (her okumada).</summary>
    public void NoteBytes()
    {
        Interlocked.Exchange(ref _lastByteTimestamp, Options.TimeProvider.GetTimestamp()); // tam bariyer: aşağıdaki _waitShown okumasından önce görünür
        if (Volatile.Read(ref _waitShown) != 0)
        {
            ClearWaitStatus();
        }
    }

    /// <summary>
    /// "Hepsi durdu" bekleme notu: hiçbir bağlantı gövde almıyorsa ve StallTimeout süresince bayt gelmediyse bildirilir.
    /// Başka bir bağlantı akıyorsa not verilmez. Kontrol ve yayınlama tek kilit altında; yayınladıktan sonra yeniden kontrol edilir,
    /// böylece araya giren bir bayt eski notu geri getirmez (bayt tarafı <see cref="NoteBytes"/> bayrağı görüp temizler). Birden çok
    /// worker'da sayaç geriye gitmesin diye en büyük deneme sayısı kullanılır.
    /// </summary>
    public void ReportUnreachable(int attempt, int maxAttempts)
    {
        if (waitStatus is null)
        {
            return;
        }

        lock (_waitLock)
        {
            if (!UnreachableNow())
            {
                return;
            }

            _unreachableAttempt = Math.Max(_unreachableAttempt, attempt);
            SetWaitLocked($"Sunucuya ulaşılamıyor, yeniden deneniyor ({_unreachableAttempt}/{maxAttempts})");
            if (!UnreachableNow())
            {
                ClearLocked(); // not yayınlanırken bayt geldi
            }
        }
    }

    /// <summary>Bayt zamanına göre: başlık almış ama bayt akmayan yanıtlar "akıyor" sayılmaz.</summary>
    private bool UnreachableNow() => NoRecentProgress();

    /// <summary>429 kapısı bekliyor ve hiçbir bağlantı gövde almıyor: "sunucu meşgul" notu.</summary>
    /// <param name="wait">Yalnız bilgi: yayınlanan süre, kapının o anki kalanıdır (kilit altında okunur; bayat/dolmuş değer yazdırılmaz).</param>
    public void ReportServerBusy(TimeSpan wait)
    {
        if (waitStatus is null)
        {
            return;
        }

        ReportServerBusyIfClosed(); // akış varsa yayınlanmaz; akış bitince (EndStreamingResponse) kapı hâlâ kapalıysa yeniden değerlendirilir
    }

    /// <summary>
    /// Kapı hâlâ kapalıysa kalan süreyi KİLİT ALTINDA okuyup yayınlar (kilit dışında okunan değer bayatlar/süresi dolmuş notu yazdırırdı);
    /// süresi dolmuşsa yayınlanmaz.
    /// </summary>
    public void ReportServerBusyIfClosed()
    {
        lock (_waitLock)
        {
            if (StreamingResponses > 0 || RequestGate.ClosedRemaining is not { Ticks: > 0 } closed)
            {
                return;
            }

            SetWaitLocked($"Sunucu meşgul, {Math.Max(1, (int)Math.Ceiling(closed.TotalSeconds))} sn sonra yeniden denenecek");
        }
    }

    public void ClearWaitStatus()
    {
        if (waitStatus is null)
        {
            return;
        }

        lock (_waitLock)
        {
            ClearLocked();
        }
    }

    private void ClearLocked()
    {
        _unreachableAttempt = 0;
        if (_waitText is not null)
        {
            SetWaitLocked(null);
        }
    }

    private void SetWaitLocked(string? text)
    {
        if (string.Equals(_waitText, text, StringComparison.Ordinal))
        {
            return;
        }

        _waitText = text;
        Interlocked.Exchange(ref _waitShown, text is null ? 0 : 1);
        waitStatus!(text);
    }

    /// <summary>
    /// Bir denemenin başlangıcından (<paramref name="attemptStart"/>) beri, hâlâ yakın zamanda (StallTimeout içinde) başka bir
    /// worker'dan bayt geldi mi? Deneme kendisi hiç bayt almadığı için bu zaman damgası başkalarına aittir.
    /// </summary>
    public bool OthersProgressedSince(long attemptStart)
    {
        var last = Volatile.Read(ref _lastByteTimestamp);
        return last > attemptStart && Options.TimeProvider.GetElapsedTime(last) < Options.StallTimeout;
    }

    /// <summary>Hiçbir worker'dan StallTimeout süresince bayt gelmedi mi (hiç gelmediyse de true): "hepsi durdu" ölçütü.</summary>
    public bool NoRecentProgress()
    {
        if (Volatile.Read(ref _bucketWaiters) > 0)
        {
            return false; // hız kovasında bekleyen worker var: veri alınmış, kısıtlama bekliyor
        }

        var last = Volatile.Read(ref _lastByteTimestamp);
        return last == 0 || Options.TimeProvider.GetElapsedTime(last) >= Options.StallTimeout;
    }

    /// <summary>İş kalmadığı halde iş bekleyen (yuvasız) worker sayısı.</summary>
    public int IdleWorkers => Volatile.Read(ref _idleWorkers);

    /// <summary>Bir sonraki iş değişikliği sinyali; <see cref="NotifyWorkChanged"/> tamamlar. Durumu denetlemeden ÖNCE alınmalıdır.</summary>
    public Task WorkChanged => Volatile.Read(ref _workChanged).Task;

    public void NotifyWorkChanged() => Interlocked.Exchange(ref _workChanged, NewSignal()).TrySetResult();

    public void EnterIdle() => Interlocked.Increment(ref _idleWorkers);

    public void LeaveIdle() => Interlocked.Decrement(ref _idleWorkers);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Teşhis kaydı; null = kapalı (her çağrı noktası önce buna bakar).</summary>
    public IDownloadTrace? Trace { get; } = options.Trace;

    /// <summary>Trace için indirme genelinde artan HTTP istek kimliği (probe ile ortak sayaç; yalnız kayıt açıkken çağrılır).</summary>
    public int NextRequestId() => Probe.NextRequestId();

    /// <summary>Trace açıkken verilen istek kimliği sayısı (kapalıyken 0).</summary>
    public int RequestCount => Probe.IssuedIds;

    public DownloadRequest Request { get; } = request;

    public DownloadEngineOptions Options { get; } = options;

    public HttpProbe Probe { get; } = probe;

    public UrlRefresher Refresher { get; } = refresher;

    public RandomAccessFileWriter Writer { get; } = writer;

    public SegmentManager Manager { get; } = manager;

    /// <summary>İndirme başına hız kovası (her zaman vardır; sınırsızken beklemez).</summary>
    public SharedTokenBucket Bucket { get; } = bucket;

    /// <summary>Hız sınırı (indirme başına ya da küresel) şu an uygulanıyor mu. K6: true iken yavaşlık kuralı kapalı.</summary>
    public bool IsThrottled => Bucket.IsLimited || (Options.SharedBucket?.IsLimited ?? false);

    /// <summary>Tek okumanın üst sınırı: hız sınırı varken küçük okumalar (adil/akıcı kısma); sınırsızken tampon boyu.</summary>
    public int ReadCap(int bufferLength)
    {
        var cap = bufferLength;
        if (Bucket.IsLimited)
        {
            cap = Math.Min(cap, (int)Math.Clamp(Bucket.BytesPerSecond / 8, 4096, bufferLength));
        }

        if (Options.SharedBucket is { IsLimited: true } shared)
        {
            cap = Math.Min(cap, (int)Math.Clamp(shared.BytesPerSecond / 8, 4096, bufferLength));
        }

        return cap;
    }

    /// <summary>Önce indirme kovası, sonra küresel kova (ikisi de sınırsızsa beklemez).</summary>
    public async ValueTask ConsumeAsync(int bytes, CancellationToken ct)
    {
        // Hız kovası beklemesi durma sayılmaz (watchdog'daki activity.Throttled ile aynı ölçüt): bekleyen worker varken "hepsi durdu" denmez.
        Interlocked.Increment(ref _bucketWaiters);
        try
        {
            await Bucket.ConsumeAsync(bytes, ct).ConfigureAwait(false);
            if (Options.SharedBucket is { } shared)
            {
                await shared.ConsumeAsync(bytes, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            // Önce zaman damgası, sonra sayaç: bekleme > StallTimeout sürse bile çıkış anında "bayt yok" görünmesin.
            Interlocked.Exchange(ref _lastByteTimestamp, Options.TimeProvider.GetTimestamp());
            Interlocked.Decrement(ref _bucketWaiters);
        }
    }

    private int _bucketWaiters;

    public SpeedTracker Speed { get; } = speed;

    public long? TotalBytes { get; } = totalBytes;

    /// <summary>true: Range'li bölünebilir indirme; false: tek bağlantı, Range'siz sıralı GET.</summary>
    public bool RangeMode { get; } = rangeMode;

    /// <summary>Segment GET'lerine eklenen If-Range değeri (güçlü ETag ya da HTTP-date); null = gönderilmez (G3).</summary>
    public string? IfRange { get; } = ifRange;

    /// <summary>Bu indirme bir journal'dan devam ediyor (önceki koşuda sunucunun Range desteği görüldü).</summary>
    public bool Resumed { get; } = resumed;

    /// <summary>Bu oturumda en az bir geçerli 206 görüldü: sunucu Range'i dikkate alıyor.</summary>
    public bool RangeHonored => Volatile.Read(ref _rangeHonored) != 0;

    public void MarkRangeHonored() => Volatile.Write(ref _rangeHonored, 1);

    public int Retries => Volatile.Read(ref _retries);

    public int Stalls => Volatile.Read(ref _stalls);

    public int SlowMarks => Volatile.Read(ref _slowMarks);

    public int ConnectionsUsed => Volatile.Read(ref _connectionsUsed);

    public void AddRetry() => Interlocked.Increment(ref _retries);

    public void AddStall() => Interlocked.Increment(ref _stalls);

    public void AddSlowMark() => Interlocked.Increment(ref _slowMarks);

    public void AddConnectionUsed() => Interlocked.Increment(ref _connectionsUsed);

    /// <summary>Bağlantı kurma + ilk bayt gecikmesi (K3 bölme eşiği için); üstel ortalama.</summary>
    public TimeSpan ConnectOverhead
    {
        get { lock (_ttfbGate) { return TimeSpan.FromSeconds(_ttfbSeconds); } }
    }

    public void RecordConnectOverhead(TimeSpan sample)
    {
        lock (_ttfbGate)
        {
            _ttfbSeconds = _ttfbSeconds <= 0 ? sample.TotalSeconds : (_ttfbSeconds * 0.7) + (sample.TotalSeconds * 0.3);
        }
    }
}

/// <summary>Tek bir bağlantı denemesinin iptal/durma durumu; her deneme kendi nesnesini taşır (eski deneme bayrağı yenisine sızmaz).</summary>
internal sealed class AttemptState(CancellationTokenSource cts, long startTimestamp)
{
    public readonly CancellationTokenSource Cts = cts;
    public readonly long StartTimestamp = startTimestamp;
    public int StalledFlag;
    public int GotBytesFlag;
    public Uri? RequestUri { get; set; }
    public bool AwaitingHeaders { get; set; }
    public bool HasStreamingResponse { get; set; }

    /// <summary>Bu denemede gövdeden en az bir bayt okundu (ilk bayttan önce stall ayrımı için).</summary>
    public bool GotBytes => Volatile.Read(ref GotBytesFlag) != 0;

    public bool WasStalled => Volatile.Read(ref StalledFlag) != 0;
}

/// <summary>Watchdog'un izlediği worker durumu.</summary>
internal sealed class WorkerActivity(int id)
{
    private AttemptState? _attempt;
    private long _lastByteTimestamp;

    public int Id { get; } = id;

    /// <summary>Şu an bir bağlantı denemesinde (istek + okuma) mi? Backoff/bekleme sırasında false.</summary>
    public volatile bool InAttempt;

    /// <summary>Hız kovasını bekliyor: watchdog durma kararı vermez.</summary>
    public volatile bool Throttled;

    public volatile Segment? Segment;

    /// <summary>Yalnız trace: şu anki denemenin istek kimliği (watchdog kaydı için; kapalıyken 0).</summary>
    public int TraceAttemptId;

    public TimeSpan? SlowSince;

    // Kuyruk bölmesi referansı: bu worker'ın son bitirdiği segmentteki ölçülen hız (Speed.ResetWorker'dan ÖNCE yakalanır).
    // Yalnız worker'ın kendi döngüsü okur/yazar.
    private double _lastSegmentBps;
    private long _lastSegmentTimestamp;

    /// <summary>Segment bitişinde ölçülen geçerli (&gt; 0) hızı zaman damgasıyla saklar; 0/bilinmiyor ise önceki referans ve damgası korunur.</summary>
    public void NoteFinishedSegmentSpeed(double bytesPerSecond, long timestamp)
    {
        if (!(bytesPerSecond > 0))
        {
            return; // bilinmeyen ölçüm (ör. 256 KiB altı küçük parça) önceki geçerli referansı ezmez
        }

        _lastSegmentBps = bytesPerSecond;
        _lastSegmentTimestamp = timestamp;
    }

    /// <summary>Son bitirilen segmentin hızı; <paramref name="maxAge"/>'den eskiyse ya da yoksa 0.</summary>
    public double FinishedSegmentSpeed(TimeProvider time, TimeSpan maxAge) =>
        _lastSegmentTimestamp != 0 && time.GetElapsedTime(_lastSegmentTimestamp) <= maxAge ? _lastSegmentBps : 0;

    public long LastByteTimestamp => Volatile.Read(ref _lastByteTimestamp);

    public void Touch(TimeProvider time) => Volatile.Write(ref _lastByteTimestamp, time.GetTimestamp());

    public AttemptState BeginAttempt(CancellationTokenSource cts, TimeProvider time)
    {
        var state = new AttemptState(cts, time.GetTimestamp());
        Volatile.Write(ref _attempt, state);
        Throttled = false;
        Touch(time);
        InAttempt = true;
        return state;
    }

    /// <summary>Mevcut denemede bayt alındı.</summary>
    public void MarkBytes()
    {
        if (Volatile.Read(ref _attempt) is { } attempt)
        {
            Volatile.Write(ref attempt.GotBytesFlag, 1);
        }
    }

    public void EndAttempt()
    {
        InAttempt = false;
        Throttled = false;
        Volatile.Write(ref _attempt, null);
    }

    /// <summary>Watchdog: mevcut denemeyi durma nedeniyle iptal eder.</summary>
    /// <returns>Bu çağrı iptali başlattıysa true (aynı denemede tekrar sayılmaz).</returns>
    public bool CancelStalled()
    {
        var attempt = Volatile.Read(ref _attempt);
        if (attempt is null || Interlocked.Exchange(ref attempt.StalledFlag, 1) != 0)
        {
            return false;
        }

        try
        {
            attempt.Cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Deneme tam bu sırada bitti.
        }

        return true;
    }
}
