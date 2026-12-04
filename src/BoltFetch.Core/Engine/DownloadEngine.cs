using System.Runtime.ExceptionServices;
using BoltFetch.Models;
using BoltFetch.Security;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Throttling;

namespace BoltFetch.Engine;

/// <summary>
/// Orkestrasyon: probe → hedef yol → .part → segmentler/worker'lar (work-stealing) → boyut kontrolü → atomik taşıma.
/// Resume/journal (<see cref="ResumeJournal"/>), If-Range ve hash doğrulaması bu akışa dahildir.
/// </summary>
public sealed class DownloadEngine(DownloadEngineOptions? options = null)
{
    private readonly DownloadEngineOptions _options = options ?? new DownloadEngineOptions();

    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request, IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Connections, 1);
        var expectedHash = ParseExpectedHash(request); // ağa çıkmadan önce hatalı girdiyi yakala
        var time = _options.TimeProvider;
        var startTimestamp = time.GetTimestamp();

        using var invoker = new HttpMessageInvoker(ConnectionFactory.CreateHandler(request, _options.ConfigureHandler), disposeHandler: true);
        var probe = new HttpProbe(invoker);
        var info = await ProbeWithTimeoutAsync(probe, request, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(info.ContentEncoding)
            && !string.Equals(info.ContentEncoding.Trim(), "identity", StringComparison.OrdinalIgnoreCase))
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.ContentEncodingNotIdentity,
                $"Sunucu içeriği '{info.ContentEncoding}' kodlamasıyla sunuyor; bayt aralıkları güvenilir değil.");
        }

        var total = info.TotalBytes;
        var rangeMode = info.SupportsRanges && total is > 0;
        var warnings = new List<string>();

        // Kilit sırası: önce journal kilidi, sonra .part yazıcısı; bırakma ters sırada. Hedef, kilit ALTINDA doğrulanarak seçilir.
        using var journal = AcquireTarget(request, info.FileName, _options.TimeProvider, out var finalPath);
        var partPath = ResumeJournal.PartPathFor(finalPath);
        var resume = PrepareResume(request, info, rangeMode, finalPath, journal, warnings);

        RandomAccessFileWriter writer;
        long existingPartLength = resume is null ? 0 : new FileInfo(partPath).Length;
        writer = (_options.WriterFactory ?? RandomAccessFileWriter.Open)(partPath, total ?? 0, existingPartLength, _options.DriveInfo);
        try
        {
            SegmentManager manager;
            ResumeValidatorKind kind;
            string? ifRange;
            if (resume is not null)
            {
                manager = SegmentManager.FromSnapshot(resume.Segments, _options.MinSplitBytes);
                kind = resume.ValidatorKind;
                ifRange = ResumeValidator.IfRangeValue(kind, resume.ETag, resume.LastModified);
            }
            else
            {
                manager = rangeMode
                    ? SegmentManager.CreateInitial(total!.Value, request.Connections, _options.MinSplitBytes)
                    : SegmentManager.CreateSingle(total);
                kind = ResumeValidator.Classify(info, time);
                ifRange = ResumeValidator.IfRangeValue(kind, info.ETag, info.LastModified);
            }

            if (rangeMode)
            {
                var meta = resume ?? new DownloadMetadata
                {
                    Url = request.Uri.AbsoluteUri,
                    FinalUrl = info.FinalUri.AbsoluteUri,
                    TotalBytes = total!.Value,
                    ETag = info.ETag,
                    IsWeakETag = info.IsWeakETag,
                    LastModified = info.LastModified,
                    Date = info.Date,
                    ValidatorKind = kind,
                    FileName = Path.GetFileName(finalPath),
                };
                journal.Begin(meta, manager.Snapshot());
            }

            var sink = new CompositeStateSink(journal, _options.StateSink);
            var result = await RunAsync(
                request, info, probe, writer, manager, sink, total, rangeMode, ifRange, resume is not null,
                progress, startTimestamp, cancellationToken).ConfigureAwait(false);
            await writer.DisposeAsync().ConfigureAwait(false); // doğrulama/taşıma öncesi kilit/handle bırakılır

            string? hashHex = null;
            string? hashAlgorithm = null;
            if (expectedHash is { } expected || request.ComputeHash)
            {
                var kindToUse = expectedHash?.Kind ?? HashKind.Sha256;
                hashHex = await HashVerifier.ComputeHexAsync(partPath, kindToUse, null, cancellationToken).ConfigureAwait(false);
                hashAlgorithm = kindToUse == HashKind.Sha256 ? "sha256" : "sha512";
                if (expectedHash is { } exp && !string.Equals(exp.Hex, hashHex, StringComparison.Ordinal))
                {
                    // Bozuk veri resume edilmemeli: .part ve journal silinir, nihai ada taşınmaz.
                    journal.Delete();
                    ResumeJournal.DiscardFiles(finalPath, includePart: true);
                    throw new BoltFetchException(
                        BoltFetchErrorCode.HashMismatch,
                        $"{hashAlgorithm.ToUpperInvariant()} uyuşmuyor: beklenen {exp.Hex}, hesaplanan {hashHex}. Dosya taşınmadı ve geçici dosyalar silindi.");
                }
            }

            var movedTo = MoveToFinal(partPath, finalPath, request.OverwriteExisting);
            journal.Delete(); // yalnız nihai dosya yerine taşındıktan SONRA
            return result with
            {
                FilePath = movedTo,
                Resumed = resume is not null,
                Sha256Hex = hashAlgorithm == "sha256" ? hashHex : null,
                Hash = hashHex,
                HashAlgorithm = hashAlgorithm,
                Warnings = warnings,
            };
        }
        finally
        {
            await writer.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static ExpectedHash? ParseExpectedHash(DownloadRequest request)
    {
        if (request.ExpectedHash is not null && request.ExpectedSha256 is not null)
        {
            throw new ArgumentException("ExpectedHash ve ExpectedSha256 birlikte verilemez.", nameof(request));
        }

        if (request.ExpectedSha256 is { } sha256)
        {
            return HashVerifier.Parse(sha256, HashKind.Sha256);
        }

        return request.ExpectedHash is { } any ? HashVerifier.Parse(any) : null;
    }

    /// <summary>
    /// Kilit altında journal durumunu değerlendirir. Devam edilecekse doğrulanmış meta'yı döndürür; baştan başlanacaksa
    /// eski artıkları temizler ve null döndürür. Uyuşmazlıklar <see cref="BoltFetchException"/> olur (RemoteFileChanged → journal silinir).
    /// </summary>
    private DownloadMetadata? PrepareResume(
        DownloadRequest request, ProbeResult info, bool rangeMode, string finalPath, ResumeJournal journal, List<string> warnings)
    {
        var partPath = ResumeJournal.PartPathFor(finalPath);
        var mode = request.ResumeMode;

        if (mode == ResumeMode.Never)
        {
            ResumeJournal.DiscardFiles(finalPath, includePart: true);
            return null;
        }

        var (status, meta) = ResumeJournal.TryLoad(finalPath); // kilit altında yeniden oku (yarış)
        if (status == JournalLoadStatus.Ok && !string.Equals(meta!.Url, request.Uri.AbsoluteUri, StringComparison.Ordinal))
        {
            // Hedef seçimi başka URL'nin journal'ını atlar; buraya yalnız OverwriteExisting ile aynı hedefe farklı bir indirme gelirse düşülür.
            status = JournalLoadStatus.Missing;
            meta = null;
        }

        switch (status)
        {
            case JournalLoadStatus.Missing:
                if (mode == ResumeMode.Required)
                {
                    throw new BoltFetchException(BoltFetchErrorCode.NothingToResume, $"'{finalPath}' için devam edilecek indirme (journal) bulunamadı.");
                }

                ResumeJournal.DiscardFiles(finalPath, includePart: true); // sahipsiz .part güvenilmez
                return null;

            case JournalLoadStatus.Corrupt:
                if (mode == ResumeMode.Required)
                {
                    throw new BoltFetchException(
                        BoltFetchErrorCode.CorruptJournal, $"Journal bozuk ({ResumeJournal.MetaPathFor(finalPath)}); güvenli devam edilemiyor.");
                }

                warnings.Add("Journal bozuktu; yarım dosya güvenilmediği için indirme baştan başlatıldı.");
                ResumeJournal.DiscardFiles(finalPath, includePart: true);
                return null;
        }

        // Journal yapısal olarak sağlam: .part ile tutarlı mı?
        long partLength = -1;
        if (File.Exists(PathHelper.ToLongPath(partPath)))
        {
            partLength = new FileInfo(PathHelper.ToLongPath(partPath)).Length;
        }

        if (partLength != meta!.TotalBytes)
        {
            var reason = partLength < 0 ? ".part dosyası yok" : $".part boyutu ({partLength}) journal'daki toplamla ({meta.TotalBytes}) uyuşmuyor";
            if (mode == ResumeMode.Required)
            {
                throw new BoltFetchException(
                    partLength < 0 ? BoltFetchErrorCode.NothingToResume : BoltFetchErrorCode.CorruptJournal,
                    $"Devam edilemiyor: {reason}.");
            }

            warnings.Add($"Journal ile .part tutarsız ({reason}); indirme baştan başlatıldı.");
            ResumeJournal.DiscardFiles(finalPath, includePart: true);
            return null;
        }

        if (!rangeMode)
        {
            if (mode == ResumeMode.Required)
            {
                throw new BoltFetchException(
                    BoltFetchErrorCode.RangeNotHonored, "Sunucu artık bayt aralığı (Range) desteklediğini bildirmiyor; devam edilemiyor.");
            }

            // Auto: devam mümkün değil; sahibi bu indirme olan (URL eşleşti) meta + .part atılır, baştan (sıralı) başlanır.
            warnings.Add("Sunucu artık bayt aralığı (Range) desteklediğini bildirmiyor; devam edilemedi, indirme baştan başlatıldı.");
            ResumeJournal.DiscardFiles(finalPath, includePart: true);
            return null;
        }

        if (info.TotalBytes != meta.TotalBytes)
        {
            Invalidate("toplam boyut değişti");
        }

        switch (meta.ValidatorKind)
        {
            case ResumeValidatorKind.StrongETag:
                if (!string.Equals(info.ETag, meta.ETag, StringComparison.Ordinal))
                {
                    Invalidate("ETag değişti");
                }

                break;
            case ResumeValidatorKind.LastModified:
                if (info.LastModified != meta.LastModified)
                {
                    Invalidate("Last-Modified değişti");
                }

                break;
            default:
                if (!request.ForceResume)
                {
                    throw new BoltFetchException(
                        BoltFetchErrorCode.ResumeNotSafe,
                        "Sunucu güvenilir bir doğrulayıcı sunmuyor (güçlü ETag yok; Last-Modified yok ya da Date'ten 60 sn'den yeni). "
                        + "Dosyanın değişmediği doğrulanamadığı için otomatik devam edilmedi; yine de devam etmek için ForceResume (--force-resume) kullanın.");
                }

                warnings.Add("Doğrulayıcı olmadan zorla devam edildi: dosyanın bu arada değişmediği doğrulanamadı; sonucun özetini kontrol edin.");
                break;
        }

        return meta;

        void Invalidate(string why)
        {
            journal.Delete();
            ResumeJournal.DiscardFiles(finalPath, includePart: false); // .part bırakılır; journal olmadan bir daha devam edilmez
            throw new BoltFetchException(
                BoltFetchErrorCode.RemoteFileChanged,
                $"Uzak dosya devam edilen indirmeden sonra değişti ({why}); journal geçersiz kılındı. İndirmeyi baştan başlatın.");
        }
    }

    private async Task<ProbeResult> ProbeWithTimeoutAsync(HttpProbe probe, DownloadRequest request, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.ProbeTimeout);
        try
        {
            return await probe.ProbeAsync(request, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.ProbeTimeout,
                $"Sunucu {_options.ProbeTimeout.TotalSeconds:0.#} sn içinde yanıt vermedi (ilk probe).");
        }
    }

    private async Task<DownloadResult> RunAsync(
        DownloadRequest request, ProbeResult info, HttpProbe probe, RandomAccessFileWriter writer,
        SegmentManager manager, IDownloadStateSink sink, long? total, bool rangeMode, string? ifRange, bool resumed,
        IProgress<DownloadProgress>? progress, long startTimestamp, CancellationToken ct)
    {
        var time = _options.TimeProvider;
        var connections = rangeMode ? request.Connections : 1;
        manager.ConnectionCostFactor = _options.ConnectionCostFactor;

        var refresher = new UrlRefresher(info, token => probe.ProbeAsync(request, token), _options.ProbeTimeout);
        var speed = new SpeedTracker(TimeSpan.FromSeconds(5), time);
        var bucket = SharedTokenBucket.Create(request.MaxBytesPerSecond, time);
        var session = new DownloadSession(request, _options, probe, refresher, writer, manager, bucket, speed, total, rangeMode, ifRange, resumed);
        var watchdog = new WorkerWatchdog(_options, maxSpeedActive: bucket is not null);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception? firstError = null;

        void Fail(Exception ex)
        {
            // Uzak dosya değişti bilgisi iptalle çakışsa bile kaybolmamalı (journal geçersiz kılınır, K4).
            var remoteChanged = ex is BoltFetchException { Code: BoltFetchErrorCode.RemoteFileChanged };
            if (!remoteChanged
                && (ct.IsCancellationRequested || (ex is OperationCanceledException && linked.IsCancellationRequested)))
            {
                return;
            }

            if (Interlocked.CompareExchange(ref firstError, ex, null) is null)
            {
                linked.Cancel();
            }
        }

        var activities = new WorkerActivity[connections];
        var workerTasks = new Task[connections];
        for (var i = 0; i < connections; i++)
        {
            activities[i] = new WorkerActivity(i);
            var worker = new SegmentWorker(session, activities[i]);
            workerTasks[i] = Task.Run(async () =>
            {
                try
                {
                    await worker.RunAsync(linked.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Fail(ex);
                }
            }, CancellationToken.None);
        }

        using var monitorCts = new CancellationTokenSource();
        var monitor = MonitorAsync(session, activities, watchdog, sink, progress, Fail, monitorCts.Token);

        await Task.WhenAll(workerTasks).ConfigureAwait(false);
        await monitorCts.CancelAsync().ConfigureAwait(false);
        await monitor.ConfigureAwait(false);

        // Tüm worker'lar durdu (başarı, hata veya iptal). Tutarlılık denetimi, son anlık görüntüden ÖNCE yapılır
        // ki sink gerçek sonucu (Completed/Cancelled/Failed) bilsin.
        var (_, persisted, summary) = manager.GetProgress();
        if (firstError is null && !ct.IsCancellationRequested
            && (!manager.AllCompleted || (total is { } expected && persisted != expected)))
        {
            firstError = new BoltFetchException(
                BoltFetchErrorCode.Unknown,
                $"İndirme tutarsız bitti: yazılan {persisted} bayt, beklenen {total?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"}, tamamlanan segment {summary.Completed}/{summary.Total}.");
        }

        // Write-before-journal (K1): anlık görüntü flush'tan ÖNCE alınır; böylece flush sürerken yazılan ofsetler fsync edilmeden
        // journal'a giremez (en kötü durumda journal gerçek diskten geridedir, asla ilerisinde değil).
        var finalSnapshot = manager.Snapshot();
        var flushed = true;
        try
        {
            await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            flushed = false;
            Fail(ex);
            firstError ??= ex;
        }

        var outcome = firstError is not null ? DownloadOutcome.Failed
            : ct.IsCancellationRequested ? DownloadOutcome.Cancelled
            : DownloadOutcome.Completed;
        var errorCode = (firstError as BoltFetchException)?.Code ?? (firstError is not null ? BoltFetchErrorCode.Unknown : (BoltFetchErrorCode?)null);

        // Son flush başarısızsa son görüntü yazılmaz (diske inmemiş ofsetler journal'a girmesin; son periyodik meta korunur).
        // İstisna: RemoteFileChanged — sink journal'ı YAZMAZ, geçersiz kılar (K4).
        if (flushed || errorCode == BoltFetchErrorCode.RemoteFileChanged)
        {
            try
            {
                // Yalnız diske yazılmış ofsetleri içerir (K1); K4: Failed + RemoteFileChanged journal'ı geçersiz kılmalıdır.
                await sink.SnapshotAsync(finalSnapshot, outcome, errorCode, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Fail(ex);
            }
        }

        if (firstError is { } error)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }

        ct.ThrowIfCancellationRequested();

        if (total is null)
        {
            writer.SetLength(persisted); // bilinmeyen uzunlukta retry sonrası kısa gövde: eski artık baytları at
            await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }

        Report(progress, session, activities, total, final: true);

        return new DownloadResult("", persisted, time.GetElapsedTime(startTimestamp), null, false)
        {
            ConnectionsUsed = session.ConnectionsUsed,
            StealCount = (int)manager.StealCount,
            RetryCount = session.Retries,
            StallCount = session.Stalls,
            SlowMarkCount = session.SlowMarks,
            ReProbeCount = refresher.ProbeCount,
            RateLimitCount = session.RateLimitCount,
            ConcurrencyReductions = session.ConcurrencyReductions,
        };
    }

    private async Task MonitorAsync(
        DownloadSession session, WorkerActivity[] activities, WorkerWatchdog watchdog, IDownloadStateSink sink,
        IProgress<DownloadProgress>? progress, Action<Exception> fail, CancellationToken stop)
    {
        var time = _options.TimeProvider;
        var lastSnapshot = time.GetTimestamp();
        try
        {
            while (true)
            {
                await Task.Delay(_options.ProgressInterval, time, stop).ConfigureAwait(false);
                var now = time.GetTimestamp();
                var nowSpan = time.GetElapsedTime(0, now);

                var active = new List<WorkerActivity>(activities.Length);
                foreach (var a in activities)
                {
                    if (a.InAttempt && a.Segment is not null)
                    {
                        active.Add(a);
                    }
                }

                var ids = new int[active.Count];
                for (var i = 0; i < ids.Length; i++)
                {
                    ids[i] = active[i].Id;
                }

                var median = session.Speed.MedianWorkerBytesPerSecond(ids);
                session.Manager.UpdateConnectionCost(session.ConnectOverhead, median);
                if (session.IdleWorkers > 0)
                {
                    session.NotifyWorkChanged(); // bölme eşiği değişmiş olabilir: boşta bekleyen worker'lar yeniden baksın
                }

                foreach (var a in active)
                {
                    if (a.Throttled)
                    {
                        continue; // hız kovasını bekleyen worker durmuş sayılmaz (K6)
                    }

                    var idle = time.GetElapsedTime(a.LastByteTimestamp, now);
                    var verdict = watchdog.Evaluate(
                        idle, session.Speed.GetWorkerBytesPerSecond(a.Id), median, active.Count, nowSpan, ref a.SlowSince);
                    if (verdict == WatchdogVerdict.Stalled)
                    {
                        if (a.CancelStalled())
                        {
                            session.AddStall();
                        }
                    }
                    else if (verdict == WatchdogVerdict.Slow && a.Segment is { } seg && session.Manager.MarkSlow(seg))
                    {
                        session.AddSlowMark();
                    }
                }

                session.TryRecoverLimit();
                Report(progress, session, activities, session.TotalBytes, final: false);

                if (time.GetElapsedTime(lastSnapshot, now) >= _options.SnapshotInterval)
                {
                    lastSnapshot = now;
                    await FlushThenSnapshotAsync(session.Manager, session.Writer, sink, DownloadOutcome.Periodic, null, stop).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Normal kapanış.
        }
        catch (Exception ex)
        {
            fail(ex);
        }
    }

    /// <summary>
    /// K1 sırası: önce anlık görüntü, SONRA flush, sonra sink. Görüntü flush'tan sonra alınsaydı, flush sürerken
    /// <c>ReportPersisted</c> olan (henüz fsync edilmemiş) aralıklar journal'a girebilirdi. Flush başarısızsa sink çağrılmaz.
    /// </summary>
    internal static async ValueTask FlushThenSnapshotAsync(
        SegmentManager manager, RandomAccessFileWriter writer, IDownloadStateSink sink,
        DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken ct)
    {
        var snapshot = manager.Snapshot();
        await writer.FlushAsync(ct).ConfigureAwait(false);
        await sink.SnapshotAsync(snapshot, outcome, errorCode, ct).ConfigureAwait(false);
    }

    private static void Report(
        IProgress<DownloadProgress>? progress, DownloadSession session, WorkerActivity[] activities, long? total, bool final)
    {
        if (progress is null)
        {
            return;
        }

        var (received, persisted, summary) = session.Manager.GetProgress();
        var bps = final ? 0 : session.Speed.TotalBytesPerSecond;
        var connections = 0;
        if (!final)
        {
            foreach (var a in activities)
            {
                if (a.InAttempt)
                {
                    connections++;
                }
            }
        }

        var eta = total is { } t ? SpeedTracker.EstimateEta(t - persisted, bps) : null;
        progress.Report(new DownloadProgress(total, persisted, received, bps, final ? TimeSpan.Zero : eta, connections, summary));
    }

    /// <summary>
    /// Hedef yolu seçer ve kilidini alır. Aday adlar sırayla denenir ("ad.ext", "ad (1).ext", ...); her aday için KİLİT ALINIP
    /// durum kilit altında doğrulanır:
    /// aynı URL'nin journal'ı → resume için bu aday; başka URL'nin journal'ı, bozuk (Corrupt) journal, kilitli (başka indirme),
    /// ya da dolu (journal'sız dosya/dizin) aday ATLANIR ve hiçbir şeye dokunulmaz (başkasının .part'ı/meta'sı silinmez);
    /// boş aday yeni indirme içindir. İstisnalar: kilitli adayın journal'ı AYNI URL'yse <see cref="BoltFetchErrorCode.DownloadInProgress"/>
    /// atılır; <see cref="ResumeMode.Required"/> ile bozuk journal'lı aday seçilir ki <see cref="BoltFetchErrorCode.CorruptJournal"/>
    /// bildirilsin (Required hiçbir şey silmez). OverwriteExisting yalnız temel adayı dener.
    /// </summary>
    private static ResumeJournal AcquireTarget(DownloadRequest request, string fileName, TimeProvider time, out string finalPath)
    {
        var basePath = ResolveBasePath(request, fileName);
        var url = request.Uri.AbsoluteUri;
        foreach (var candidate in Candidates(basePath, request.OverwriteExisting))
        {
            ResumeJournal journal;
            try
            {
                journal = ResumeJournal.Acquire(candidate, time);
            }
            catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress && !request.OverwriteExisting)
            {
                // Kilitli: aynı URL'nin indirmesi sürüyorsa hata; başka (ya da henüz journal'ı olmayan) indirme ise sonraki aday.
                var (lockedStatus, lockedMeta) = ResumeJournal.TryLoad(candidate);
                if (lockedStatus == JournalLoadStatus.Ok && string.Equals(lockedMeta!.Url, url, StringComparison.Ordinal))
                {
                    throw;
                }

                continue;
            }

            var accept = false;
            try
            {
                var (status, meta) = ResumeJournal.TryLoad(candidate); // kilit altında
                accept = request.OverwriteExisting || status switch
                {
                    JournalLoadStatus.Ok => string.Equals(meta!.Url, url, StringComparison.Ordinal),
                    JournalLoadStatus.Corrupt => request.ResumeMode == ResumeMode.Required,
                    _ => !(File.Exists(PathHelper.ToLongPath(candidate)) || Directory.Exists(PathHelper.ToLongPath(candidate))),
                };
            }
            finally
            {
                if (!accept)
                {
                    journal.Dispose();
                }
            }

            if (accept)
            {
                finalPath = candidate;
                return journal;
            }
        }

        throw new BoltFetchException(BoltFetchErrorCode.UnsafePath, $"'{basePath}' için benzersiz ad bulunamadı.");
    }

    private static IEnumerable<string> Candidates(string basePath, bool overwrite)
    {
        yield return basePath;
        if (overwrite)
        {
            yield break;
        }

        var dir = Path.GetDirectoryName(basePath) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(basePath);
        var ext = Path.GetExtension(basePath);
        for (var i = 1; i < 10_000; i++)
        {
            yield return Path.Combine(dir, $"{name} ({i}){ext}");
        }
    }

    private static string ResolveBasePath(DownloadRequest request, string fileName)
    {
        var output = request.OutputPath;
        if (string.IsNullOrWhiteSpace(output))
        {
            return PathHelper.CombineSafe(Directory.GetCurrentDirectory(), fileName);
        }

        if (Directory.Exists(output) || output.EndsWith('/') || output.EndsWith('\\'))
        {
            Directory.CreateDirectory(output);
            return PathHelper.CombineSafe(output, fileName);
        }

        var path = Path.GetFullPath(output);
        var parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        return path;
    }

    /// <summary>"ad.ext" doluysa "ad (1).ext", "ad (2).ext"... (mevcut dosyaya dokunulmaz).</summary>
    private static string UniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return path;
        }

        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; i < 10_000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new BoltFetchException(BoltFetchErrorCode.UnsafePath, $"'{path}' için benzersiz ad bulunamadı.");
    }

    private static string MoveToFinal(string partPath, string finalPath, bool overwrite)
    {
        var candidate = finalPath;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(PathHelper.ToLongPath(partPath), PathHelper.ToLongPath(candidate), overwrite);
                return candidate;
            }
            catch (IOException) when (!overwrite && attempt < 100 && (File.Exists(candidate) || Directory.Exists(candidate)))
            {
                candidate = UniquePath(finalPath); // başka biri araya girdi
            }
        }
    }
}
