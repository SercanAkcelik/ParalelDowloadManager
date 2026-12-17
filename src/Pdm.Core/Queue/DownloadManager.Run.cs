using System.Diagnostics;
using System.Net.Http;
using Pdm.Engine;
using Pdm.Media;
using Pdm.Media.Dash;
using Pdm.Media.Hls;
using Pdm.Media.Tools;
using Pdm.Media.YtDlp;
using Pdm.Migration;
using Pdm.Models;
using Pdm.Settings;
using Pdm.Storage;
using Pdm.Telemetry;
using Pdm.Throttling;

namespace Pdm.Queue;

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
            else if (e.Item.Media == MediaKind.YouTube)
            {
                result = await RunYouTubeAsync(e, run).ConfigureAwait(false);
            }
            else
            {
                DownloadRequest request;
                string? finalPath;
                bool shared;
                DownloadItem snapshot;
                lock (_lock)
                {
                    request = BuildRequest(e, run);
                    finalPath = e.Item.FinalPath;
                    shared = SharesFinalPathWithOther(e, activeOnly: false);
                    snapshot = e.Item;
                }

                var recovered = TryRecoverReplacement(snapshot); // disk denetimi kilit dışında

                run.Cts.Token.ThrowIfCancellationRequested();
                if (recovered is null)
                {
                    if (finalPath is not null && !shared)
                    {
                        DiscardCorruptJournal(finalPath);
                    }

                    result = await _engine.DownloadAsync(request, new ProgressSink(this, e, run), run.Cts.Token, run.Control).ConfigureAwait(false);
                }
                else
                {
                    result = recovered; // "üzerine yaz" indirmesi önceki oturumda bitmişti; yeniden indirilmez
                }

                result = ApplyReplaceTarget(e, run, result);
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
            ResumeMode = item.FinalPath is not null && (item.ForceRestart || item.CanResume == false) ? ResumeMode.Never : ResumeMode.Auto,
            Proxy = e.Proxy,
            OverwriteExisting = false,
            AvoidSameUrlPartials = item.FinalPath is null && item.AvoidSameUrlPartials,
            ReservedPaths = item.FinalPath is null ? ReservedPathsFor(e) : [],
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
                ResumeJournal.DiscardFilesStrict(finalPath); // meta silinemezse .part'a dokunulmaz, hata yayılır
            }
        }
        catch (PdmException ex) when (ex.Code == PdmErrorCode.DownloadInProgress)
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
            StatusNote = null,
            // Devamdaki probe Range desteğinin kalktığını gösterdi; motor .part'ı atıp baştan başladı: "İndiriliyor (baştan)".
            RestartedFromScratch = item.RestartedFromScratch || info.RestartedFromScratch,
            RestartReason = info.RestartedFromScratch ? RestartReason.RangeLost : item.RestartReason,
            ForceRestart = false,
            PersistedBytes = info.RestartedFromScratch ? 0 : item.PersistedBytes,
            State = item.State == DownloadState.Starting ? DownloadState.Downloading : item.State,
        });

    /// <summary>İlk probe yeniden denenirken durum metni (yalnız bellekte; kuyruk dosyası ayrıca yazılmaz).</summary>
    private void OnProbeStatus(Entry e, Run run, ProbeStatusInfo info)
    {
        var p = new Pending();
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run) || e.Item.State != DownloadState.Starting)
            {
                return;
            }

            SetItem(e, e.Item with { StatusNote = info.Text }, p);
            p.Write = false; // geçici metin: kuyruk dosyasını tetiklemez
        }

        Complete(p);
    }

    /// <summary>İndirme sürerken bekleme notu (hepsi durdu / 429 kapısı); null = temizle. Yalnız bellekte; kuyruk dosyası yazılmaz.</summary>
    private void OnWaitStatus(Entry e, Run run, string? text)
    {
        var p = new Pending();
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run) || e.Item.State != DownloadState.Downloading
                || string.Equals(e.Item.StatusNote, text, StringComparison.Ordinal))
            {
                return;
            }

            SetItem(e, e.Item with { StatusNote = text }, p);
            p.Write = false;
        }

        Complete(p);
    }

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

    // ---- YouTube (yt-dlp) ----

    private string? _ytDlpPath;

    /// <summary>
    /// yt-dlp.exe yolu (YouTube öğeleri; null/boş → kurulum klasörü <c>%LOCALAPPDATA%\PDM\tools\yt-dlp</c>, sonra PATH).
    /// Çalışan indirmeyi etkilemez; sonraki başlatmalar kullanır.
    /// </summary>
    public void SetYtDlpPath(string? path)
    {
        lock (_lock)
        {
            _ytDlpPath = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        }
    }

    /// <summary>Hedef klasörde öğeye özel hazırlık dizini: yt-dlp tüm ara dosyalarını burada üretir (sahiplik kimlikten bellidir).</summary>
    /// <remarks>
    /// Eski ad geçişi: <c>.pdm-&lt;kimlik&gt;</c> yoksa ama eski <c>.boltfetch-&lt;kimlik&gt;</c> varsa (yarım yt-dlp indirmesi) önce
    /// yeni ada taşınır; taşınamazsa eski klasör kullanılır (devam bozulmasın).
    /// </remarks>
    internal static string YouTubeStagingDirectory(string targetFolder, Guid id)
    {
        var folder = Path.GetFullPath(targetFolder);
        var current = Path.Combine(folder, ".pdm-" + id.ToString("N"));
        var legacy = Path.Combine(folder, LegacyNames.YouTubeStagingPrefix + id.ToString("N"));
        try
        {
            if (!Directory.Exists(current) && Directory.Exists(legacy))
            {
                Directory.Move(legacy, current);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Directory.Exists(current) ? current : legacy;
        }

        return current;
    }

    /// <summary>Hazırlık dizinindeki yt-dlp çıktılarının ortak öneki (<c>-o</c> şablonu <c>media.%(ext)s</c>); yalnız bu önekli dosyalar silinir.</summary>
    internal const string YouTubeStagingBaseName = "media";

    private static readonly string[] MediaExtensions = [".mp4", ".mkv", ".webm", ".m4a", ".mp3", ".opus", ".ogg", ".mov", ".flv", ".m4v", ".ts", ".aac", ".wav"];

    /// <summary>
    /// Nihai dosya adının uzantısız kökü: kullanıcının adı, yoksa video başlığı, yoksa video kimliği, yoksa "video". Temizlenir,
    /// bilinen medya uzantısı kırpılır ve 120 karaktere indirilir (hazırlık dizini ve yt-dlp ara adları için yol payı).
    /// </summary>
    internal static string YouTubeBaseName(string? requested, string? title, Uri url)
    {
        foreach (var candidate in new[] { requested, title, MediaDetector.TryGetYouTubeVideoId(url, out var id) ? id : null })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            var name = FilenameSanitizer.Sanitize(candidate);
            if (MediaExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            {
                name = FilenameSanitizer.Sanitize(name[..^Path.GetExtension(name).Length]);
            }

            if (name.Length > 120)
            {
                name = name[..(char.IsHighSurrogate(name[119]) ? 119 : 120)];
            }

            name = name.TrimEnd('.', ' ');
            if (name.Length > 0)
            {
                return name;
            }
        }

        return "video";
    }

    /// <summary>
    /// YouTube öğesini yt-dlp ile çalıştırır. Ara dosyalar <c>&lt;hedef&gt;\.pdm-&lt;kimlik&gt;\media.*</c> altında üretilir; bitince
    /// tek dosya hedefe (kategori klasörü dahil) üzerine yazmadan taşınır. Duraklat = süreç ağacı öldürülür, <c>.part</c> kalır;
    /// devam aynı komuttur (<c>--continue</c>). Hız sınırı yalnız başlangıçta (<c>--limit-rate</c>) uygulanır, çalışırken ve küresel sınır etkisizdir.
    /// </summary>
    private async Task<DownloadResult> RunYouTubeAsync(Entry e, Run run)
    {
        var token = run.Cts.Token;
        string? configured;
        Uri url;
        string folder;
        string? requestedName;
        string selector;
        long? limit;
        Guid id;
        bool applyCategory;
        System.Collections.Immutable.ImmutableArray<DownloadCategory> categories;
        string? pending;
        lock (_lock)
        {
            var item = e.Item;
            pending = item.PendingFinalPath;
            configured = _ytDlpPath;
            url = item.Url;
            folder = item.TargetFolder;
            requestedName = item.FileName;
            selector = YtDlpClient.IsValidFormatSelector(item.FormatSelector) ? item.FormatSelector! : YtDlpClient.BestFormatSelector;
            limit = item.MaxBytesPerSecond;
            id = item.Id;
            applyCategory = item.ApplyCategory;
            categories = _categories;
        }

        if (!MediaDetector.IsYouTubeUrl(url))
        {
            // Add bunu zaten denetler; elle düzenlenmiş kuyruk dosyası yt-dlp'yi rastgele bir siteye yöneltemesin.
            throw new PdmException(PdmErrorCode.YtDlpFailed, "Adres bir YouTube video sayfası değil.");
        }

        // Taşıma ile "Completed" kaydı arasında kesinti olduysa: hazırlıkta çıktı yok ama işaretli hedef dosya var → yeniden indirmeden tamamla.
        var stagingDir = YouTubeStagingDirectory(folder, id);
        if (pending is not null)
        {
            if (File.Exists(pending) && !HasStagedOutput(stagingDir))
            {
                CleanYouTubeStaging(stagingDir, [], []);
                return new DownloadResult(pending, new FileInfo(pending).Length, TimeSpan.Zero, null, Resumed: true);
            }

            ApplyTargetSelected(e, run, item => item with { PendingFinalPath = null }); // işaret geçersiz: yeniden çalıştırılır
        }

        var ytDlp = (_options.FindYtDlp ?? YtDlpLocator.Find)(configured);
        if (ytDlp is null)
        {
            throw new PdmException(PdmErrorCode.YtDlpNotFound, "yt-dlp bulunamadı.");
        }

        var ffmpeg = (_options.FindFfmpeg ?? FfmpegLocator.Find)(await VerifiedFfmpegPathAsync(token).ConfigureAwait(false));
        if (ffmpeg is null && YtDlpClient.SelectorNeedsFfmpeg(selector))
        {
            // Ses ve görüntü ayrı biçimlerde: yt-dlp birleştiremezse ayrı dosyalar bırakır; bu yüzden ffmpeg yoksa hiçbir şey oluşturmadan düşülür.
            throw new PdmException(PdmErrorCode.MediaMuxerRequired, "Ses ve görüntüyü birleştirmek için ffmpeg bulunamadı.");
        }

        var client = new YtDlpClient(ytDlp, _options.YtDlpRunner);
        var options = new YtDlpOptions(ffmpeg, MergeToMp4: false, LimitRateBytesPerSecond: limit);
        token.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        try
        {
            // İlk çalıştırmada (hazırlık dizini yok) ya da ad bilinmiyorsa video bilgisi okunur: canlı yayın indirmeye başlamadan elenir
            // (yt-dlp canlı yayını sonsuza dek indirirdi), başlık ad olur. Devam eden çalıştırmalar bilgiyi yeniden sormaz.
            var staging = stagingDir;
            ValidateYouTubeStaging(folder, staging);
            string? title = null;
            if (string.IsNullOrWhiteSpace(requestedName) || !Directory.Exists(staging))
            {
                title = (await client.GetInfoAsync(url, options, token).ConfigureAwait(false)).Title;
            }

            var baseName = YouTubeBaseName(requestedName, title, url);

            ApplyTargetSelected(e, run, item => item with
            {
                FileName = baseName, // devam eden çalıştırmalarda aynı ad (başlık yeniden sorulmaz)
                CanResume = true,
                State = item.State == DownloadState.Starting ? DownloadState.Downloading : item.State,
            });

            Directory.CreateDirectory(staging);
            ValidateYouTubeStaging(folder, staging);
            token.ThrowIfCancellationRequested();
            var produced = await client.DownloadAsync(url, selector, Path.Combine(staging, YouTubeStagingBaseName), options,
                new YtDlpProgressSink(this, e, run), token).ConfigureAwait(false);

            var full = Path.GetFullPath(produced);
            if (!string.Equals(Path.GetDirectoryName(full), staging, StringComparison.OrdinalIgnoreCase)
                || !IsOwnStagingName(Path.GetFileName(full))
                || !File.Exists(full) || (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
            {
                throw new PdmException(PdmErrorCode.YtDlpFailed, "yt-dlp beklenmeyen bir çıktı yolu bildirdi.");
            }

            token.ThrowIfCancellationRequested();
            ValidateYouTubeStaging(folder, staging);
            var finalPath = MoveToTarget(full, folder, applyCategory ? categories : default, baseName,
                target => ApplyTargetSelected(e, run, item => item with { PendingFinalPath = target })); // taşımadan ÖNCE kalıcı işaret
            CleanYouTubeStaging(staging, [], []);
            return new DownloadResult(finalPath, new FileInfo(finalPath).Length, watch.Elapsed, null, Resumed: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw MapMediaException(ex);
        }
    }

    /// <summary>Hazırlık dizinindeki dosyayı hedefe taşır; ad doluysa <c>ad (1).uzantı</c>… (üzerine yazmaz, yarış durumunda yeniden dener).</summary>
    private static string MoveToTarget(string source, string folder, System.Collections.Immutable.ImmutableArray<DownloadCategory> categories, string baseName,
        Action<string> markPending)
    {
        var extension = Path.GetExtension(source);
        var firstName = baseName + extension;
        var targetFolder = categories.IsDefaultOrEmpty
            ? folder
            : DownloadCategories.ResolveFolder(folder, DownloadCategories.Match(firstName, categories));
        Directory.CreateDirectory(targetFolder);
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var name = attempt == 0 ? firstName : $"{baseName} ({attempt}){extension}";
            var candidate = PathHelper.CombineSafe(targetFolder, name);
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                continue;
            }

            markPending(candidate);
            try
            {
                File.Move(source, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // başka bir işlem aynı adı aldı: sıradaki ad
            }
        }

        throw new PdmException(PdmErrorCode.DiskWriteFailed, "Hedef klasörde uygun bir dosya adı bulunamadı.");
    }

    // yt-dlp'nin bu öğe için üretebileceği adlar: media.<ext>, media.f<id>.<ext>, media.temp.<ext> + .part/.ytdl/.temp ve -Frag<N>.
    private static readonly System.Text.RegularExpressions.Regex OwnStagingName = new(
        @"^media(\.f[A-Za-z0-9_-]+|\.temp)?\.(mp4|mkv|webm|m4a|mp3|opus|ogg|mov|flv|m4v|ts|aac|wav|3gp)(\.(part|ytdl|temp))?(-Frag\d+(\.(part|ytdl))?)?$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static bool IsOwnStagingName(string name) => OwnStagingName.IsMatch(name);

    /// <summary>Hazırlıkta tamamlanmış (ara/.part olmayan) <c>media.&lt;ext&gt;</c> çıktısı var mı.</summary>
    private static bool HasStagedOutput(string staging)
    {
        try
        {
            return Directory.Exists(staging) && Directory.EnumerateFiles(staging).Any(path =>
                IsOwnStagingName(Path.GetFileName(path))
                && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^media\.[A-Za-z0-9]+$"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // belirsiz: tamamlandı sayma
        }
    }

    /// <summary>Hazırlık dizini gerçek bir dizin (bağlantı noktası/sembolik bağ değil) ve doğrudan hedef kökün altında olmalı; değilse hiçbir şey yazılmaz.</summary>
    private static void ValidateYouTubeStaging(string folder, string staging)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var full = Path.GetFullPath(staging);
        if (!string.Equals(Path.GetDirectoryName(full), root, StringComparison.OrdinalIgnoreCase)
            || File.Exists(full)
            || (Directory.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0))
        {
            throw new PdmException(PdmErrorCode.DiskWriteFailed, "Hazırlık klasörü güvenli değil (bağlantı noktası ya da dosya).");
        }
    }

    /// <summary>
    /// Hazırlık dizininde yalnız <c>media.</c> önekli dosyaları siler; bize ait olmayan girdilere dokunmaz (<paramref name="skipped"/>'e eklenir).
    /// Dizin yalnız boşsa silinir (özyinelemesiz); bağlantı noktası (reparse) olan dizine girilmez.
    /// </summary>
    private static void CleanYouTubeStaging(string staging, List<string> failed, List<string> skipped)
    {
        try
        {
            if (!Directory.Exists(staging))
            {
                return;
            }

            if ((File.GetAttributes(staging) & FileAttributes.ReparsePoint) != 0)
            {
                skipped.Add(staging);
                return;
            }

            foreach (var entry in Directory.EnumerateFileSystemEntries(staging).ToArray())
            {
                var isOwnFile = !Directory.Exists(entry) && (File.GetAttributes(entry) & FileAttributes.ReparsePoint) == 0
                    && IsOwnStagingName(Path.GetFileName(entry));
                if (!isOwnFile)
                {
                    skipped.Add(entry);
                    continue;
                }

                TryDeleteFile(entry);
                if (File.Exists(entry))
                {
                    failed.Add(entry);
                }
            }

            if (skipped.Count == 0 && failed.Count == 0)
            {
                Directory.Delete(staging); // özyinelemesiz
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (Directory.Exists(staging) && !failed.Contains(staging) && !skipped.Contains(staging))
            {
                failed.Add(staging);
            }
        }
    }

    /// <summary>
    /// YouTube öğesinin dosyaları: hazırlık dizini (yalnız <c>media.</c> önekli dosyalar) ve tamamlandıysa hedefe taşınmış dosya
    /// (adı öğenin adıyla başlamalı; başka bir öğeyle ortak yol ise dokunulmaz).
    /// </summary>
    private static RemoveResult DeleteYouTubeItemFiles(DownloadItem removed, bool shared)
    {
        var failed = new List<string>();
        var skipped = new List<string>();
        CleanYouTubeStaging(YouTubeStagingDirectory(removed.TargetFolder, removed.Id), failed, skipped);
        string? reason = skipped.Count > 0 ? "Hazırlık klasöründe PDM'ye ait olmayan dosya var; silinmedi." : null;
        if (removed.State == DownloadState.Completed && removed.FinalPath is { } finalPath && File.Exists(finalPath))
        {
            var ownName = removed.FileName is { Length: > 0 } name
                && Path.GetFileNameWithoutExtension(finalPath).StartsWith(name, StringComparison.OrdinalIgnoreCase);
            if (shared || !ownName)
            {
                skipped.Add(finalPath);
                reason = shared ? SharedPathReason : OtherDownloadReason;
            }
            else
            {
                TryDeleteFile(finalPath);
                if (File.Exists(finalPath))
                {
                    failed.Add(finalPath);
                }
            }
        }

        return new RemoveResult(true, failed, skipped, reason);
    }

    private sealed class YtDlpProgressSink(DownloadManager manager, Entry entry, Run run) : IProgress<YtDlpProgress>
    {
        private long _baseBytes;
        private long _last;

        /// <summary>yt-dlp her biçim (görüntü, sonra ses) için sayacı sıfırdan başlatır: sıfırlanma algılanıp toplam birikir (ilerleme geri gitmez).</summary>
        public void Report(YtDlpProgress value)
        {
            var current = value.DownloadedBytes ?? _last;
            if (current < _last)
            {
                _baseBytes += _last;
            }

            _last = current;
            var downloaded = _baseBytes + current;
            var known = value.TotalBytes ?? value.EstimatedTotalBytes;
            long? total = known is { } size ? _baseBytes + size : null;
            var speed = value.SpeedBytesPerSecond ?? 0;
            var eta = total is { } t ? SpeedTracker.EstimateEta(Math.Max(0, t - downloaded), speed) : null;
            manager.OnProgress(entry, run, new DownloadProgress(total, downloaded, downloaded, speed, eta, 1, new SegmentSummary(1, 0, 1, 0, 0)));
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
    /// <see cref="PdmException"/> kodlarına çevirir (iptal burada gelmez).
    /// </summary>
    private static Exception MapMediaException(Exception ex) => ex switch
    {
        PdmException => ex,
        HlsException hls => new PdmException(hls.Code switch
        {
            HlsErrorCode.LiveStreamNotSupported => PdmErrorCode.MediaLiveStreamNotSupported,
            HlsErrorCode.EncryptionNotSupported or HlsErrorCode.InvalidEncryption => PdmErrorCode.MediaEncrypted,
            HlsErrorCode.SeparateAudioRequiresMuxer => PdmErrorCode.MediaMuxerRequired,
            HlsErrorCode.RangeNotHonored => PdmErrorCode.RangeNotHonored,
            _ => PdmErrorCode.MediaMalformed, // NotPlaylist, Malformed, TooLarge, UnsupportedMapChange, NoMatchingVariant
        }, hls.Message, inner: hls),
        DashException dash => new PdmException(dash.Code switch
        {
            DashErrorCode.LiveNotSupported => PdmErrorCode.MediaLiveStreamNotSupported,
            DashErrorCode.EncryptionNotSupported => PdmErrorCode.MediaEncrypted,
            DashErrorCode.MuxerRequired => PdmErrorCode.MediaMuxerRequired,
            DashErrorCode.MediaMuxFailed => PdmErrorCode.MediaMuxFailed,
            DashErrorCode.RangeNotHonored => PdmErrorCode.RangeNotHonored,
            DashErrorCode.ResumeConflict => PdmErrorCode.DownloadInProgress, // devam bilgisi başka bir indirmeye ait
            _ => PdmErrorCode.MediaMalformed, // Malformed, TooLarge, MultiPeriodNotSupported, NoMatchingRepresentation
        }, dash.Message, inner: dash),
        YtDlpException yt => new PdmException(yt.Code switch
        {
            YtDlpErrorCode.LiveNotSupported => PdmErrorCode.MediaLiveStreamNotSupported,
            YtDlpErrorCode.DrmProtected => PdmErrorCode.MediaEncrypted,
            YtDlpErrorCode.SignInRequired => PdmErrorCode.YtDlpSignInRequired,
            YtDlpErrorCode.Unavailable => PdmErrorCode.YtDlpUnavailable,
            YtDlpErrorCode.RateLimited => PdmErrorCode.YtDlpRateLimited,
            YtDlpErrorCode.ToolNotFound => PdmErrorCode.YtDlpNotFound,
            _ => PdmErrorCode.YtDlpFailed,
        }, yt.Message, inner: yt),
        HttpRequestException { StatusCode: { } status } http => new PdmException(PdmErrorCode.HttpStatus, http.Message, status, http),
        HttpRequestException or TimeoutException => new PdmException(PdmErrorCode.RetriesExhausted, ex.Message, inner: ex),
        IOException io when io.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28 =>
            new PdmException(PdmErrorCode.DiskFull, ex.Message, inner: ex),
        IOException or UnauthorizedAccessException => new PdmException(PdmErrorCode.DiskWriteFailed, ex.Message, inner: ex),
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
        // ForceRestart yalnız hedef seçilince (silme yapılınca) temizlenir; probe hatasıyla biten çalışmada niyet korunur.
        var item = e.Item with { GrantedConnections = null, StatusNote = null, RestartReason = e.Item.ForceRestart ? e.Item.RestartReason : RestartReason.None };
        var now = _time.GetUtcNow();
        if (result is not null)
        {
            if (item.ReplaceTarget is { } replaced && SamePath(replaced, result.FilePath))
            {
                // Dosya başka bir indirmenin sonucuyla değiştirildi: aynı yolu gösteren diğer öğeler artık sahibi değil (kalıcı işaret).
                foreach (var other in _entries)
                {
                    if (!ReferenceEquals(other, e) && SamePath(other.Item.FinalPath, result.FilePath) && !other.Item.FileReplaced)
                    {
                        SetItem(other, other.Item with { FileReplaced = true }, p);
                    }
                }
            }

            SetItem(e, item with
            {
                State = DownloadState.Completed,
                FinalPath = result.FilePath,
                PendingFinalPath = null,
                ReplaceTarget = null,
                ReplaceTargetSize = null,
                ReplaceTargetWriteTicks = null,
                ReplaceSourcePath = null,
                ReplaceSourceSize = null,
                ReplaceSourceTicks = null,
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

        // Duraklat niyeti yokken gelen iptal beklenmeyendir (ör. motor içi bir zaman aşımı sızdı): sessizce Paused yapılmaz, görünür hata verilir.
        var unexpectedCancel = run.Intent == StopIntent.None && error is OperationCanceledException;
        var cancelled = error is null || (error is OperationCanceledException && !unexpectedCancel);
        var code = (error as PdmException)?.Code ?? PdmErrorCode.Unknown;
        int? httpStatus = (error as PdmException)?.StatusCode is { } sc ? (int)sc : null;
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
        var fatalForResume = code is PdmErrorCode.RemoteFileChanged or PdmErrorCode.HashMismatch;
        if (!cancelled && (run.Intent == StopIntent.None || fatalForResume))
        {
            SetItem(e, item with
            {
                State = DownloadState.Failed,
                ReplaceSourcePath = null,
                ReplaceSourceSize = null,
                ReplaceSourceTicks = null,
                ErrorCode = code,
                HttpStatus = httpStatus,
                ErrorMessage = unexpectedCancel
                    ? "Sunucuya ulaşılamadı: bağlantı beklenmedik biçimde kesildi. İndirilen bölüm korundu; Devam'a basarak sürdürebilirsiniz."
                    : Redact(e, error!.Message),
                FinishedAt = now,
                // Motor hedefi seçtikten sonra hata verdiyse (ör. ResumeNotSafe) hedef kesin bilinir: "Baştan indir" yalnız bu yolla çalışır.
                FinalPath = item.FinalPath ?? (error as PdmException)?.TargetPath,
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

    private const string FileReplacedReason = "Bu dosya sonradan başka bir indirmeyle değiştirildi; artık o indirmeye ait olduğu için silinmedi.";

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
        catch (PdmException ex) when (ex.Code == PdmErrorCode.DownloadInProgress)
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
        catch (PdmException ex) when (ex.Code == PdmErrorCode.DownloadInProgress)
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
        catch (PdmException ex) when (ex.Code == PdmErrorCode.DownloadInProgress)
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
