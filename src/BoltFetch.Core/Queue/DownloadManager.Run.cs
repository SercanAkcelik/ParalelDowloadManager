using System.Diagnostics;
using System.Net.Http;
using BoltFetch.Engine;
using BoltFetch.Media;
using BoltFetch.Media.Dash;
using BoltFetch.Media.Hls;
using BoltFetch.Media.Tools;
using BoltFetch.Models;
using BoltFetch.Settings;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Throttling;

namespace BoltFetch.Queue;

public sealed partial class DownloadManager
{
    private long _lastProgressWrite;
    private bool _progressWriteInitialized;

    /// <summary>Bir indirme denemesini yürütür (kendi iş parçacığında) ve sonucunu durum makinesine işler.</summary>
    private async Task RunAsync(Entry e, Run run)
    {
        DownloadResult? result = null;
        Exception? error = null;
        try
        {
            if (e.Item.Media == MediaKind.Hls)
            {
                result = await RunHlsAsync(e, run).ConfigureAwait(false);
            }
            else if (e.Item.Media == MediaKind.Dash)
            {
                result = await RunDashAsync(e, run).ConfigureAwait(false);
            }
            else
            {
                DownloadRequest request;
                string? finalPath;
                bool shared;
                lock (_lock)
                {
                    request = BuildRequest(e, run);
                    finalPath = e.Item.FinalPath;
                    shared = SharesFinalPathWithOther(e, activeOnly: false);
                }

                run.Cts.Token.ThrowIfCancellationRequested();
                if (finalPath is not null && !shared)
                {
                    DiscardCorruptJournal(finalPath);
                }

                result = await _engine.DownloadAsync(request, new ProgressSink(this, e, run), run.Cts.Token, run.Control).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            error = ex;
        }

        Finish(e, run, result, error);
    }

    /// <summary>
    /// Devam isteği: kayıtlı <c>FinalPath</c> + <see cref="ResumeMode.Auto"/> + <c>OverwriteExisting=false</c>. Aynı URL dizgisi
    /// (journal eşleşmesi) ve aynı hedef olduğundan motor <c>ad (1)</c>'e kaymadan aynı .part'a döner.
    /// Resume edilemeyen öğe (<c>CanResume == false</c>) <see cref="ResumeMode.Never"/> ile baştan başlar (zayıf doğrulayıcılı Range sunucusunda
    /// Auto, <c>ResumeNotSafe</c> ile düşerdi).
    /// </summary>
    private DownloadRequest BuildRequest(Entry e, Run run)
    {
        var item = e.Item;
        var secrets = e.Secrets;
        var folder = item.TargetFolder;
        var categorize = item.FinalPath is null && item.ApplyCategory && !_categories.IsDefaultOrEmpty;
        return new DownloadRequest
        {
            Uri = item.Url,
            Headers = secrets is null ? [] : [.. secrets.Headers.Select(static h => new KeyValuePair<string, string>(h.Name, h.Value))],
            Cookie = secrets?.Cookie,
            UserAgent = e.UserAgent,
            KeepHeadersOnRedirect = e.KeepHeadersOnRedirect,
            HttpVersion = e.HttpVersion,
            Connections = run.Granted,
            OutputPath = item.FinalPath ?? (Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar),
            Categories = categorize ? _categories : default,
            RequestedFileName = item.FinalPath is null ? item.FileName : null,
            MaxBytesPerSecond = item.MaxBytesPerSecond,
            ExpectedHash = item.ExpectedHash,
            ComputeHash = e.ComputeHash,
            ForceResume = e.ForceResume,
            ResumeMode = item.FinalPath is not null && item.CanResume == false ? ResumeMode.Never : ResumeMode.Auto,
            Proxy = e.Proxy,
            OverwriteExisting = false,
        };
    }

    /// <summary>
    /// Bozuk journal'lı hedefi motor atlayıp <c>ad (1)</c>'e geçerdi. Aynı adı korumak için (en basit doğru çözüm) bozuk meta ve .part
    /// kilit altında silinir; devam baştan başlar. Kilit alınamazsa dokunulmaz (motor kendi hatasını verir).
    /// </summary>
    private void DiscardCorruptJournal(string finalPath)
    {
        if (ResumeJournal.TryLoad(finalPath).Status != JournalLoadStatus.Corrupt)
        {
            return;
        }

        try
        {
            using var journalLock = ResumeJournal.Acquire(finalPath);
            if (ResumeJournal.TryLoad(finalPath).Status == JournalLoadStatus.Corrupt)
            {
                ResumeJournal.DiscardFiles(finalPath, includePart: true);
            }
        }
        catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress)
        {
        }
    }

    /// <summary>İndirme iş parçacığında, ilk bayttan önce: nihai yol öğeye yazılır ve HEMEN kalıcı hale getirilir.</summary>
    private void OnTargetSelected(Entry e, Run run, TargetSelectedInfo info) =>
        ApplyTargetSelected(e, run, item => item with
        {
            FinalPath = info.FinalPath,
            TotalBytes = info.Preview.TotalBytes,
            CanResume = info.CanResume,
            FinalUrl = info.Preview.FinalUri,
            ValidatorKind = info.Preview.ValidatorKind,
            State = item.State == DownloadState.Starting ? DownloadState.Downloading : item.State,
        });

    private void ApplyTargetSelected(Entry e, Run run, Func<DownloadItem, DownloadItem> update)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run))
            {
                return;
            }

            SetItem(e, update(e.Item), new Pending());
        }

        try
        {
            WriteQueueFile(); // senkron: yönetici bu noktadan sonra ölse bile FinalPath kayıtlıdır (ad (1)'e kayma yok)
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _lastPersistError, ex); // kuyruk dosyası hatası indirmeyi düşürmemeli
            RequestWrite();
        }

        DrainEvents(); // olayı alan, FinalPath'in dosyada olduğunu görür
    }

    private sealed class ProgressSink(DownloadManager manager, Entry entry, Run run) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => manager.OnProgress(entry, run, value);
    }

    // ---- HLS ----

    private HlsDownloader _hls = null!;
    private DashDownloader _dash = null!;
    private string? _ffmpegPath;

    private void InitializeMediaDownloaders()
    {
        _hls = new HlsDownloader(_options.ProcessRunner, _options.FindFfmpeg);
        _dash = new DashDownloader(_options.ProcessRunner, _options.FindFfmpeg);
    }

    /// <summary>
    /// Ses ve görüntü ayrı akışlardaysa birleştirmek için kullanılacak ffmpeg.exe yolu (null/boş → kurulum klasörü, sonra PATH).
    /// Çalışan indirmeyi etkilemez; sonraki başlatmalar kullanır.
    /// </summary>
    public void SetFfmpegPath(string? path)
    {
        lock (_lock)
        {
            _ffmpegPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        }
    }

    private (string Path, string? Verified)? _ffmpegVerification;

    /// <summary>
    /// Ayardaki ffmpeg yolu ilk kullanımda <c>-version</c> ile doğrulanır (sonuç önbellekte); doğrulanamazsa null → bulucu kurulum klasörü ve PATH'e bakar.
    /// Bulucu enjekte edilmişse (testler) doğrulama atlanır ve yol olduğu gibi geçer.
    /// </summary>
    private async Task<string?> VerifiedFfmpegPathAsync(CancellationToken token)
    {
        string? configured;
        lock (_lock)
        {
            configured = _ffmpegPath;
            if (configured is not null && _ffmpegVerification is { } cached && cached.Path == configured)
            {
                return cached.Verified;
            }
        }

        if (configured is null || _options.FindFfmpeg is not null)
        {
            return configured;
        }

        var verified = await FfmpegLocator.FindVerifiedAsync(configured, _options.ProcessRunner ?? new ProcessRunner(), token).ConfigureAwait(false);
        var accepted = verified is not null && string.Equals(verified, Path.GetFullPath(configured), StringComparison.OrdinalIgnoreCase) ? configured : null;
        lock (_lock)
        {
            _ffmpegVerification = (configured, accepted);
        }

        return accepted;
    }

    /// <summary>
    /// HLS öğesini çalıştırır. Duraklat/iptal <c>run.Cts</c> ile gelir (<see cref="OperationCanceledException"/>; tamamlanan segmentler ve
    /// <c>.hls.json</c> kalır, devam aynı çağrıdır). Bağlantı sayısı ve hız sınırı çalıştırma başında okunur; çalışırken değişimi uygulanmaz.
    /// </summary>
    private async Task<DownloadResult> RunHlsAsync(Entry e, Run run)
    {
        var ffmpegPath = await VerifiedFfmpegPathAsync(run.Cts.Token).ConfigureAwait(false);
        HlsDownloadRequest request;
        lock (_lock)
        {
            var item = e.Item;
            var secrets = e.Secrets;
            var finalPath = item.FinalPath;
            var folder = item.TargetFolder;
            var requestedName = item.FileName;
            var categories = finalPath is null && item.ApplyCategory ? _categories : default;
            request = new HlsDownloadRequest
            {
                PlaylistUri = item.Url,
                OutputPath = finalPath ?? string.Empty,
                Connections = Math.Clamp(run.Granted, 1, 16),
                MaxHeight = item.MaxHeight,
                FfmpegPath = ffmpegPath,
                Headers = secrets is null ? [] : [.. secrets.Headers.Select(static h => new KeyValuePair<string, string>(h.Name, h.Value))],
                Cookie = secrets?.Cookie,
                UserAgent = e.UserAgent,
                Proxy = e.Proxy,
                KeepHeadersOnRedirect = e.KeepHeadersOnRedirect,
                HttpVersion = e.HttpVersion,
                OwnerId = item.Id.ToString("N"),
                RateBucket = run.HlsBucket = CreateHlsBucket(item.MaxBytesPerSecond),
                GlobalBucket = _globalBucket,
                ResolveOutputBase = finalPath is null ? suggested => ResolveHlsBase(folder, categories, StreamFileName(requestedName, suggested)) : null,
                OutputSelected = path => ApplyTargetSelected(e, run, item => item with
                {
                    FinalPath = path,
                    CanResume = true,
                    State = item.State == DownloadState.Starting ? DownloadState.Downloading : item.State,
                }),
            };
        }

        run.Cts.Token.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        try
        {
            var result = await _hls.DownloadAsync(request, new HlsProgressSink(this, e, run), run.Cts.Token).ConfigureAwait(false);
            return new DownloadResult(result.OutputPath, result.BytesWritten, watch.Elapsed, null, Resumed: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw MapMediaException(ex);
        }
    }

    /// <summary>DASH öğesini çalıştırır; HLS ile aynı kurallar (sabit pay, öğe hız kovası, yalnız kendi parçaları, devam <c>.dash.json</c>'dan).</summary>
    private async Task<DownloadResult> RunDashAsync(Entry e, Run run)
    {
        var ffmpegPath = await VerifiedFfmpegPathAsync(run.Cts.Token).ConfigureAwait(false);
        DashDownloadRequest request;
        lock (_lock)
        {
            var item = e.Item;
            var secrets = e.Secrets;
            var finalPath = item.FinalPath;
            var folder = item.TargetFolder;
            var requestedName = item.FileName;
            var categories = finalPath is null && item.ApplyCategory ? _categories : default;
            request = new DashDownloadRequest
            {
                ManifestUri = item.Url,
                OutputPath = finalPath ?? string.Empty,
                Connections = Math.Clamp(run.Granted, 1, 16),
                MaxHeight = item.MaxHeight,
                FfmpegPath = ffmpegPath,
                Headers = secrets is null ? [] : [.. secrets.Headers.Select(static h => new KeyValuePair<string, string>(h.Name, h.Value))],
                Cookie = secrets?.Cookie,
                UserAgent = e.UserAgent,
                Proxy = e.Proxy,
                KeepHeadersOnRedirect = e.KeepHeadersOnRedirect,
                HttpVersion = e.HttpVersion,
                OwnerId = item.Id,
                RateBucket = run.HlsBucket = CreateHlsBucket(item.MaxBytesPerSecond),
                GlobalBucket = _globalBucket,
                ResolveOutputBase = finalPath is null ? suggested => ResolveHlsBase(folder, categories, StreamFileName(requestedName, suggested)) : null,
                OutputSelected = path => ApplyTargetSelected(e, run, item => item with
                {
                    FinalPath = path,
                    CanResume = true,
                    State = item.State == DownloadState.Starting ? DownloadState.Downloading : item.State,
                }),
            };
        }

        run.Cts.Token.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        try
        {
            var result = await _dash.DownloadAsync(request, new DashProgressSink(this, e, run), run.Cts.Token).ConfigureAwait(false);
            return new DownloadResult(result.OutputPath, result.BytesWritten, watch.Elapsed, null, Resumed: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw MapMediaException(ex);
        }
    }

    private static SharedTokenBucket CreateHlsBucket(long? bytesPerSecond)
    {
        var bucket = SharedTokenBucket.CreateUnlimited();
        bucket.SetRate(bytesPerSecond);
        return bucket;
    }

    /// <summary>
    /// İstenen ad (uzantı ya da sayfa başlığı gibi uzantısız, ör. "Film Example") akış dosyası için tamamlanır: bilinen bir medya uzantısı
    /// yoksa önerilen adın uzantısı (<c>.ts</c>/<c>.mp4</c>) eklenir. Ayrı ses birleştirilecekse nihai uzantı indiricide <c>.mp4</c>'e zorlanır.
    /// </summary>
    internal static string StreamFileName(string? requested, string suggested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return suggested;
        }

        return Path.GetExtension(requested).ToLowerInvariant() is ".ts" or ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".m4a" or ".flv"
            ? requested
            : requested + Path.GetExtension(suggested);
    }

    private static string ResolveHlsBase(string folder, System.Collections.Immutable.ImmutableArray<DownloadCategory> categories, string name)
    {
        var target = categories.IsDefaultOrEmpty
            ? folder
            : DownloadCategories.ResolveFolder(folder, DownloadCategories.Match(name, categories));
        return PathHelper.CombineSafe(target, name);
    }

    /// <summary>
    /// HLS/DASH hatalarını (ffmpeg birleştirme hatası dahil: HLS yolunda da <see cref="DashException"/> gelir) kuyruğun kullandığı
    /// <see cref="BoltFetchException"/> kodlarına çevirir (iptal burada gelmez).
    /// </summary>
    private static Exception MapMediaException(Exception ex) => ex switch
    {
        BoltFetchException => ex,
        HlsException hls => new BoltFetchException(hls.Code switch
        {
            HlsErrorCode.LiveStreamNotSupported => BoltFetchErrorCode.MediaLiveStreamNotSupported,
            HlsErrorCode.EncryptionNotSupported or HlsErrorCode.InvalidEncryption => BoltFetchErrorCode.MediaEncrypted,
            HlsErrorCode.SeparateAudioRequiresMuxer => BoltFetchErrorCode.MediaMuxerRequired,
            HlsErrorCode.RangeNotHonored => BoltFetchErrorCode.RangeNotHonored,
            _ => BoltFetchErrorCode.MediaMalformed, // NotPlaylist, Malformed, TooLarge, UnsupportedMapChange, NoMatchingVariant
        }, hls.Message, inner: hls),
        DashException dash => new BoltFetchException(dash.Code switch
        {
            DashErrorCode.LiveNotSupported => BoltFetchErrorCode.MediaLiveStreamNotSupported,
            DashErrorCode.EncryptionNotSupported => BoltFetchErrorCode.MediaEncrypted,
            DashErrorCode.MuxerRequired => BoltFetchErrorCode.MediaMuxerRequired,
            DashErrorCode.MediaMuxFailed => BoltFetchErrorCode.MediaMuxFailed,
            DashErrorCode.RangeNotHonored => BoltFetchErrorCode.RangeNotHonored,
            DashErrorCode.ResumeConflict => BoltFetchErrorCode.DownloadInProgress, // devam bilgisi başka bir indirmeye ait
            _ => BoltFetchErrorCode.MediaMalformed, // Malformed, TooLarge, MultiPeriodNotSupported, NoMatchingRepresentation
        }, dash.Message, inner: dash),
        HttpRequestException { StatusCode: { } status } http => new BoltFetchException(BoltFetchErrorCode.HttpStatus, http.Message, status, http),
        HttpRequestException or TimeoutException => new BoltFetchException(BoltFetchErrorCode.RetriesExhausted, ex.Message, inner: ex),
        IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28 =>
            new BoltFetchException(BoltFetchErrorCode.DiskFull, ex.Message, inner: ex),
        IOException or UnauthorizedAccessException => new BoltFetchException(BoltFetchErrorCode.DiskWriteFailed, ex.Message, inner: ex),
        _ => ex,
    };

    private sealed class HlsProgressSink(DownloadManager manager, Entry entry, Run run) : IProgress<HlsProgress>
    {
        public void Report(HlsProgress value) => manager.OnProgress(entry, run, ToProgress(value, run.Granted));
    }

    private sealed class DashProgressSink(DownloadManager manager, Entry entry, Run run) : IProgress<DashProgress>
    {
        public void Report(DashProgress value) => manager.OnProgress(entry, run, ToProgress(
            new HlsProgress(value.SegmentsDone, value.SegmentsTotal, value.BytesDownloaded, value.EstimatedTotalBytes, value.BytesPerSecond),
            run.Granted));
    }

    private static DownloadProgress ToProgress(HlsProgress p, int connections)
    {
        var eta = p.EstimatedTotalBytes is { } total ? SpeedTracker.EstimateEta(Math.Max(0, total - p.BytesDownloaded), p.BytesPerSecond) : null;
        var done = Math.Min(p.SegmentsDone, p.SegmentsTotal);
        return new DownloadProgress(
            p.EstimatedTotalBytes, p.BytesDownloaded, p.BytesDownloaded, p.BytesPerSecond, eta, connections,
            new SegmentSummary(p.SegmentsTotal, p.SegmentsTotal - done, 0, done, 0));
    }

    private void OnProgress(Entry e, Run run, DownloadProgress progress)
    {
        var write = false;
        Guid id;
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run))
            {
                return;
            }

            id = e.Item.Id;
            // HLS/DASH toplam boyutu bir tahmindir ve segmentler indikçe düzelir; dosya indirmede ilk bilinen değer korunur.
            e.Item = e.Item with
            {
                PersistedBytes = progress.PersistedBytes,
                TotalBytes = e.Item.Media != MediaKind.File ? progress.TotalBytes ?? e.Item.TotalBytes : e.Item.TotalBytes ?? progress.TotalBytes,
            };

            // İlerleme baytları en çok ProgressPersistInterval'de bir yazılır (durum değişimleri zaten hemen yazılır).
            var now = _time.GetTimestamp();
            if (!_progressWriteInitialized || _time.GetElapsedTime(_lastProgressWrite, now) >= _options.ProgressPersistInterval)
            {
                _progressWriteInitialized = true;
                _lastProgressWrite = now;
                write = true;
            }
        }

        if (write)
        {
            RequestWrite();
        }

        Raise(ItemProgress, new ItemProgressEventArgs(id, progress));
    }

    private void Finish(Entry e, Run run, DownloadResult? result, Exception? error)
    {
        try
        {
            var p = new Pending();
            lock (_lock)
            {
                try
                {
                    ApplyOutcomeLocked(e, run, result, error, p);
                }
                finally
                {
                    e.Run = null; // yuva her durumda boşalır
                }

                ScheduleLocked(p);
            }

            Complete(p);
        }
        finally
        {
            // Bekleyenler (Pause/Cancel/Remove/Dispose) hiçbir istisnada sonsuza kadar takılmaz.
            run.Cts.Dispose();
            run.Done.TrySetResult();
        }
    }

    private void ApplyOutcomeLocked(Entry e, Run run, DownloadResult? result, Exception? error, Pending p)
    {
        var item = e.Item with { GrantedConnections = null };
        var now = _time.GetUtcNow();
        if (result is not null)
        {
            SetItem(e, item with
            {
                State = DownloadState.Completed,
                FinalPath = result.FilePath,
                TotalBytes = result.TotalBytes,
                PersistedBytes = result.TotalBytes,
                Hash = result.Hash,
                ErrorCode = null,
                ErrorMessage = null,
                HttpStatus = null,
                FinishedAt = now,
            }, p);
            return;
        }

        var cancelled = error is null || error is OperationCanceledException;
        var code = (error as BoltFetchException)?.Code ?? BoltFetchErrorCode.Unknown;
        int? httpStatus = (error as BoltFetchException)?.StatusCode is { } sc ? (int)sc : null;
        switch (run.Intent)
        {
            case StopIntent.Cancel:
                // Kullanıcı iptal etti: motor hatası (iptalle yarışan) sonucu değiştirmez.
                SetItem(e, item with { State = DownloadState.Cancelled, FinishedAt = now }, p);
                return;
            case StopIntent.Remove:
                return; // RemoveAsync öğeyi listeden çıkarır; görünür durum değişmez
        }

        // Pause niyetiyle yalnız bu iki hata Failed kalır (devam etmek anlamsız: journal geçersiz / dosya bozuk).
        var fatalForResume = code is BoltFetchErrorCode.RemoteFileChanged or BoltFetchErrorCode.HashMismatch;
        if (!cancelled && (run.Intent == StopIntent.None || fatalForResume))
        {
            SetItem(e, item with
            {
                State = DownloadState.Failed,
                ErrorCode = code,
                HttpStatus = httpStatus,
                ErrorMessage = Redact(e, error!.Message),
                FinishedAt = now,
            }, p);
            return;
        }

        // Pause (ya da beklenmeyen iptal): duraklatılmış; devam istenmişse yeniden kuyruğa. Duraklatma sırasında oluşan başka bir hata görünür kalır.
        run.StoppedByPause = true;
        var paused = item with
        {
            State = DownloadState.Paused,
            ErrorCode = cancelled ? item.ErrorCode : code,
            HttpStatus = cancelled ? item.HttpStatus : httpStatus,
            ErrorMessage = cancelled ? item.ErrorMessage : Redact(e, error!.Message),
        };
        SetItem(e, run.ResumeAfterPause ? QueuedItem(paused) : paused, p);
    }

    /// <summary>Hata iletisinde geçen sırlar (başlık/cookie/proxy kullanıcı ve parolası) saklanmadan önce maskelenir.</summary>
    private static string Redact(Entry e, string message)
    {
        if (e.Secrets is not { } s)
        {
            return message;
        }

        var values = s.Headers.Select(static h => h.Value).Append(s.Cookie).Append(s.ProxyUser).Append(s.ProxyPassword)
            .Where(static v => !string.IsNullOrEmpty(v)).Distinct().OrderByDescending(static v => v!.Length);
        foreach (var v in values)
        {
            message = message.Replace(v!, "***", StringComparison.Ordinal);
        }

        return message;
    }

    private const string SharedPathReason = "Aynı dosya yoluna başvuran başka bir indirme öğesi var; başka bir indirmeye ait olduğu için silinmedi.";

    private const string OtherDownloadReason = "Bu dosyanın devam bilgisi başka bir adrese ait; başka bir indirmeye ait olduğu için silinmedi.";

    /// <summary>Öğenin silinebilecek dosyalarından diskte var olanlar (.part, .idm.meta ve tamamlandıysa nihai dosya).</summary>
    private static List<string> ExistingCandidates(string finalPath, bool completed)
    {
        var candidates = new List<string> { ResumeJournal.PartPathFor(finalPath), ResumeJournal.MetaPathFor(finalPath) };
        if (completed)
        {
            candidates.Add(finalPath);
        }

        return [.. candidates.Where(static path => File.Exists(PathHelper.ToLongPath(path)))];
    }

    /// <summary>
    /// HLS öğesinin dosyaları. Sahiplik: <c>.hls.json</c> bu öğenin kimliğine (sahipsizse liste adresine) ait değilse hiçbir şeye dokunulmaz.
    /// <c>.hlsparts</c> altında yalnız indiricinin adlandırdığı dosyalar (<c>00001.seg</c>…, <c>init.seg</c>, <c>assembly.tmp</c>; sayı durum
    /// dosyasından) silinir, joker yok; dizin yalnız boşsa silinir. Ardından <c>.part</c>, tamamlandıysa nihai dosya ve durum dosyası.
    /// </summary>
    private static (List<string> Failed, List<string> Skipped) DeleteHlsItemFiles(string finalPath, Uri url, Guid id, bool completed)
    {
        var skipped = new List<string>();
        try
        {
            using var targetLock = ResumeJournal.Acquire(finalPath);
            var statePath = finalPath + ".hls.json";
            var state = HlsCheckpoint.ReadState(finalPath);
            if (File.Exists(statePath) && !HlsCheckpoint.StateBelongsTo(state, url, id.ToString("N")))
            {
                return ([], ExistingHlsCandidates(finalPath, completed));
            }

            DeleteHlsParts(finalPath, state, skipped);

            // Ayrı ses izi (varsa): kendi durum dosyası/parça dizini; bize ait değilse dokunulmaz.
            var audioBase = finalPath + HlsDownloader.AudioSuffix;
            if (File.Exists(audioBase + ".hls.json") || Directory.Exists(audioBase + ".hlsparts"))
            {
                var audioState = HlsCheckpoint.ReadState(audioBase);
                if (File.Exists(audioBase + ".hls.json") && !HlsCheckpoint.StateBelongsTo(audioState, url, id.ToString("N")))
                {
                    skipped.AddRange(ExistingHlsCandidates(audioBase, completed: false));
                }
                else
                {
                    DeleteHlsParts(audioBase, audioState, skipped);
                }
            }

            TryDeleteFile(ResumeJournal.PartPathFor(finalPath));
            if (completed)
            {
                TryDeleteFile(finalPath);
            }
        }
        catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress)
        {
            // Başka bir indirme bu hedefi kullanıyor: dokunulmaz, ama kullanıcıya silinmediği bildirilir.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // En iyi çaba: aşağıda varlık denetimiyle raporlanır.
        }

        return ([.. ExistingHlsCandidates(finalPath, completed).Where(path => !skipped.Contains(path))], skipped);
    }

    /// <summary>Bir HLS izinin parça dosyaları (yalnız indiricinin adları) ve durum dosyası; dizin yalnız boşsa silinir.</summary>
    private static void DeleteHlsParts(string output, HlsDownloadState? state, List<string> skipped)
    {
        var parts = output + ".hlsparts";
        if (Directory.Exists(parts) && (File.GetAttributes(parts) & FileAttributes.ReparsePoint) == 0)
        {
            var names = new List<string> { "init.seg", "init.seg.tmp", "assembly.tmp", HlsCheckpoint.MuxStagingName };
            for (var i = 1; i <= Math.Min(state?.SegmentCount ?? 0, 100_000); i++)
            {
                names.Add(i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + ".seg");
                names.Add(i.ToString("D5", System.Globalization.CultureInfo.InvariantCulture) + ".seg.tmp");
            }

            foreach (var name in names)
            {
                TryDeleteFile(Path.Combine(parts, name));
            }

            try
            {
                Directory.Delete(parts); // özyinelemesiz: yabancı dosya varsa kalır
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Directory.Exists(parts) && Directory.EnumerateFileSystemEntries(parts).Any(entry => !names.Contains(Path.GetFileName(entry))))
                {
                    skipped.Add(parts); // içinde bize ait olmayan dosya var: dokunulmadı
                }
            }
        }

        TryDeleteFile(output + ".hls.json.tmp");
        TryDeleteFile(output + ".hls.json");
    }

    private static List<string> ExistingHlsCandidates(string finalPath, bool completed)
    {
        var candidates = new List<string>
        {
            finalPath + ".hls.json", finalPath + ".hls.json.tmp", ResumeJournal.PartPathFor(finalPath), finalPath + ".hlsparts",
            finalPath + HlsDownloader.AudioSuffix + ".hls.json",
            finalPath + HlsDownloader.AudioSuffix + ".hls.json.tmp", finalPath + HlsDownloader.AudioSuffix + ".hlsparts",
        };
        if (completed)
        {
            candidates.Add(finalPath);
        }

        return [.. candidates.Where(static path => File.Exists(path) || Directory.Exists(path))];
    }

    /// <summary>
    /// DASH öğesinin dosyaları. Sahiplik: <c>.dash.json</c> bu öğenin kimliğine (sahipsizse MPD adresine) ait değilse hiçbir şeye dokunulmaz.
    /// <c>.dashparts</c> altında yalnız indiricinin adlandırdığı dosyalar (<c>video.00000.seg</c>…, iz dosyaları) silinir, joker yok; dizin yalnız
    /// boşsa silinir. Ardından yarım ffmpeg çıktısı, <c>.part</c> ve tamamlandıysa nihai dosya.
    /// </summary>
    private static (List<string> Failed, List<string> Skipped) DeleteDashItemFiles(string finalPath, Uri url, Guid id, bool completed)
    {
        var skipped = new List<string>();
        try
        {
            using var targetLock = ResumeJournal.Acquire(finalPath);
            var statePath = finalPath + ".dash.json";
            if (File.Exists(statePath) && !DashCheckpoint.StateBelongsTo(DashCheckpoint.ReadState(finalPath), url, id))
            {
                return ([], ExistingDashCandidates(finalPath, completed));
            }

            var parts = finalPath + ".dashparts";
            if (Directory.Exists(parts) && (File.GetAttributes(parts) & FileAttributes.ReparsePoint) == 0)
            {
                foreach (var file in Directory.EnumerateFiles(parts).Where(static path => DashCheckpoint.IsOwnPartName(Path.GetFileName(path))))
                {
                    TryDeleteFile(file);
                }

                try
                {
                    Directory.Delete(parts); // özyinelemesiz: yabancı dosya varsa kalır
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (Directory.Exists(parts))
                    {
                        skipped.Add(parts); // içinde bize ait olmayan dosya var: dokunulmadı
                    }
                }
            }

            TryDeleteFile(ResumeJournal.PartPathFor(finalPath));
            if (completed)
            {
                TryDeleteFile(finalPath);
            }

            TryDeleteFile(statePath);
        }
        catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress)
        {
            // Başka bir indirme bu hedefi kullanıyor: dokunulmaz, ama kullanıcıya silinmediği bildirilir.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // En iyi çaba: aşağıda varlık denetimiyle raporlanır.
        }

        return ([.. ExistingDashCandidates(finalPath, completed).Where(path => !skipped.Contains(path))], skipped);
    }

    private static List<string> ExistingDashCandidates(string finalPath, bool completed)
    {
        var candidates = new List<string>
        {
            finalPath + ".dash.json", ResumeJournal.PartPathFor(finalPath), finalPath + ".dashparts",
        };
        if (completed)
        {
            candidates.Add(finalPath);
        }

        return [.. candidates.Where(static path => File.Exists(path) || Directory.Exists(path))];
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Yalnız bu öğeye ait dosyalar silinir: journal yoksa ya da journal bu öğenin URL'sine aitse (başka URL'nin journal'ı varsa dokunulmaz).
    /// Tamamlanmış öğede nihai dosya da silinir. Silinemeyen (hâlâ var olan) dosyalar <c>Failed</c>, bilerek dokunulmayanlar <c>Skipped</c> döner.
    /// </summary>
    private (List<string> Failed, List<string> Skipped) DeleteItemFiles(string finalPath, Uri url, bool completed)
    {
        var failed = new List<string>();
        try
        {
            using var journalLock = ResumeJournal.Acquire(finalPath);
            var (status, meta) = ResumeJournal.TryLoad(finalPath);
            var owned = status == JournalLoadStatus.Missing
                || (status == JournalLoadStatus.Ok && string.Equals(meta!.Url, url.AbsoluteUri, StringComparison.Ordinal));
            if (!owned)
            {
                return (failed, ExistingCandidates(finalPath, completed)); // başkasının journal'ı: bilerek dokunulmadı, kullanıcıya bildirilir
            }

            ResumeJournal.DiscardFiles(finalPath, includePart: true); // hataları yutar; kalanlar aşağıda varlık denetimiyle bulunur
            if (completed)
            {
                try
                {
                    File.Delete(PathHelper.ToLongPath(finalPath));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // aşağıda varlık denetimiyle raporlanır
                }
            }
        }
        catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress)
        {
            // Başka bir indirme bu hedefi kullanıyor: dokunulmaz, ama kullanıcıya silinmediği bildirilir.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // En iyi çaba: aşağıda varlık denetimiyle raporlanır.
        }

        failed.AddRange(ExistingCandidates(finalPath, completed));
        return (failed, []);
    }
}
