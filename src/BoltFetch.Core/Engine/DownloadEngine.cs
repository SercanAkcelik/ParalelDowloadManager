using System.Runtime.ExceptionServices;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Throttling;

namespace BoltFetch.Engine;

/// <summary>
/// Orkestrasyon: probe → hedef yol → .part → segmentler/worker'lar (work-stealing) → boyut kontrolü → atomik taşıma.
/// Resume/journal/hash Faz 5'te <see cref="IDownloadStateSink"/> ve segment yöneticisi üzerinden araya girer.
/// </summary>
public sealed class DownloadEngine(DownloadEngineOptions? options = null)
{
    private const string PartSuffix = ".part";

    private readonly DownloadEngineOptions _options = options ?? new DownloadEngineOptions();

    public async Task<DownloadResult> DownloadAsync(
        DownloadRequest request, IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Connections, 1);
        var time = _options.TimeProvider;
        var startTimestamp = time.GetTimestamp();

        using var invoker = new HttpMessageInvoker(ConnectionFactory.CreateHandler(request), disposeHandler: true);
        var probe = new HttpProbe(invoker);
        var info = await probe.ProbeAsync(request, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(info.ContentEncoding)
            && !string.Equals(info.ContentEncoding.Trim(), "identity", StringComparison.OrdinalIgnoreCase))
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.ContentEncodingNotIdentity,
                $"Sunucu içeriği '{info.ContentEncoding}' kodlamasıyla sunuyor; bayt aralıkları güvenilir değil.");
        }

        var total = info.TotalBytes;
        var rangeMode = info.SupportsRanges && total is > 0;
        var finalPath = ChooseFinalPath(request, info.FileName);
        var partPath = finalPath + PartSuffix;

        var writer = RandomAccessFileWriter.Open(partPath, total ?? 0, driveInfo: _options.DriveInfo);
        try
        {
            var result = await RunAsync(request, info, probe, writer, total, rangeMode, progress, startTimestamp, cancellationToken)
                .ConfigureAwait(false);
            await writer.DisposeAsync().ConfigureAwait(false); // taşımadan önce kilit/handle bırakılır
            var movedTo = MoveToFinal(partPath, finalPath, request.OverwriteExisting);
            return result with { FilePath = movedTo };
        }
        finally
        {
            await writer.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<DownloadResult> RunAsync(
        DownloadRequest request, ProbeResult info, HttpProbe probe, RandomAccessFileWriter writer,
        long? total, bool rangeMode, IProgress<DownloadProgress>? progress, long startTimestamp, CancellationToken ct)
    {
        var time = _options.TimeProvider;
        var connections = rangeMode ? request.Connections : 1;
        var manager = rangeMode
            ? SegmentManager.CreateInitial(total!.Value, connections, _options.MinSplitBytes)
            : SegmentManager.CreateSingle(total);
        manager.ConnectionCostFactor = _options.ConnectionCostFactor;

        var refresher = new UrlRefresher(info, token => probe.ProbeAsync(request, token), _options.ProbeTimeout);
        var speed = new SpeedTracker(TimeSpan.FromSeconds(5), time);
        var bucket = SharedTokenBucket.Create(request.MaxBytesPerSecond, time);
        var session = new DownloadSession(request, _options, probe, refresher, writer, manager, bucket, speed, total, rangeMode);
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
        var monitor = MonitorAsync(session, activities, watchdog, progress, Fail, monitorCts.Token);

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

        // Write-before-journal: sink'e gidecek PersistedOffset değerleri önce diske zorlanır (FlushToDisk).
        try
        {
            await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Fail(ex);
            firstError ??= ex;
        }

        var outcome = firstError is not null ? DownloadOutcome.Failed
            : ct.IsCancellationRequested ? DownloadOutcome.Cancelled
            : DownloadOutcome.Completed;
        var errorCode = (firstError as BoltFetchException)?.Code ?? (firstError is not null ? BoltFetchErrorCode.Unknown : (BoltFetchErrorCode?)null);

        try
        {
            // Yalnız diske yazılmış ofsetleri içerir (K1); K4: Failed + RemoteFileChanged journal'ı geçersiz kılmalıdır.
            await _options.StateSink.SnapshotAsync(manager.Snapshot(), outcome, errorCode, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Fail(ex);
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
        };
    }

    private async Task MonitorAsync(
        DownloadSession session, WorkerActivity[] activities, WorkerWatchdog watchdog,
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

                Report(progress, session, activities, session.TotalBytes, final: false);

                if (time.GetElapsedTime(lastSnapshot, now) >= _options.SnapshotInterval)
                {
                    lastSnapshot = now;
                    await session.Writer.FlushAsync(stop).ConfigureAwait(false); // journal'a girecek ofsetler diskte olsun
                    await _options.StateSink.SnapshotAsync(session.Manager.Snapshot(), DownloadOutcome.Periodic, null, stop).ConfigureAwait(false);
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

    private static string ChooseFinalPath(DownloadRequest request, string fileName)
    {
        string path;
        var output = request.OutputPath;
        if (string.IsNullOrWhiteSpace(output))
        {
            path = PathHelper.CombineSafe(Directory.GetCurrentDirectory(), fileName);
        }
        else if (Directory.Exists(output) || output.EndsWith('/') || output.EndsWith('\\'))
        {
            Directory.CreateDirectory(output);
            path = PathHelper.CombineSafe(output, fileName);
        }
        else
        {
            path = Path.GetFullPath(output);
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }
        }

        return request.OverwriteExisting ? path : UniquePath(path);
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
