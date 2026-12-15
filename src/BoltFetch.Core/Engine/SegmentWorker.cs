using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using BoltFetch.Storage;
using BoltFetch.Telemetry;

namespace BoltFetch.Engine;

/// <summary>Geçici (yeniden denenebilir) hata: 5xx, bozuk Content-Range, erken kapanan akış vb.</summary>
internal sealed class TransientFailureException(string message, Exception? inner = null, TimeSpan? retryAfter = null, bool isStall = false)
    : Exception(message, inner)
{
    /// <summary>Hataya yol açan HTTP durumu (yalnız teşhis kaydı için); yoksa null.</summary>
    public int? HttpStatus { get; init; }

    /// <summary>Watchdog'un mutlak durma (sıfır-ilerleme) nedeniyle iptal ettiği deneme.</summary>
    public bool IsStall { get; } = isStall;

    /// <summary>Sunucunun Retry-After ile istediği bekleme (503); yoksa null.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Sessiz eşzamanlılık sınırı: ilk bayttan önce durma veya tekrarlanan başlık öncesi kopma, diğer worker'lar ilerlerken.
/// İlerlemesiz hata sayacı tüketilmez. Başlık öncesi kapanışta sınır gözlenen kapasiteye göre düşer.
/// </summary>
internal sealed class SilentLimitException(string message, int? observedCapacity = null, Exception? inner = null) : Exception(message, inner)
{
    public int? ObservedCapacity { get; } = observedCapacity;
}

/// <summary>429: sunucu hız sınırı uyguluyor. Normal hata sayacını tüketmez; bağlantı sınırı düşürülür.</summary>
internal sealed class RateLimitedException(string message, TimeSpan? retryAfter, int streaming, int awaitingHeaders, Uri? host = null) : Exception(message)
{
    /// <summary>429'u veren yanıtın (yönlendirme sonrası) adresi.</summary>
    public Uri? Host { get; } = host;

    public TimeSpan? RetryAfter { get; } = retryAfter;
    public int Streaming { get; } = streaming;
    public int AwaitingHeaders { get; } = awaitingHeaders;
}

/// <summary>403/410: imzalı URL süresi dolmuş olabilir; re-probe gerekir (G2).</summary>
internal sealed class ReProbeRequiredException(int generation, HttpStatusCode status)
    : Exception($"Sunucu {(int)status} döndü; bağlantı yenilenmeli.")
{
    public int Generation { get; } = generation;

    public HttpStatusCode Status { get; } = status;
}

/// <summary>
/// Bir bağlantı slotu: sırayla segment alır (başta Pending, sonra çalınan) ve her biri için
/// K4 doğrulaması, K2 kırpma, K1 çift ofset, G2 re-probe ve geçici hatalarda üstel geri çekilmeli yeniden deneme uygular.
/// </summary>
internal sealed class SegmentWorker(DownloadSession session, WorkerActivity activity)
{
    private readonly TimeProvider _time = session.Options.TimeProvider;
    private static readonly TimeSpan TailReferenceMaxAge = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TailRecheckInterval = TimeSpan.FromMilliseconds(25);

    private long _attemptPersistedBytes;
    private bool _holdsSlot;
    private bool _yieldingSlot;
    private bool _attemptSolo;

    // Aralıklı Retry-After kipinde (RequestGate) bu denemenin bileti; yanıt akmaya başlayınca ya da deneme bitince bırakılır.
    private RequestGate.Ticket? _ticket;

    // Kapasite sinyalinde (başka bağlantılar var) parça havuza geri verilir; bekleme parçasız ve yuvasız yapılır.
    // _yieldingSlot'tan ayrı tutulur (o, sınır düşüşünde yuva iadesi içindir).
    private bool _segmentReturned;
    private TimeSpan _parkDelay;

    private bool _gotHeaders;
    private bool _lastRetryWasFast; // bu kopma serisinde hızlı hak kullanıldı mı (deneme >= FastRetrySeriesReset sürerse seri sıfırlanır)
    private long _attemptStart;
    private static readonly TimeSpan FastRetrySeriesReset = TimeSpan.FromSeconds(1);

    // Trace durumu: HTTP istek kimliği, segment içi deneme no, başlangıç zamanı ve istenen aralığın (dışlayıcı) sonu.
    private int _attemptId;
    private int _segTry;
    private long _attemptTs;
    private long _requestEnd;

    public async Task RunAsync(CancellationToken ct)
    {
        var usedAny = false;
        while (!ct.IsCancellationRequested)
        {
            var changed = session.WorkChanged; // yuva/iş denetiminden ÖNCE: kaçan uyandırma olmasın
            await EnterSlotAsync(ct).ConfigureAwait(false);
            var acquired = false;
            try
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                var tr = session.Trace;
                // Kuyruk kuralı referansı: bu worker'ın son bitirdiği segmentin hızı (5 sn'den eskiyse yok); hız sınırı etkinse kural kapalı.
                var tail = new TailSplitContext(activity.FinishedSegmentSpeed(_time, TailReferenceMaxAge), !session.IsThrottled);
                acquired = session.Manager.TryAcquire(out var segment, out _, out var split, tr is not null, tail);
                if (tr is not null && split is { } decision)
                {
                    TraceSplit(tr, decision);
                }

                if (!acquired)
                {
                    if (!session.Manager.HasOutstandingWork)
                    {
                        return; // gerçekten iş kalmadı
                    }
                }
                else
                {
                    if (!usedAny)
                    {
                        usedAny = true;
                        session.AddConnectionUsed();
                    }

                    activity.Segment = segment;
                    try
                    {
                        _segmentReturned = false;
                        await RunSegmentAsync(segment!, ct).ConfigureAwait(false);
                        if (_segmentReturned)
                        {
                            // Parça RunSegmentAsync içinde zaten havuza verildi (kapasite sinyali); bekleme yuva bırakıldıktan sonra.
                        }
                        else if (_yieldingSlot)
                        {
                            session.Manager.ReturnToPending(segment!);
                        }
                        else
                        {
                            // Bitirilen segmentin hızı kuyruk bölmesine referans olur; kurban hızıyla aynı tanım.
                            activity.NoteFinishedSegmentSpeed(session.Manager.MeasureSegmentSpeed(segment!), _time.GetTimestamp());
                        }
                    }
                    finally
                    {
                        activity.Segment = null;
                        session.Speed.ResetWorker(activity.Id);
                    }

                    session.NotifyWorkChanged(); // segment bitti ya da geri verildi: boşta bekleyenler yeniden baksın
                }
            }
            finally
            {
                LeaveSlot();
            }

            if (_segmentReturned)
            {
                _segmentReturned = false;
                await ParkWithoutSegmentAsync(_parkDelay, ct).ConfigureAwait(false);
                continue;
            }

            if (!acquired)
            {
                // İş var ama şu an alınabilir parça yok (başkaları çalışıyor): yuvayı tutmadan bekle. Sınır sonra artsa ya da
                // bölme eşiği düşse kapasite kullanılabilsin diye çıkma; iş bitince/iptalde uyanıp çıkılır.
                await WaitForWorkAsync(changed, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task WaitForWorkAsync(Task changed, CancellationToken ct)
    {
        session.EnterIdle();
        try
        {
            if (!session.IsThrottled
                && session.Manager.TailRecheckUseful(activity.FinishedSegmentSpeed(_time, TailReferenceMaxAge)))
            {
                // Kurban hızı zamanla ölçülebilir hale gelir (olay yok): kısa aralıkla yeniden bak (algılama boşluğu: 250 ms izleyici turu yerine ~25 ms).
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var tick = Task.Delay(TailRecheckInterval, _time, cts.Token);
                try
                {
                    await Task.WhenAny(changed, tick).ConfigureAwait(false);
                }
                finally
                {
                    cts.Cancel();
                }

                ct.ThrowIfCancellationRequested();
                return;
            }

            await changed.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // İptal: döngü koşulu çıkışı sağlar.
        }
        finally
        {
            session.LeaveIdle();
        }
    }

    /// <summary>
    /// Parçasız ve yuvasız bekleme (kapasite sinyali sonrası). İş bitince (başkaları her şeyi indirince) ya da iptalde erken uyanır;
    /// iptal temiz çıkar (döngü koşulu çıkışı sağlar).
    /// </summary>
    // Not: park eden worker bilinçli olarak IdleWorkers'a (EnterIdle) girmez; boşta bekleyen değil, süreli geri çekilmedir ve
    // bölme kararlarında "boşta worker" sayılması kapasiteyi yanlış okutur.
    private async Task ParkWithoutSegmentAsync(TimeSpan delay, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delayTask = Task.Delay(delay, _time, cts.Token);
        try
        {
            while (!delayTask.IsCompleted)
            {
                var changed = session.WorkChanged; // iş denetiminden ÖNCE
                if (!session.Manager.HasOutstandingWork)
                {
                    cts.Cancel();
                    break;
                }

                await Task.WhenAny(delayTask, changed).ConfigureAwait(false);
            }

            await delayTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // İptal ya da iş bitti: ana döngü çıkışı belirler.
        }
    }

    private void TraceSplit(IDownloadTrace tr, SplitTraceInfo d) =>
        tr.Write(
            "split", activity.Id, d.NewSegmentId, 0,
            ("decision", d.Decision), ("result", d.Outcome), ("reason", d.Reason), ("victim", d.VictimId), ("victim_remaining", d.VictimRemaining),
            ("victim_bps", d.Reason is "tail" or "takeover" ? d.VictimBps : null), ("ref_bps", d.RefBps > 0 ? d.RefBps : null),
            ("eta_ms", d.Reason is "tail" or "takeover" ? d.EtaMs : null),
            ("threshold", d.Threshold), ("cost_bytes", d.CostBytes), ("victim_slow", d.VictimSlow),
            ("new_start", d.NewStart), ("new_end", d.NewEnd), ("active_segments", d.ActiveSegments),
            ("idle_workers", session.IdleWorkers), ("limit", session.Gate.Limit));

    private async Task EnterSlotAsync(CancellationToken ct)
    {
        if (session.Trace is { } tr)
        {
            await EnterSlotTracedAsync(tr, ct).ConfigureAwait(false);
            return;
        }

        await session.Gate.EnterAsync(ct).ConfigureAwait(false);
        _holdsSlot = true;
    }

    /// <summary>
    /// Trace açıkken yuva girişi: kuyruğa gerçekten girildiğinde (<c>phase=queued</c>) ve bekleme bittiğinde
    /// (<c>phase=end</c>, <c>result=acquired|cancelled</c>, <c>wait_ms</c>) olay yazar. Beklemesiz girişte olay yoktur.
    /// </summary>
    private async Task EnterSlotTracedAsync(IDownloadTrace tr, CancellationToken ct)
    {
        var t0 = Stopwatch.GetTimestamp();
        var queued = false;
        try
        {
            await session.Gate.EnterAsync(ct, () =>
            {
                queued = true;
                tr.Write("slot_wait", activity.Id, -1, 0, ("phase", "queued"), ("limit", session.Gate.Limit));
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (queued)
            {
                tr.Write(
                    "slot_wait", activity.Id, -1, 0,
                    ("phase", "end"), ("result", "cancelled"), ("wait_ms", Stopwatch.GetElapsedTime(t0).TotalMilliseconds));
            }

            throw;
        }

        _holdsSlot = true;
        if (queued)
        {
            tr.Write(
                "slot_wait", activity.Id, -1, 0,
                ("phase", "end"), ("result", "acquired"), ("wait_ms", Stopwatch.GetElapsedTime(t0).TotalMilliseconds), ("limit", session.Gate.Limit));
        }
    }

    private void LeaveSlot()
    {
        if (_holdsSlot)
        {
            _holdsSlot = false;
            session.Gate.Leave(_yieldingSlot);
            _yieldingSlot = false;
        }
    }

    /// <summary>Bekleme boyunca bağlantı yuvasını bırakır (sınır düşmüşse başkası kullanır), sonra yeniden yuva bekler.</summary>
    private async Task WaitReleasingSlotAsync(TimeSpan delay, CancellationToken ct)
    {
        LeaveSlot();
        await Task.Delay(delay, _time, ct).ConfigureAwait(false);
        await EnterSlotAsync(ct).ConfigureAwait(false);
    }

    private async Task RunSegmentAsync(Segment segment, CancellationToken ct)
    {
        var options = session.Options;
        var failures = segment.CarriedFailures; // kapasite sinyaliyle geri verilip yeniden alınmış parçanın sayaçları sürer
        var reProbes = segment.CarriedReProbes;
        _lastRetryWasFast = false;
        segment.CarriedFailures = 0;
        segment.CarriedReProbes = 0;
        var furthest = segment.PersistedOffset; // sıralı modda önceki denemelerin ulaştığı en ileri ofset
        if (session.Trace is not null)
        {
            _segTry = 0;
        }

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Exception? transient = null;
            int? refreshGeneration = null;
            _attemptPersistedBytes = 0;
            if (session.Trace is not null)
            {
                _segTry++;
            }

            try
            {
                await AttemptAsync(segment, ct).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ReProbeRequiredException rp)
            {
                if (MadeProgress(segment, ref furthest))
                {
                    reProbes = 0;
                }

                if (++reProbes > options.MaxReProbes)
                {
                    throw new BoltFetchException(
                        BoltFetchErrorCode.HttpStatus,
                        $"Sunucu yenilenen bağlantılarda da {(int)rp.Status} döndürmeye devam ediyor.",
                        rp.Status);
                }

                refreshGeneration = rp.Generation;
            }
            catch (Exception ex) when (ex is RateLimitedException or SilentLimitException)
            {
                MadeProgress(segment, ref furthest);
                var rl = ex as RateLimitedException;
                var observedCapacity = (ex as SilentLimitException)?.ObservedCapacity;
                var signal = rl is not null
                    ? session.OnRateLimited(_attemptSolo, rl.Streaming, rl.AwaitingHeaders)
                    : session.OnSilentLimit(_attemptSolo, observedCapacity);
                if (signal.SoloStreak > options.MaxRateLimitRetries)
                {
                    throw new BoltFetchException(
                        BoltFetchErrorCode.RateLimited,
                        rl is not null
                            ? $"Sunucu hız sınırı uyguluyor (429); tek bağlantıda bile {signal.SoloStreak} kez ilerleme kaydedilemedi."
                            : $"Sunucu eşzamanlılık sınırı uyguluyor (yanıt gelmedi); tek bağlantıda bile {signal.SoloStreak} kez ilerleme kaydedilemedi.",
                        rl is not null ? HttpStatusCode.TooManyRequests : null,
                        ex);
                }

                if (rl is null)
                {
                    session.AddRetry();
                }

                // TCP kapanışlarında normal ağ hatası bekleme ölçeği, 429 ve watchdog için mevcut ölçek kullanılır.
                var baseDelay = observedCapacity is not null ? options.RetryBaseDelay : options.RateLimitBaseDelay;
                var maxDelay = observedCapacity is not null ? options.RetryMaxDelay : options.RateLimitMaxDelay;
                var backoff = TimeSpan.FromTicks(Math.Min(
                    maxDelay.Ticks, baseDelay.Ticks * (1L << Math.Clamp(signal.BackoffStreak - 1, 0, 20))));
                var wait = rl?.RetryAfter is { } serverWait && serverWait > backoff ? serverWait : backoff; // Retry-After: 0 sıkı döngü yapmaz
                if (rl is not null)
                {
                    // yeni istekler (diğer worker'lar dahil) en az bu kadar bekler; host belleğine (sınır düşürüldükten sonraki etkin sınırla) yazılır
                    session.RequestGate.OnRateLimited(wait, rl.RetryAfter, rl.Host ?? session.Request.Uri);
                }

                if (rl is not null)
                {
                    session.ReportServerBusy(wait);
                }

                var releaseSegment = session.RangeMode
                    && (rl is not null ? rl.Streaming + rl.AwaitingHeaders > 0 : observedCapacity > 0);
                session.Trace?.Write(
                    "retry_wait", activity.Id, segment.Id, _attemptId,
                    ("reason", rl is not null ? "rate_limit" : "silent_limit"), ("delay_ms", wait.TotalMilliseconds),
                    ("before_response_headers", !_gotHeaders),
                    ("retry_after", rl?.RetryAfter is not null), ("retry_after_ms", rl?.RetryAfter?.TotalMilliseconds),
                    ("backoff_streak", signal.BackoffStreak), ("solo_streak", signal.SoloStreak), ("reduced", signal.Reduced),
                    ("released", releaseSegment));
                if (releaseSegment)
                {
                    // Başka bağlantılar var (kapasite gözlendi): parçayı bırak, bekleme parçasız ve yuvasız yapılsın.
                    // Olay ve sayaçlar ReturnToPending'den ÖNCE: sonrasında başka worker parçayı alıp ofseti ilerletebilir.
                    session.Trace?.Write(
                        "segment_return", activity.Id, segment.Id, _attemptId,
                        ("persisted", segment.PersistedOffset), ("reason", rl is not null ? "rate_limit" : "silent_limit"),
                        ("delay_ms", wait.TotalMilliseconds));
                    segment.CarriedFailures = failures; // ilerlemesiz hata sayaçları yeni sahibine devredilir
                    segment.CarriedReProbes = reProbes;
                    session.Manager.ReturnToPending(segment);
                    _segmentReturned = true;
                    _parkDelay = wait;
                    return;
                }

                await WaitReleasingSlotAsync(wait, ct).ConfigureAwait(false);
                continue; // hata sayacı (failures) tüketilmez
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                transient = ex;
            }

            if (refreshGeneration is { } generation)
            {
                session.Trace?.Write("retry_wait", activity.Id, segment.Id, _attemptId, ("reason", "reprobe"), ("delay_ms", 0), ("retry_after", false));
                try
                {
                    // Re-probe'un her HTTP gönderimi (HEAD/GET) HttpProbe içinde kapıdan geçer.
                    await session.Refresher.RefreshAsync(generation, ct).ConfigureAwait(false);
                    continue;
                }
                catch (Exception ex) when (IsTransient(ex) && !ct.IsCancellationRequested)
                {
                    transient = ex; // probe geçici hata verdi: normal yeniden deneme yoluna düş
                }
            }

            var progressed = MadeProgress(segment, ref furthest);
            if (progressed)
            {
                failures = 0;
            }

            if (++failures > options.MaxRetries)
            {
                if ((transient is TransientFailureException { IsStall: true } || IsConnectFailure(transient!))
                    && session.NoRecentProgress())
                {
                    // Her şey durdu: yalnız bu segment değil, hiçbir worker StallTimeout süresince bayt almadı.
                    throw new BoltFetchException(
                        BoltFetchErrorCode.AllStalled,
                        $"Sunucu yanıt vermeyi kesti: hiçbir bağlantıdan {options.StallTimeout.TotalSeconds:0.#} sn boyunca veri gelmedi "
                        + $"({options.MaxRetries} yeniden deneme sonuçsuz). Yarım kalan indirme korundu; daha sonra 'resume' ile devam edin.",
                        inner: transient);
                }

                throw new BoltFetchException(
                    BoltFetchErrorCode.RetriesExhausted,
                    $"Segment {segment.Id} {options.MaxRetries} yeniden denemeden sonra da indirilemedi: {transient!.Message}",
                    inner: transient);
            }

            session.AddRetry();
            session.ReportUnreachable(failures, options.MaxRetries);
            // Gövde akarken (bu denemede ilerleme var) kopan bağlantının ilk yeniden denemesi beklemesizdir; ardışık ikinci hızlı deneme
            // (ilerleme-kopma-ilerleme-kopma döngüsünde sıkı döngü olmasın) ve sonraki hatalar mevcut üstel beklemeyi kullanır.
            if (_time.GetElapsedTime(_attemptStart) >= FastRetrySeriesReset)
            {
                _lastRetryWasFast = false; // deneme uzun süre sağlıklı aktı: yeni kopma serisi
            }

            var fastRetry = progressed && failures == 1 && !_lastRetryWasFast
                && transient is not TransientFailureException { RetryAfter: not null }
                && transient is not TransientFailureException { IsStall: true };
            _lastRetryWasFast |= fastRetry;
            var delay = fastRetry
                ? TimeSpan.Zero
                : transient is TransientFailureException { RetryAfter: { } retryAfter }
                    ? retryAfter
                    : TimeSpan.FromTicks(Math.Min(
                        options.RetryMaxDelay.Ticks,
                        options.RetryBaseDelay.Ticks * (1L << Math.Min(failures - 1, 20))));
            session.Trace?.Write(
                "retry_wait", activity.Id, segment.Id, _attemptId,
                ("reason", fastRetry ? "drop_fast" : "transient"), ("error", TraceError.From(transient!).Type), ("status", TraceError.From(transient!).Status),
                ("socket", TraceError.From(transient!).Socket), ("http_error", TraceError.From(transient!).HttpError),
                ("delay_ms", delay.TotalMilliseconds), ("retry_after", transient is TransientFailureException { RetryAfter: not null }),
                ("stall", transient is TransientFailureException { IsStall: true }), ("failures", failures));
            await Task.Delay(delay, _time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Range modunda: bu denemede diske bir şey yazıldı mı. Sıralı modda her deneme baştan başladığından, yalnız önceki
    /// denemelerin ulaştığı en ileri ofseti AŞARSA ilerleme sayılır (aksi halde sürekli kopan sunucuda sonsuz döngü olurdu).
    /// </summary>
    private bool MadeProgress(Segment segment, ref long furthest)
    {
        if (session.RangeMode)
        {
            return _attemptPersistedBytes > 0;
        }

        var persisted = segment.PersistedOffset;
        if (persisted > furthest)
        {
            furthest = persisted;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Bağlantı kurulamadı / kurulum zaman aşımı (sunucu IP'yi düşürdü): hiçbir bağlantıdan veri gelmiyorsa kullanıcıya "yanıt vermeyi kesti"
    /// (<see cref="BoltFetchErrorCode.AllStalled"/>) denir; HTTP durum hataları ve sunucu kapanışları buna girmez.
    /// </summary>
    private static bool IsConnectFailure(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case System.Net.Sockets.SocketException
                {
                    SocketErrorCode: System.Net.Sockets.SocketError.TimedOut or System.Net.Sockets.SocketError.HostUnreachable
                        or System.Net.Sockets.SocketError.NetworkUnreachable or System.Net.Sockets.SocketError.ConnectionRefused
                }:
                case TimeoutException:
                    return true; // bağlantı KURULAMADI (ConnectTimeout dahil); kurulmuş bağlantının kapanması/sıfırlanması bunun dışındadır
            }
        }

        return false;
    }

    private static bool IsTransient(Exception ex) =>
        ex is TransientFailureException or HttpRequestException or IOException or OperationCanceledException or TimeoutException;

    private void ReleaseTicket() => Interlocked.Exchange(ref _ticket, null)?.Dispose();

    /// <summary>
    /// Yeni istek göndermeden önce Retry-After kapısı (aralıklı kipte) beklenir. Bekleme deneme BAŞLAMADAN yapılır: watchdog
    /// (InAttempt), bağlantı sayacı ve tek-bağlantı hata serisi (<c>OnSignal</c>) kapı beklemesinden etkilenmez.
    /// </summary>
    private async Task AttemptAsync(Segment segment, CancellationToken ct)
    {
        _ticket = await session.RequestGate.AcquireAsync(ct).ConfigureAwait(false);
        try
        {
            await AttemptCoreAsync(segment, ct).ConfigureAwait(false);
        }
        finally
        {
            ReleaseTicket();
        }
    }

    private async Task AttemptCoreAsync(Segment segment, CancellationToken ct)
    {
        var manager = session.Manager;
        if (!session.RangeMode)
        {
            manager.Reset(segment); // Range yok: yeniden denemede baştan; aynı baytlar aynı ofsetlere yazılır.
        }

        manager.RewindToPersisted(segment); // alınıp yazılmamış boşluk asla atlanmasın
        var (start, end) = manager.GetRemaining(segment);
        if (session.RangeMode && start >= end)
        {
            manager.Complete(segment); // istenecek bayt kalmadı
            return;
        }

        _attemptSolo = session.Gate.Limit <= 1; // yuva elimizde: sınır 1 ise bu deneme gerçekten tek bağlantı
        _gotHeaders = false;
        var tr = session.Trace;
        if (tr is not null)
        {
            _attemptId = session.NextRequestId();
            _requestEnd = end;
            _attemptTs = Stopwatch.GetTimestamp();
        }

        _attemptStart = _time.GetTimestamp();

        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var attempt = activity.BeginAttempt(attemptCts, _time);
        if (tr is not null)
        {
            activity.TraceAttemptId = _attemptId;
        }

        try
        {
            try
            {
                await DownloadRangeAsync(segment, start, end, attempt, attemptCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && attempt.WasStalled)
            {
                if (!attempt.GotBytes && session.OthersProgressedSince(attempt.StartTimestamp))
                {
                    // İlk bayttan önce stall + başkaları ilerliyor = sunucunun sessiz eşzamanlılık sınırı (429 göndermeden askıda tutma).
                    throw new SilentLimitException("Yanıt gelmedi (watchdog) ama diğer bağlantılar ilerliyor: sessiz eşzamanlılık sınırı.");
                }

                throw new TransientFailureException("Bağlantı durdu (watchdog: bayt gelmedi).", isStall: true);
            }
            catch (Exception ex) when (!_gotHeaders && !attemptCts.IsCancellationRequested && session.RangeMode
                && attempt.RequestUri is { } uri && IsPreHeaderConnectionClose(ex)
                && session.IsRepeatedPreHeaderClose(uri, attempt.StartTimestamp))
            {
                throw new SilentLimitException("Diğer bağlantılar ilerlerken yanıt başlıklarından önce bağlantı tekrar kapandı.",
                    session.StreamingResponses, ex);
            }
            finally
            {
                if (attempt.AwaitingHeaders)
                {
                    session.EndAwaitingHeaders(attempt);
                }
                else if (attempt.HasStreamingResponse)
                {
                    session.EndStreamingResponse();
                }

                activity.EndAttempt();
            }

            if (tr is not null)
            {
                // Bölme kurbanı yeni (daha küçük) End'e ulaşıp bittiyse neden "split", aksi halde "completed".
                var split = manager.GetEnd(segment) < _requestEnd;
                tr.Write(
                    "close", activity.Id, segment.Id, _attemptId,
                    ("reason", _yieldingSlot ? "user_limit" : split ? "split" : "completed"),
                    ("before_response_headers", false), ("got_bytes", attempt.GotBytes),
                    ("persisted", _attemptPersistedBytes), ("dur_ms", Stopwatch.GetElapsedTime(_attemptTs).TotalMilliseconds));
            }
        }
        catch (Exception ex) when (tr is not null)
        {
            // Sınıflandırma (stall/silent limit dönüşümü) ve EndAttempt tamamlandıktan SONRA yazılır; akışı değiştirmez.
            TraceFailedClose(tr, ex, segment, attempt, ct);
            throw;
        }
    }

    private void TraceFailedClose(IDownloadTrace tr, Exception ex, Segment segment, AttemptState attempt, CancellationToken ct)
    {
        var reason = ex switch
        {
            OperationCanceledException when ct.IsCancellationRequested => "cancelled",
            OperationCanceledException => "aborted",
            SilentLimitException { ObservedCapacity: not null } => "silent_limit",
            SilentLimitException => "stalled",
            TransientFailureException { IsStall: true } => "stalled",
            ReProbeRequiredException => "reprobe",
            RateLimitedException => "rate_limited",
            _ => "error",
        };
        var error = TraceError.From(ex);
        tr.Write(
            "close", activity.Id, segment.Id, _attemptId,
            ("reason", reason), ("before_response_headers", !_gotHeaders), ("got_bytes", attempt.GotBytes),
            ("silent_limit", ex is SilentLimitException), ("error", error.Type), ("status", error.Status), ("socket", error.Socket),
            ("http_error", error.HttpError), ("code", error.Code),
            ("persisted", _attemptPersistedBytes), ("dur_ms", Stopwatch.GetElapsedTime(_attemptTs).TotalMilliseconds));
    }

    private static bool IsPreHeaderConnectionClose(Exception error)
    {
        for (Exception? ex = error; ex is not null; ex = ex.InnerException)
        {
            switch (ex)
            {
                case HttpRequestException { StatusCode: not null }:
                    return false;
                case HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded }:
                case HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded }:
                case EndOfStreamException:
                case SocketException { SocketErrorCode: SocketError.ConnectionRefused or SocketError.ConnectionReset
                    or SocketError.ConnectionAborted or SocketError.NetworkReset }:
                    return true;
            }
        }

        return false;
    }

    private async Task DownloadRangeAsync(Segment segment, long start, long end, AttemptState attempt, CancellationToken token)
    {
        var manager = session.Manager;
        var url = session.Refresher.Current;
        var tr = session.Trace;
        tr?.Write(
            "range", activity.Id, segment.Id, _attemptId,
            ("start", start), ("end", end), ("bytes", end - start), ("try", _segTry), ("range_mode", session.RangeMode),
            ("seg_start", segment.Start), ("seg_end", manager.GetEnd(segment)));
        tr?.Write(
            "connect", activity.Id, segment.Id, _attemptId,
            ("url", TraceSanitizer.Url(url.Uri)), ("generation", url.Generation), ("limit", session.Gate.Limit), ("solo", _attemptSolo));
        var sent = _time.GetTimestamp();

        session.StartAwaitingHeaders(attempt);
        using var redirected = await session.Probe.SendFollowingRedirectsAsync(
            session.Request,
            HttpMethod.Get,
            session.RangeMode ? (start, end - 1) : null,
            url.Uri,
            url.HeadersKept,
            token,
            session.RangeMode ? session.IfRange : null,
            tr is null ? null : new TraceRequestInfo("segment", activity.Id, segment.Id, _attemptId), attempt).ConfigureAwait(false);
        _gotHeaders = true;
        var response = redirected.Response;
        var rateLimited = response.StatusCode == HttpStatusCode.TooManyRequests;
        var streaming = false;
        (int Streaming, int AwaitingHeaders) observation;
        try
        {
            if (!rateLimited)
            {
                ValidateResponse(response, start, end, url.Generation);
                streaming = true;
            }
        }
        finally
        {
            observation = session.EndAwaitingHeaders(attempt, streaming);
            var ttfb = _time.GetElapsedTime(sent);
            session.RecordConnectOverhead(ttfb);
            tr?.Write(
                "headers", activity.Id, segment.Id, _attemptId,
                ("status", (int)response.StatusCode), ("content_length", response.Content.Headers.ContentLength),
                ("content_range", response.Content.Headers.ContentRange?.ToString()), ("http", response.Version.ToString()),
                ("retry_after", response.Headers.RetryAfter is not null), ("ttfb_ms", ttfb.TotalMilliseconds));
        }

        if (rateLimited)
        {
            var retryAfter = ParseRetryAfter(response);
            // Kapı HEMEN kapanır (bilet bırakılmadan önce): sıradaki istek kapanma süresini görsün.
            session.RequestGate.OnRateLimited(retryAfter ?? TimeSpan.Zero, retryAfter, response.RequestMessage?.RequestUri); // asgari pozitif kapanmayı kapı uygular
            throw new RateLimitedException(
                $"Sunucu 429 {response.ReasonPhrase} döndü.", retryAfter, observation.Streaming, observation.AwaitingHeaders, response.RequestMessage?.RequestUri);
        }

        var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = ArrayPool<byte>.Shared.Rent(StorageConstants.WriteBufferSize);
            var count = 0;
            var bufferStart = start; // buffer[0]'ın dosya ofseti (== PersistedOffset)
            var received = start;
            var currentEnd = end;
            var unknownLength = !session.RangeMode && session.TotalBytes is null;
            var pendingFirstByte = tr is not null;
            var streamStarted = false;

            async ValueTask FlushAsync()
            {
                if (count == 0)
                {
                    return;
                }

                try
                {
                    await session.Writer.WriteAsync(bufferStart, buffer.AsMemory(0, count), CancellationToken.None).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    throw new BoltFetchException(BoltFetchErrorCode.DiskWriteFailed, $"Dosyaya yazılamadı: {ex.Message}", inner: ex);
                }

                manager.ReportPersisted(segment, bufferStart + count);
                _attemptPersistedBytes += count;
                session.NoteProgress();
                bufferStart += count;
                count = 0;
            }

            try
            {
                while (unknownLength || received < currentEnd)
                {
                    // Host bütçesindeki geçici aşım sırasında fazla worker başına en çok devam eden okuma
                    // arabelleği işlenir. Kalan aralığı devretmeden önce yazılan ofseti kalıcılaştır.
                    if (session.RangeMode && session.Gate.TryReserveYield())
                    {
                        _yieldingSlot = true;
                        await FlushAsync().ConfigureAwait(false);
                        return;
                    }

                    var want = Math.Min(Math.Min(buffer.Length - count, session.ReadCap(buffer.Length)), unknownLength ? int.MaxValue : currentEnd - received);
                    var read = await stream.ReadAsync(buffer.AsMemory(count, (int)want), token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        if (unknownLength)
                        {
                            break;
                        }

                        throw new TransientFailureException($"Akış erken bitti ({received}/{currentEnd}).");
                    }

                    activity.Touch(_time);
                    activity.MarkBytes();
                    session.NoteBytes();
                    if (!streamStarted)
                    {
                        // İlk pozitif gövde okuması: kapıdaki sıradaki istek (aralık dolunca) geçebilir; boş yanıt/hata/iptal finally ile bırakır.
                        streamStarted = true;
                        ReleaseTicket();
                        session.RequestGate.NoteStreamStarted();
                    }

                    session.Speed.Record(activity.Id, read);
                    if (pendingFirstByte)
                    {
                        // Bayt durumu (watchdog'un baktığı) güncellendikten SONRA yazılır: kayıt kilidi beklemesi stall kararını etkilemesin.
                        pendingFirstByte = false;
                        tr!.Write(
                            "first_byte", activity.Id, segment.Id, _attemptId,
                            ("bytes", read), ("since_connect_ms", _time.GetElapsedTime(sent).TotalMilliseconds));
                    }

                    if (session.IsThrottled)
                    {
                        activity.Throttled = true; // kısıtlama beklemesi durma sayılmaz (K6)
                        try
                        {
                            await session.ConsumeAsync(read, token).ConfigureAwait(false);
                        }
                        finally
                        {
                            // Sıra önemli: önce zaman damgası, sonra bayrak. Tersi olursa watchdog, bayrak kalkmış ama damga hâlâ
                            // kısıtlama beklemesinden ÖNCEKİ değerdeyken (uzun bekleme > StallTimeout) yanlışlıkla "durdu" der.
                            activity.Touch(_time);
                            activity.Throttled = false;
                        }
                    }

                    var accepted = manager.ReportReceived(segment, received + read, out currentEnd);
                    count += (int)(accepted - received); // K2: yeni End'i aşan baytlar kesilir
                    received = accepted;

                    if (count == buffer.Length || received >= currentEnd)
                    {
                        await FlushAsync().ConfigureAwait(false);
                    }
                }

                await FlushAsync().ConfigureAwait(false);
                if (unknownLength)
                {
                    manager.CompleteUnknownLength(segment);
                }
                else
                {
                    manager.Complete(segment);
                }
            }
            catch
            {
                // Hata/iptal yolunda alınmış ama yazılmamış veriyi kaybetme (PersistedOffset'e dönüşür).
                await FlushAsync().ConfigureAwait(false);
                throw;
            }
            finally
            {
                if (streamStarted)
                {
                    session.RequestGate.NoteStreamEnded();
                }

                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    /// <summary>Retry-After (saniye veya HTTP-date) → bekleme; <see cref="DownloadEngineOptions.MaxRetryAfter"/> ile sınırlı. Yoksa/geçersizse null.</summary>
    private TimeSpan? ParseRetryAfter(HttpResponseMessage response) =>
        RetryAfterHeader.Parse(response, _time, session.Options.MaxRetryAfter);

    private void ValidateResponse(HttpResponseMessage response, long start, long end, int generation)
    {
        var status = response.StatusCode;
        if (status is HttpStatusCode.Forbidden or HttpStatusCode.Gone)
        {
            throw new ReProbeRequiredException(generation, status);
        }

        if (status == HttpStatusCode.RequestedRangeNotSatisfiable && session.RangeMode)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.RemoteFileChanged, "Sunucu aralığı karşılayamadı (416): uzak dosya değişmiş olabilir.", status);
        }

        if ((int)status >= 500 || status is HttpStatusCode.RequestTimeout)
        {
            throw new TransientFailureException(
                $"Sunucu {(int)status} {response.ReasonPhrase} döndü.",
                retryAfter: status == HttpStatusCode.ServiceUnavailable ? ParseRetryAfter(response) : null) { HttpStatus = (int)status };
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.HttpStatus, $"Sunucu {(int)status} {response.ReasonPhrase} döndü.", status);
        }

        if (session.RangeMode)
        {
            switch (RangeResponseValidator.Validate(response, start, end, session.TotalBytes))
            {
                case RangeValidationResult.Ok:
                    session.MarkRangeHonored();
                    return;
                case RangeValidationResult.NotPartial
                    when status == HttpStatusCode.OK && session.IfRange is not null && (session.Resumed || session.RangeHonored):
                    // G3: sunucunun Range desteği biliniyor ve If-Range gönderildi; tam 200 = doğrulayıcı eşleşmedi = dosya değişti.
                    // (Range desteği hiç görülmediyse 200 "Range yok sayıldı"dır, aşağıdaki RangeNotHonored.)
                    throw new BoltFetchException(
                        BoltFetchErrorCode.RemoteFileChanged,
                        "Sunucu If-Range doğrulayıcısını reddetti (tam 200 döndü): uzak dosya indirme/duraklatma sırasında değişti.", status);
                case RangeValidationResult.NotPartial:
                    throw new BoltFetchException(
                        BoltFetchErrorCode.RangeNotHonored,
                        $"Sunucu Range isteğini yok saydı (durum {(int)status}); parçalı indirme güvenli değil.", status);
                case RangeValidationResult.EncodingNotIdentity:
                    throw new BoltFetchException(
                        BoltFetchErrorCode.ContentEncodingNotIdentity,
                        "Sunucu Content-Encoding uyguladı; bayt aralıkları güvenilir değil.", status);
                case RangeValidationResult.TotalChanged:
                    throw new BoltFetchException(
                        BoltFetchErrorCode.RemoteFileChanged, "Uzak dosyanın toplam boyutu indirme sırasında değişti.", status);
                default:
                    throw new TransientFailureException("Content-Range istenen aralıkla uyumsuz.");
            }
        }

        // Sıralı mod: düz 200 beklenir.
        var encoding = string.Join(", ", response.Content.Headers.ContentEncoding);
        if (!string.IsNullOrWhiteSpace(encoding) && !string.Equals(encoding.Trim(), "identity", StringComparison.OrdinalIgnoreCase))
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.ContentEncodingNotIdentity, "Sunucu Content-Encoding uyguladı; indirme güvenilir değil.", status);
        }

        if (session.TotalBytes is { } total && response.Content.Headers.ContentLength is { } length && length != total)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.RemoteFileChanged, "Uzak dosyanın boyutu probe'dan farklı.", status);
        }
    }
}
