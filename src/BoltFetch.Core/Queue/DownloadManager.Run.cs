using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;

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
    private void OnTargetSelected(Entry e, Run run, TargetSelectedInfo info)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run))
            {
                return;
            }

            var item = e.Item with
            {
                FinalPath = info.FinalPath,
                TotalBytes = info.Preview.TotalBytes,
                CanResume = info.CanResume,
                FinalUrl = info.Preview.FinalUri,
                ValidatorKind = info.Preview.ValidatorKind,
                State = e.Item.State == DownloadState.Starting ? DownloadState.Downloading : e.Item.State,
            };
            SetItem(e, item, new Pending());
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
            e.Item = e.Item with { PersistedBytes = progress.PersistedBytes, TotalBytes = e.Item.TotalBytes ?? progress.TotalBytes };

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
