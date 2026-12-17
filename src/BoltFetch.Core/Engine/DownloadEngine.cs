using System.Runtime.ExceptionServices;
using System.Diagnostics;
using BoltFetch.Models;
using BoltFetch.Security;
using BoltFetch.Settings;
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

    // Faz 28.2: motor örneği ömrünce host başına öğrenilmiş 429 sınırı (yönetici tek motor kullanır; diske yazılmaz).
    private readonly HostMemory _hosts = new(options ?? new DownloadEngineOptions());

    internal HostMemory Hosts => _hosts; // test erişimi

    /// <summary>
    /// İndirmeden önce ön izleme: CLI <c>probe</c> ile aynı yol (HEAD, olmazsa Range GET). Ad, boyut ve resume edilebilirlik
    /// (Range modu + G3'e göre geçerli doğrulayıcı) döner. Hedef dosyaya/journal'a dokunmaz.
    /// </summary>
    public async Task<DownloadPreview> ProbeAsync(DownloadRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var invoker = new HttpMessageInvoker(ConnectionFactory.CreateHandler(request, _options.ConfigureHandler, connectTimeout: _options.ConnectTimeout), disposeHandler: true);
        var info = await ProbeWithTimeoutAsync(
            new HttpProbe(invoker) { Time = _options.TimeProvider }, request, cancellationToken, attempts: 1).ConfigureAwait(false);
        return DownloadPreview.From(info, _options.TimeProvider);
    }

    /// <param name="control">
    /// İsteğe bağlı canlı denetim (bağlantı sayısı, hız sınırı, hedef yolu bildirimi). Verilirse handler bağlantı tavanı
    /// <see cref="DownloadEngineOptions.MaxConnectionsCeiling"/> olur; başlangıç sınırı yine <c>request.Connections</c>'tır.
    /// </param>
    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request, IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default,
        DownloadControl? control = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (control is not null && !control.TryBeginUse())
        {
            // Ağa/diske çıkmadan reddedilir: aynı DownloadControl aynı anda tek indirmede kullanılabilir.
            throw new InvalidOperationException("Bu DownloadControl zaten çalışan başka bir indirmede kullanılıyor.");
        }

        // Başlangıç/son olayları tüm DownloadAsync'i kapsar (probe hatası, hedef hazırlığı, iptal, SHA/taşıma hatası dahil).
        var trace = _options.Trace;
        var traceTs = trace is null ? 0 : Stopwatch.GetTimestamp();
        trace?.Write(
            "download_start", -1, -1, 0,
            ("url", TraceSanitizer.Url(request.Uri)), ("connections", request.Connections), ("resume_mode", request.ResumeMode),
            ("http", request.HttpVersion), ("max_speed", request.MaxBytesPerSecond), ("expected_hash", request.ExpectedHash is not null || request.ExpectedSha256 is not null));
        DownloadResult? result = null;
        Exception? error = null;
        var targetHolder = new string?[1];
        try
        {
            result = await DownloadCoreAsync(request, progress, cancellationToken, control, targetHolder).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex)
        {
            error = ex;
            if (ex is BoltFetchException { TargetPath: null } coded && targetHolder[0] is { } chosen)
            {
                coded.TargetPath = chosen; // hedef seçildikten sonraki hata: yönetici FinalPath'i bununla doldurur
            }

            throw;
        }
        finally
        {
            control?.EndUse();
            if (trace is not null)
            {
                var outcome = error is null ? "Completed" : error is OperationCanceledException ? "Cancelled" : "Failed";
                var info = error is null ? (TraceError?)null : TraceError.From(error);
                trace.Write(
                    "download_end", -1, -1, 0,
                    ("outcome", outcome), ("error", info?.Type), ("status", info?.Status), ("socket", info?.Socket),
                    ("http_error", info?.HttpError), ("code", info?.Code), ("bytes", result?.TotalBytes), ("resumed", result?.Resumed),
                    ("hash_algorithm", result?.HashAlgorithm), ("elapsed_ms", Stopwatch.GetElapsedTime(traceTs).TotalMilliseconds));
            }
        }
    }

    private async Task<DownloadResult> DownloadCoreAsync(
        DownloadRequest request, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken, DownloadControl? control,
        string?[] targetHolder)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Connections, 1);
        var expectedHash = ParseExpectedHash(request); // ağa çıkmadan önce hatalı girdiyi yakala
        var time = _options.TimeProvider;
        var startTimestamp = time.GetTimestamp();
        var ceiling = control is null ? request.Connections : Math.Max(request.Connections, _options.MaxConnectionsCeiling);
        var initialConnections = Math.Clamp(control?.PendingConnections ?? request.Connections, 1, ceiling);

        var handler = ConnectionFactory.CreateHandler(request, _options.ConfigureHandler, ceiling, _options.ConnectTimeout);
        if (control is not null)
        {
            // Boşaltılan bir yuvanın yarım HTTP/1.1 gövdesi arka planda okunursa host bütçesini aşmaya devam eder.
            handler.MaxResponseDrainSize = 0;
        }

        using var invoker = new HttpMessageInvoker(handler, disposeHandler: true);
        var gate = new RequestGate(_options); // ilk probe'daki 429 de kapıyı bilgilendirir: worker'lar ilk dalgada patlamaz
        // Faz 28.2: aynı host'ta yakın zamanda 429 görüldüyse (Duraklat→Devam, yeni indirme) kapı Retry-After kalanıyla kapalı başlar:
        // ilk istek (probe) süre dolana kadar atılmaz; bağlantı sınırı da aşağıda öğrenilmiş değerle başlar.
        gate.Hosts = _hosts; // probe/re-probe/segment 429'ları gerçek (yönlendirme sonrası) host'a yazılır
        var learned = _hosts.Lookup(request.Uri);
        // Oturumun geri kazanım sürümü, sınırı OKUDUĞU andaki sürümdür (sonradan alınan daha yeni kayıt eski sınırla ezilmesin).
        var seenVersions = new List<(Uri Uri, long Version)>();
        if (learned is { } firstSeen)
        {
            seenVersions.Add((request.Uri, firstSeen.Version));
        }

        if (learned is { Remaining.Ticks: > 0 } known)
        {
            gate.OnRateLimited(known.Remaining, known.RetryAfter);
        }

        var probe = new HttpProbe(invoker) { Trace = _options.Trace, Time = time, Gate = gate };
        var info = await ProbeWithTimeoutAsync(
            probe, request, cancellationToken, Math.Max(1, _options.ProbeMaxAttempts), control, gate).ConfigureAwait(false);

        // Yönlendirme sonrası host (CDN) için de öğrenilmiş bilgi var mı: sınır en küçük, kalan süre en büyük olanla birleşir.
        if (!string.Equals(info.FinalUri.Authority, request.Uri.Authority, StringComparison.OrdinalIgnoreCase)
            || info.FinalUri.Scheme != request.Uri.Scheme)
        {
            if (_hosts.Lookup(info.FinalUri) is { } finalLearned)
            {
                seenVersions.Add((info.FinalUri, finalLearned.Version));
                if (finalLearned.Remaining > TimeSpan.Zero)
                {
                    gate.OnRateLimited(finalLearned.Remaining, finalLearned.RetryAfter);
                }

                learned = learned is { } first
                    ? new HostMemory.Learned(
                        Math.Min(first.Limit, finalLearned.Limit), first.Remaining > finalLearned.Remaining ? first.Remaining : finalLearned.Remaining,
                        finalLearned.RetryAfter ?? first.RetryAfter)
                    : finalLearned;
            }
        }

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
        using var journal = AcquireTarget(request, info.FileName, _options.TimeProvider, warnings, out var finalPath);
        targetHolder[0] = finalPath;
        var partPath = ResumeJournal.PartPathFor(finalPath);
        // Trace dosyası hedefle/.part/journal ile çakışıyorsa hiçbir şeye dokunulmadan (PrepareResume silmeden önce) hata.
        (_options.Trace as ITraceTargetGuard)?.OnTargetSelected(finalPath, partPath, ResumeJournal.MetaPathFor(finalPath));
        var resume = PrepareResume(request, info, rangeMode, finalPath, journal, warnings, out var rangeLost);
        control?.RaiseTargetSelected(new TargetSelectedInfo(finalPath, DownloadPreview.From(info, time), resume is not null)
        {
            RestartedFromScratch = rangeLost,
        }); // ilk bayttan ve .part'tan önce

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
                manager = SegmentManager.FromSnapshot(resume.Segments, _options.MinSplitBytes, time);
                kind = resume.ValidatorKind;
                ifRange = ResumeValidator.IfRangeValue(kind, resume.ETag, resume.LastModified);
            }
            else
            {
                manager = rangeMode
                    ? SegmentManager.CreateInitial(total!.Value, initialConnections, _options.MinSplitBytes, time)
                    : SegmentManager.CreateSingle(total, time);
                kind = ResumeValidator.Classify(info, time);
                ifRange = ResumeValidator.IfRangeValue(kind, info.ETag, info.LastModified);
            }

            manager.ConfigureTail(_options.TailMinSplitBytes, _options.TailSlowRatio);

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
                progress, startTimestamp, control, ceiling, initialConnections, gate, learned, seenVersions, cancellationToken).ConfigureAwait(false);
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

            // Mark-of-the-Web taşımadan ÖNCE .part üzerine yazılır (NTFS yeniden adlandırmada akışı taşır): nihai ad bu işaretsiz görünmez.
            if (MarkOfTheWeb.TryWrite(partPath, request.Uri) is { } motwWarning)
            {
                warnings.Add(motwWarning);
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
        DownloadRequest request, ProbeResult info, bool rangeMode, string finalPath, ResumeJournal journal, List<string> warnings,
        out bool rangeLost)
    {
        rangeLost = false;
        var partPath = ResumeJournal.PartPathFor(finalPath);
        var mode = request.ResumeMode;

        if (mode == ResumeMode.Never)
        {
            ResumeJournal.DiscardFilesStrict(finalPath);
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

                ResumeJournal.DiscardFilesStrict(finalPath); // sahipsiz .part güvenilmez
                return null;

            case JournalLoadStatus.Corrupt:
                if (mode == ResumeMode.Required)
                {
                    throw new BoltFetchException(
                        BoltFetchErrorCode.CorruptJournal, $"Journal bozuk ({ResumeJournal.MetaPathFor(finalPath)}); güvenli devam edilemiyor.");
                }

                warnings.Add("Journal bozuktu; yarım dosya güvenilmediği için indirme baştan başlatıldı.");
                ResumeJournal.DiscardFilesStrict(finalPath);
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
            ResumeJournal.DiscardFilesStrict(finalPath);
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
            ResumeJournal.DiscardFilesStrict(finalPath);
            rangeLost = true; // yönetici "baştan indiriliyor" bilgisini göstersin (uyarı yalnız sonuçta kalırdı)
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

    /// <summary>
    /// Segment çalışırken URL yenileme probe'u. 429/503 geçici hata olur (worker'ın normal yeniden deneme yoluna düşer, Retry-After
    /// bekleme olarak taşınır) ve kapıyı kapatır; böylece sunucu yoğunken re-probe indirmeyi öldürmez.
    /// </summary>
    private async Task<ProbeResult> ReProbeAsync(HttpProbe probe, DownloadRequest request, HttpProbe.ProbeProgress progress, CancellationToken ct)
    {
        try
        {
            return await probe.ProbeAsync(request, ct, "reprobe", progress).ConfigureAwait(false);
        }
        catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.HttpStatus && HttpProbe.IsThrottleStatus(ex.StatusCode))
        {
            var wait = ex.RetryAfter is { } ra && ra > _options.MaxRetryAfter ? _options.MaxRetryAfter : ex.RetryAfter;
            throw new TransientFailureException(ex.Message, ex, wait) { HttpStatus = (int?)ex.StatusCode };
        }
    }

    /// <summary>
    /// İlk probe. <paramref name="attempts"/> &gt; 1 ise (indirme başlangıcı/devam) geçici hatalarda yeniden dener: bağlanamama, zaman aşımı,
    /// 429 (Retry-After'a uyar) ve 503 AYNI deneme bütçesini paylaşır; denemeler arasında <see cref="DownloadEngineOptions.ProbeRetryDelays"/>
    /// (sunucu Retry-After'ı daha uzunsa o) beklenir. Kullanıcı iptali beklemeyi de hemen keser. Tek denemede (ön izleme) davranış eskisi gibidir:
    /// yalnız zaman aşımı <see cref="BoltFetchErrorCode.ProbeTimeout"/> olur, diğer hatalar olduğu gibi yayılır.
    /// </summary>
    private async Task<ProbeResult> ProbeWithTimeoutAsync(
        HttpProbe probe, DownloadRequest request, CancellationToken ct, int attempts = 1, DownloadControl? control = null, RequestGate? gate = null)
    {
        var time = _options.TimeProvider;
        var progress = new HttpProbe.ProbeProgress(); // HEAD başarılı, GET 429 ise yeniden deneme yalnız GET'i yineler
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (attempt > 1)
            {
                control?.RaiseProbeStatus(new ProbeStatusInfo(ProbeStatusKind.Connecting, attempt, attempts));
            }

            // Hatırlanan/alınan Retry-After kapanışı deneme süresini yememeli: kapalıyken önce burada beklenir (zaman aşımı sonra başlar).
            while (gate is not null && gate.ClosedRemaining is { Ticks: > 0 } closed)
            {
                control?.RaiseProbeStatus(new ProbeStatusInfo(ProbeStatusKind.Waiting, attempt, attempts, closed, ServerBusy: true));
                await Task.Delay(closed, time, ct).ConfigureAwait(false);
            }

            var budget = attempts == 1
                ? _options.ProbeTimeout
                : TimeSpan.FromTicks(Math.Min(_options.ProbeTimeout.Ticks, _options.ProbeAttemptTimeout.Ticks * attempt));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            progress.DisarmTimeout = () => timeoutCts.CancelAfter(Timeout.InfiniteTimeSpan);
            progress.ArmTimeout = () => timeoutCts.CancelAfter(budget); // kapı beklemesinden sonra, her istekten hemen önce (HttpProbe)
            Exception failure;
            try
            {
                var result = await probe.ProbeAsync(request, timeoutCts.Token, "probe", progress).ConfigureAwait(false);
                gate?.NoteOpened(); // başarılı probe de bir istekti: kapı aralıklıysa ilk worker isteği aralığı bekler
                return result;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeoutCts.IsCancellationRequested)
            {
                failure = new BoltFetchException(
                    BoltFetchErrorCode.ProbeTimeout,
                    $"Sunucu {budget.TotalSeconds:0.#} sn içinde yanıt vermedi (ilk probe).");
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested && HasConnectTimeout(ex))
            {
                // Handler'ın ConnectTimeout'u (iç TimeoutException) probe CTS'inden önce doldu: kullanıcı iptali değil, geçici bağlantı hatası.
                failure = new BoltFetchException(
                    BoltFetchErrorCode.ProbeTimeout,
                    $"Sunucuya bağlanılamadı: bağlantı {_options.ConnectTimeout.TotalSeconds:0.#} sn içinde kurulamadı.", inner: ex);
            }
            catch (BoltFetchException ex) when (attempts > 1 && ex.Code == BoltFetchErrorCode.HttpStatus && HttpProbe.IsThrottleStatus(ex.StatusCode))
            {
                failure = ex;
            }
            catch (Exception ex) when (attempts > 1 && !ct.IsCancellationRequested && IsConnectFailure(ex))
            {
                failure = ex;
            }

            if (attempt >= attempts)
            {
                throw attempts == 1 ? failure : FinalProbeFailure(failure, attempts);
            }

            var throttled = failure is BoltFetchException { Code: BoltFetchErrorCode.HttpStatus };
            var delays = _options.ProbeRetryDelays;
            var delay = delays.Count == 0 ? TimeSpan.Zero : delays[Math.Min(attempt - 1, delays.Count - 1)];
            if (failure is BoltFetchException { RetryAfter: { } serverWait })
            {
                serverWait = serverWait > _options.MaxRetryAfter ? _options.MaxRetryAfter : serverWait;
                if (serverWait > delay)
                {
                    delay = serverWait;
                }

                if (((BoltFetchException)failure).StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    gate?.OnRateLimited(delay, serverWait);
                }
            }
            else if (throttled && ((BoltFetchException)failure).StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                gate?.OnRateLimited(delay, null);
            }

            control?.RaiseProbeStatus(new ProbeStatusInfo(ProbeStatusKind.Waiting, attempt + 1, attempts, delay, throttled));
            _options.Trace?.Write(
                "probe_retry", -1, -1, 0,
                ("attempt", attempt), ("delay_ms", delay.TotalMilliseconds), ("server_busy", throttled), ("error", TraceError.From(failure).Type));
            await Task.Delay(delay, time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>İptal istisnasının iç zincirinde bağlantı zaman aşımı (<see cref="TimeoutException"/>) var mı (SocketsHttpHandler.ConnectTimeout).</summary>
    internal static bool HasConnectTimeout(Exception ex)
    {
        for (var e = ex.InnerException; e is not null; e = e.InnerException)
        {
            if (e is TimeoutException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Probe'u yeniden denemeye değer, geçici bağlantı hatası mı (DNS/TLS/proxy hataları değil).</summary>
    private static bool IsConnectFailure(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case OperationCanceledException:
                    return false;
                case HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded
                    or HttpRequestError.Unknown }:
                    return true;
                case System.Net.Sockets.SocketException:
                case IOException:
                    return true;
            }
        }

        return false;
    }

    private static BoltFetchException FinalProbeFailure(Exception failure, int attempts)
    {
        const string keep = "İndirilen bir bölüm varsa korunur; daha sonra Devam'a basarak sürdürebilirsiniz.";
        switch (failure)
        {
            case BoltFetchException { Code: BoltFetchErrorCode.HttpStatus, StatusCode: System.Net.HttpStatusCode.TooManyRequests } rl:
                return new BoltFetchException(
                    BoltFetchErrorCode.RateLimited,
                    $"Sunucu hız sınırı uyguluyor (429): {attempts} denemede de istek kabul edilmedi. {keep}",
                    System.Net.HttpStatusCode.TooManyRequests, rl);
            case BoltFetchException { Code: BoltFetchErrorCode.HttpStatus } busy:
                return new BoltFetchException(
                    BoltFetchErrorCode.HttpStatus,
                    $"Sunucu şu an hizmet vermiyor ({(int?)busy.StatusCode}): {attempts} denemede de yanıt alınamadı. {keep}",
                    busy.StatusCode, busy);
            case BoltFetchException { Code: BoltFetchErrorCode.ProbeTimeout } timeout:
                return new BoltFetchException(
                    BoltFetchErrorCode.ProbeTimeout, $"Sunucuya ulaşılamadı: {attempts} denemede yanıt alınamadı. {keep}", inner: timeout);
            default:
                return new BoltFetchException(
                    BoltFetchErrorCode.ProbeTimeout, $"Sunucuya ulaşılamadı: {attempts} denemede bağlantı kurulamadı. {keep}", inner: failure);
        }
    }

    private async Task<DownloadResult> RunAsync(
        DownloadRequest request, ProbeResult info, HttpProbe probe, RandomAccessFileWriter writer,
        SegmentManager manager, IDownloadStateSink sink, long? total, bool rangeMode, string? ifRange, bool resumed,
        IProgress<DownloadProgress>? progress, long startTimestamp, DownloadControl? control, int ceiling, int initialConnections,
        RequestGate gate, HostMemory.Learned? learned, IReadOnlyList<(Uri Uri, long Version)> seenVersions, CancellationToken ct)
    {
        var time = _options.TimeProvider;
        var maxWorkers = rangeMode ? ceiling : 1;
        manager.ConnectionCostFactor = _options.ConnectionCostFactor;

        var reProbeProgress = new HttpProbe.ProbeProgress(); // yeniden denemelerde başarılı HEAD adımı tekrarlanmaz
        var refresher = new UrlRefresher(info, token => ReProbeAsync(probe, request, reProbeProgress, token), _options.ProbeTimeout);
        var speed = new SpeedTracker(TimeSpan.FromSeconds(5), time);
        // İstekteki --max-speed eskisi gibi tam kova (bir saniyelik başlangıç patlamasıyla) başlar; yalnız çalışırken
        // SetMaxSpeed ile sınırsızdan sınırlıya geçişte patlama verilmez.
        var bucket = request.MaxBytesPerSecond is > 0
            ? new SharedTokenBucket(request.MaxBytesPerSecond.Value, time)
            : SharedTokenBucket.CreateUnlimited(time);

        var session = new DownloadSession(
            request, _options, probe, refresher, writer, manager, bucket, speed, total, rangeMode, ifRange, resumed, ceiling, initialConnections, gate,
            control is null ? null : control.RaiseWaitStatus, _hosts);
        session.FinalUri = info.FinalUri;
        gate.Recorded = session.NoteHostVersion;
        foreach (var (hostUri, version) in seenVersions)
        {
            session.NoteHostVersion(hostUri, version);
        }

        gate.LimitProvider = () => rangeMode ? session.Gate.Limit : null;
        if (rangeMode && learned is { Limit: < int.MaxValue } seed)
        {
            session.Concurrency.SeedLearned(seed.Limit);
            _options.Trace?.Write("host_memory", -1, -1, 0, ("limit", seed.Limit), ("remaining_ms", seed.Remaining.TotalMilliseconds));
        }

        var watchdog = new WorkerWatchdog(_options, () => session.IsThrottled); // hız sınırı çalışırken değişebilir (K6)
        var trace = _options.Trace;
        var traceStart = trace is null ? 0 : time.GetTimestamp();
        trace?.Write(
            "transfer_start", -1, -1, 0,
            ("url", TraceSanitizer.Url(request.Uri)), ("total_bytes", total), ("range_mode", rangeMode), ("resumed", resumed),
            ("connections", session.Gate.Limit), ("ceiling", ceiling), ("segments", manager.GetSegments().Count),
            ("min_split", _options.MinSplitBytes), ("cost_factor", _options.ConnectionCostFactor),
            ("stall_timeout_ms", _options.StallTimeout.TotalMilliseconds), ("slow_ratio", _options.SlowRatio),
            ("slow_duration_ms", _options.SlowDuration.TotalMilliseconds), ("slow_min_workers", _options.SlowRuleMinWorkers));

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

        var activities = new WorkerActivity[maxWorkers]; // tavan kadar önceden; yalnız başlatılanlar InAttempt olur
        for (var i = 0; i < activities.Length; i++)
        {
            activities[i] = new WorkerActivity(i);
        }

        var workerTasks = new List<Task>();
        var spawnLock = new Lock();
        var spawned = 0;
        var spawnClosed = false;

        // Worker'lar tembel başlatılır: bağlantı sınırı artınca (SetConnections) gerekli kadar yeni worker eklenir. Hepsini baştan
        // başlatmak, sınır içindeki yuvalar el değiştirdikçe ConnectionsUsed'i şişirirdi.
        void EnsureWorkers(int target)
        {
            lock (spawnLock)
            {
                if (spawnClosed)
                {
                    return;
                }

                target = Math.Min(target, maxWorkers);
                while (spawned < target)
                {
                    var worker = new SegmentWorker(session, activities[spawned++]);
                    workerTasks.Add(Task.Run(async () =>
                    {
                        try
                        {
                            await worker.RunAsync(linked.Token).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Fail(ex);
                        }
                    }, CancellationToken.None));
                }
            }

            session.NotifyWorkChanged(); // boşta bekleyenler yeni sınıra göre yeniden baksın
        }

        session.EnsureWorkers = EnsureWorkers;
        var attached = false;
        try
        {
            if (control is not null)
            {
                control.Attach(session.Gate, bucket, EnsureWorkers, request.MaxBytesPerSecond);
                attached = true;
            }

            EnsureWorkers(rangeMode ? session.Gate.Limit : 1);

            using var monitorCts = new CancellationTokenSource();
            var monitor = MonitorAsync(session, activities, watchdog, sink, progress, Fail, monitorCts.Token);

            while (true)
            {
                Task[] batch;
                lock (spawnLock)
                {
                    batch = [.. workerTasks];
                }

                await Task.WhenAll(batch).ConfigureAwait(false);
                lock (spawnLock)
                {
                    if (workerTasks.Count == batch.Length)
                    {
                        spawnClosed = true; // geç gelen SetConnections artık worker başlatamaz
                        break;
                    }
                }
            }

            await monitorCts.CancelAsync().ConfigureAwait(false);
            await monitor.ConfigureAwait(false);
        }
        finally
        {
            if (attached)
            {
                control!.Detach();
            }
        }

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
        trace?.Write(
            "transfer_end", -1, -1, 0,
            ("outcome", outcome), ("error_code", errorCode), ("error", firstError?.GetType().Name),
            ("persisted_bytes", persisted), ("total_bytes", total), ("elapsed_ms", time.GetElapsedTime(startTimestamp).TotalMilliseconds),
            ("run_ms", time.GetElapsedTime(traceStart).TotalMilliseconds), ("connections_used", session.ConnectionsUsed),
            ("attempts", session.RequestCount), ("http_sends", probe.SendCount), ("steals", manager.StealCount), ("retries", session.Retries), ("stalls", session.Stalls),
            ("slow_marks", session.SlowMarks), ("rate_limits", session.RateLimitCount), ("concurrency_reductions", session.ConcurrencyReductions));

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

                var tr = session.Trace;
                foreach (var a in active)
                {
                    if (a.Throttled)
                    {
                        continue; // hız kovasını bekleyen worker durmuş sayılmaz (K6)
                    }

                    var idle = time.GetElapsedTime(a.LastByteTimestamp, now);
                    var workerBps = session.Speed.GetWorkerBytesPerSecond(a.Id);
                    var hadSlow = tr is not null && a.SlowSince is not null;
                    // Değerlendirilen deneme/segment, eylemden (iptal/işaretleme) ÖNCE yakalanır.
                    var wSegment = tr is null ? -1 : a.Segment?.Id ?? -1;
                    var wAttempt = tr is null ? 0 : Volatile.Read(ref a.TraceAttemptId);
                    var verdict = watchdog.Evaluate(idle, workerBps, median, active.Count, nowSpan, ref a.SlowSince);
                    if (verdict == WatchdogVerdict.Stalled)
                    {
                        var cancelled = a.CancelStalled();
                        if (cancelled)
                        {
                            session.AddStall();
                        }

                        TraceWatchdog(tr, session, a, "stalled", workerBps, median, active.Count, idle, cancelled, wSegment, wAttempt);
                    }
                    else if (verdict == WatchdogVerdict.Slow && a.Segment is { } seg)
                    {
                        var marked = session.Manager.MarkSlow(seg);
                        if (marked)
                        {
                            session.AddSlowMark();
                        }

                        TraceWatchdog(tr, session, a, "slow", workerBps, median, active.Count, idle, marked, wSegment, wAttempt);
                    }
                    else if (tr is not null && !hadSlow && a.SlowSince is not null)
                    {
                        TraceWatchdog(tr, session, a, "slow_start", workerBps, median, active.Count, idle, null, wSegment, wAttempt);
                    }
                    else if (tr is not null && hadSlow && a.SlowSince is null)
                    {
                        TraceWatchdog(tr, session, a, "slow_clear", workerBps, median, active.Count, idle, null, wSegment, wAttempt);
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

    private static void TraceWatchdog(
        IDownloadTrace? tr, DownloadSession session, WorkerActivity a, string verdict, double workerBps, double medianBps,
        int peers, TimeSpan idle, bool? acted, int segmentId, int attemptId)
    {
        if (tr is null)
        {
            return;
        }

        var o = session.Options;
        tr.Write(
            "watchdog", a.Id, segmentId, attemptId,
            ("verdict", verdict), ("acted", acted), ("worker_bps", workerBps), ("median_bps", medianBps),
            ("slow_threshold_bps", o.SlowRatio * medianBps), ("peers", peers), ("min_workers_met", peers >= o.SlowRuleMinWorkers),
            ("idle_ms", idle.TotalMilliseconds), ("throttled", session.IsThrottled));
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

        var (received, persisted, summary, map) = session.Manager.GetProgressWithMap();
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
        progress.Report(new DownloadProgress(total, persisted, received, bps, final ? TimeSpan.Zero : eta, connections, summary)
        {
            SegmentMap = map,
            Retries = session.Retries,
            Stalls = session.Stalls,
            RateLimits = session.RateLimitCount,
        });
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
    private static ResumeJournal AcquireTarget(
        DownloadRequest request, string fileName, TimeProvider time, List<string> warnings, out string finalPath)
    {
        List<string>? skippedCorrupt = null;
        var basePath = ResolveBasePath(request, fileName);
        var url = request.Uri.AbsoluteUri;
        foreach (var candidate in Candidates(basePath, request.OverwriteExisting))
        {
            if (request.ReservedPaths.Count > 0 && request.ReservedPaths.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                continue; // başka bir kuyruk öğesinin hedefi: bağlanma/ezme yok
            }

            ResumeJournal journal;
            try
            {
                journal = ResumeJournal.Acquire(candidate, time);
            }
            catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress && !request.OverwriteExisting)
            {
                if (request.AvoidSameUrlPartials)
                {
                    continue; // aynı adresin başka (sürmekte olan) indirmesi: kasıtlı ikinci indirme sonraki adaya geçer
                }

                // Kilitli: aynı URL'nin indirmesi sürüyorsa hata; başka (ya da henüz journal'ı olmayan) indirme ise sonraki aday.
                var (lockedStatus, lockedMeta) = ResumeJournal.TryLoad(candidate);
                if (lockedStatus == JournalLoadStatus.Ok && string.Equals(lockedMeta!.Url, url, StringComparison.Ordinal))
                {
                    throw;
                }

                continue;
            }

            var accept = false;
            var corruptSkipped = false;
            try
            {
                var (status, meta) = ResumeJournal.TryLoad(candidate); // kilit altında
                corruptSkipped = status == JournalLoadStatus.Corrupt;
                accept = request.OverwriteExisting || status switch
                {
                    JournalLoadStatus.Ok => !request.AvoidSameUrlPartials && string.Equals(meta!.Url, url, StringComparison.Ordinal),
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
                foreach (var skipped in skippedCorrupt ?? [])
                {
                    warnings.Add(StaleFilesWarning(skipped, candidate));
                }

                return journal;
            }

            if (corruptSkipped)
            {
                (skippedCorrupt ??= []).Add(candidate);
            }
        }

        throw new BoltFetchException(BoltFetchErrorCode.UnsafePath, $"'{basePath}' için benzersiz ad bulunamadı.");
    }

    /// <summary>Bozuk journal'lı aday atlandı: silinmeyen artık dosyalar kullanıcıya bildirilir.</summary>
    private static string StaleFilesWarning(string skippedCandidate, string chosen)
    {
        var leftovers = new List<string>();
        foreach (var path in new[] { ResumeJournal.MetaPathFor(skippedCandidate), ResumeJournal.PartPathFor(skippedCandidate), skippedCandidate })
        {
            if (File.Exists(PathHelper.ToLongPath(path)))
            {
                leftovers.Add(path);
            }
        }

        return $"'{skippedCandidate}' için bozuk journal bulundu; başka bir indirmeye ait olabileceğinden dokunulmadı ve '{Path.GetFileName(chosen)}' adı kullanıldı. "
            + (leftovers.Count > 0
                ? $"Diskte artık dosyalar kaldı (silinmedi): {string.Join(", ", leftovers.Select(static p => $"'{p}'"))}."
                : "Diskte artık dosya bulunmadı.");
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
        var name = request.RequestedFileName ?? fileName;
        if (!request.Categories.IsDefaultOrEmpty)
        {
            var category = DownloadCategories.Match(name, request.Categories);
            var folder = DownloadCategories.ResolveFolder(output!, category);
            return PathHelper.CombineSafe(folder, name);
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            return PathHelper.CombineSafe(Directory.GetCurrentDirectory(), fileName);
        }

        if (Directory.Exists(output) || output.EndsWith('/') || output.EndsWith('\\'))
        {
            Directory.CreateDirectory(output);
            return PathHelper.CombineSafe(output, name);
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
