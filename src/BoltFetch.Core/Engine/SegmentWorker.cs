using System.Buffers;
using System.Net;
using BoltFetch.Storage;

namespace BoltFetch.Engine;

/// <summary>Geçici (yeniden denenebilir) hata: 5xx, bozuk Content-Range, erken kapanan akış vb.</summary>
internal sealed class TransientFailureException(string message, Exception? inner = null, TimeSpan? retryAfter = null, bool isStall = false)
    : Exception(message, inner)
{
    /// <summary>Watchdog'un mutlak durma (sıfır-ilerleme) nedeniyle iptal ettiği deneme.</summary>
    public bool IsStall { get; } = isStall;

    /// <summary>Sunucunun Retry-After ile istediği bekleme (503); yoksa null.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Sessiz eşzamanlılık sınırı: bu deneme ilk bayttan önce durdu (yanıt/gövde gelmedi), oysa başka worker'lar aynı dönemde ilerliyordu.
/// 429 gibi işlenir (bağlantı sınırı düşer, ilerlemesiz hata sayacı tüketilmez).
/// </summary>
internal sealed class SilentLimitException(string message) : Exception(message);

/// <summary>429: sunucu hız sınırı uyguluyor. Normal hata sayacını tüketmez; bağlantı sınırı düşürülür.</summary>
internal sealed class RateLimitedException(string message, TimeSpan? retryAfter) : Exception(message)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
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
    private long _attemptPersistedBytes;
    private bool _holdsSlot;
    private bool _attemptSolo;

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

                acquired = session.Manager.TryAcquire(out var segment, out _);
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
                        await RunSegmentAsync(segment!, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        activity.Segment = null;
                        session.Speed.ResetWorker(activity.Id);
                    }

                    session.NotifyWorkChanged(); // segment bitti: boşta bekleyenler yeniden baksın / çıksın
                }
            }
            finally
            {
                LeaveSlot();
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

    private async Task EnterSlotAsync(CancellationToken ct)
    {
        await session.Gate.EnterAsync(ct).ConfigureAwait(false);
        _holdsSlot = true;
    }

    private void LeaveSlot()
    {
        if (_holdsSlot)
        {
            _holdsSlot = false;
            session.Gate.Leave();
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
        var failures = 0;
        var reProbes = 0;
        var furthest = segment.PersistedOffset; // sıralı modda önceki denemelerin ulaştığı en ileri ofset

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Exception? transient = null;
            int? refreshGeneration = null;
            _attemptPersistedBytes = 0;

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
                var signal = rl is not null ? session.OnRateLimited(_attemptSolo) : session.OnSilentLimit(_attemptSolo);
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

                var backoff = TimeSpan.FromTicks(Math.Min(
                    options.RateLimitMaxDelay.Ticks,
                    options.RateLimitBaseDelay.Ticks * (1L << Math.Clamp(signal.BackoffStreak - 1, 0, 20))));
                var wait = rl?.RetryAfter is { } serverWait && serverWait > backoff ? serverWait : backoff; // Retry-After: 0 sıkı döngü yapmaz
                await WaitReleasingSlotAsync(wait, ct).ConfigureAwait(false);
                continue; // hata sayacı (failures) tüketilmez
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                transient = ex;
            }

            if (refreshGeneration is { } generation)
            {
                try
                {
                    await session.Refresher.RefreshAsync(generation, ct).ConfigureAwait(false);
                    continue;
                }
                catch (Exception ex) when (IsTransient(ex) && !ct.IsCancellationRequested)
                {
                    transient = ex; // probe geçici hata verdi: normal yeniden deneme yoluna düş
                }
            }

            if (MadeProgress(segment, ref furthest))
            {
                failures = 0;
            }

            if (++failures > options.MaxRetries)
            {
                if (transient is TransientFailureException { IsStall: true } && session.NoRecentProgress())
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
            var delay = transient is TransientFailureException { RetryAfter: { } retryAfter }
                ? retryAfter
                : TimeSpan.FromTicks(Math.Min(
                    options.RetryMaxDelay.Ticks,
                    options.RetryBaseDelay.Ticks * (1L << Math.Min(failures - 1, 20))));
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

    private static bool IsTransient(Exception ex) =>
        ex is TransientFailureException or HttpRequestException or IOException or OperationCanceledException or TimeoutException;

    private async Task AttemptAsync(Segment segment, CancellationToken ct)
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
        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var attempt = activity.BeginAttempt(attemptCts, _time);
        try
        {
            await DownloadRangeAsync(segment, start, end, attemptCts.Token).ConfigureAwait(false);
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
        finally
        {
            activity.EndAttempt();
        }
    }

    private async Task DownloadRangeAsync(Segment segment, long start, long end, CancellationToken token)
    {
        var manager = session.Manager;
        var url = session.Refresher.Current;
        var sent = _time.GetTimestamp();

        using var redirected = await session.Probe.SendFollowingRedirectsAsync(
            session.Request,
            HttpMethod.Get,
            session.RangeMode ? (start, end - 1) : null,
            url.Uri,
            url.HeadersKept,
            token,
            session.RangeMode ? session.IfRange : null).ConfigureAwait(false);
        session.RecordConnectOverhead(_time.GetElapsedTime(sent));

        var response = redirected.Response;
        ValidateResponse(response, start, end, url.Generation);

        var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = ArrayPool<byte>.Shared.Rent(StorageConstants.WriteBufferSize);
            var count = 0;
            var bufferStart = start; // buffer[0]'ın dosya ofseti (== PersistedOffset)
            var received = start;
            var currentEnd = end;
            var unknownLength = !session.RangeMode && session.TotalBytes is null;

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
                    session.Speed.Record(activity.Id, read);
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
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    /// <summary>Retry-After (saniye veya HTTP-date) → bekleme; <see cref="DownloadEngineOptions.MaxRetryAfter"/> ile sınırlı. Yoksa/geçersizse null.</summary>
    private TimeSpan? ParseRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? wait = header?.Delta ?? (header?.Date is { } date ? date - _time.GetUtcNow() : null);
        if (wait is null)
        {
            return null;
        }

        var max = session.Options.MaxRetryAfter;
        return wait.Value < TimeSpan.Zero ? TimeSpan.Zero : wait.Value > max ? max : wait.Value;
    }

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

        if (status == HttpStatusCode.TooManyRequests)
        {
            throw new RateLimitedException($"Sunucu 429 {response.ReasonPhrase} döndü.", ParseRetryAfter(response));
        }

        if ((int)status >= 500 || status is HttpStatusCode.RequestTimeout)
        {
            throw new TransientFailureException(
                $"Sunucu {(int)status} {response.ReasonPhrase} döndü.",
                retryAfter: status == HttpStatusCode.ServiceUnavailable ? ParseRetryAfter(response) : null);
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
