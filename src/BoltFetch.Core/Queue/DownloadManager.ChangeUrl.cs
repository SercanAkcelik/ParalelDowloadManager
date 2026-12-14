using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Media;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;

namespace BoltFetch.Queue;

public sealed partial class DownloadManager
{
    private enum ChangeKind
    {
        NoProgress,
        Resume,
        Restart,
    }

    /// <summary>
    /// Duraklatılmış ya da başarısız öğenin adresini değiştirir (bkz. <see cref="ChangeUrlMode"/>). Yeni adres aynı dosyayı veriyorsa
    /// resume journal'ı (<c>.idm.meta</c>) yeni adrese göre yeniden yazılır (segmentler aynen kalır) ve öğe <see cref="DownloadState.Paused"/> olur;
    /// devam için çağıranın <see cref="Resume"/> çağırması gerekir. Motor değişmez: journal adresi + doğrulayıcıları yeni probe'unkilerle eşleşir.
    /// <para>Uyumsuzluk sonuçlarında (<see cref="ChangeUrlStatus.SizeMismatch"/>, <see cref="ChangeUrlStatus.NotResumable"/>,
    /// <see cref="ChangeUrlStatus.ValidatorMismatch"/>, <see cref="ChangeUrlStatus.ProbeFailed"/> vb.) kuyruk, journal ve .part'a hiç dokunulmaz.</para>
    /// <para>Devam edilecek ilerleme yoksa (henüz hedef seçilmedi, journal yok/bozuk ya da başka adrese ait) probe yapılmaz, yalnız adres değişir;
    /// sahibi olmayan journal'a dokunulmaz.</para>
    /// <para>Sır kuralı: öğenin özel başlıkları ve cookie'si yeni adrese yalnız aynı kökse (şema+host+port) taşınır; farklı kökte probe'da
    /// gönderilmez ve öğeden silinir (yalnız <c>Referer</c> başlığı ve proxy kimlik bilgisi kalır). <paramref name="credentials"/> içindeki cookie
    /// yalnız <see cref="ChangeUrlCredentials.Source"/> yeni adresle aynı kökteyse uygulanır; aksi halde yok sayılır.</para>
    /// <para>Yazım sırası: önce journal, sonra <c>queue.json</c>. İkisi arasında süreç ölürse açılışta journal yeni adreste, kuyruk eski adreste kalır
    /// (devam <c>ad (1)</c>'e kayabilir); kabul edilen küçük bir penceredir.</para>
    /// </summary>
    /// <param name="id">Öğe.</param>
    /// <param name="newUrl">Yeni adres (http/https, mutlak, kullanıcı bilgisi yok).</param>
    /// <param name="mode">Uyum modu.</param>
    /// <param name="credentials">Tarayıcıdan yakalanan yeni cookie/referer (isteğe bağlı); probe'da kullanılır, uygulanırsa öğeye yazılır.</param>
    /// <param name="cancellationToken">Probe'u iptal eder (<see cref="OperationCanceledException"/> fırlatır; hiçbir şey değişmez).</param>
    public async Task<ChangeUrlResult> ChangeUrlAsync(
        Guid id, Uri newUrl, ChangeUrlMode mode = ChangeUrlMode.ResumeIfCompatible,
        ChangeUrlCredentials? credentials = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newUrl);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (CheckUrl(newUrl) is { } urlError)
        {
            return new ChangeUrlResult(ChangeUrlStatus.InvalidUrl, Message: urlError);
        }

        cancellationToken.ThrowIfCancellationRequested();
        DownloadItem oldItem;
        SecretPayload? oldSecrets;
        ProxySettings proxy;
        string? userAgent;
        HttpVersionPreference httpVersion;
        bool keepHeaders;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            if (CheckChangeableLocked(e, newUrl, null, owned: false) is { } refused)
            {
                return refused;
            }

            e!.ChangingUrl = true; // bayrak kalkana kadar zamanlayıcı öğeyi başlatmaz (probe ile uygulama arası Resume/Retry yarışı)
            oldItem = e.Item;
            oldSecrets = e.Secrets;
            proxy = e.Proxy;
            userAgent = e.UserAgent;
            httpVersion = e.HttpVersion;
            keepHeaders = e.KeepHeadersOnRedirect;
        }

        try
        {
            return await ChangeUrlCoreAsync(
                id, newUrl, mode, credentials, oldItem, oldSecrets, proxy, userAgent, httpVersion, keepHeaders, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            var p = new Pending();
            lock (_lock)
            {
                if (Find(id) is { } e)
                {
                    e.ChangingUrl = false;
                    ScheduleLocked(p); // bayrak sırasında Queued yapılan öğe şimdi başlayabilir
                }
            }

            Complete(p);
        }
    }

    private async Task<ChangeUrlResult> ChangeUrlCoreAsync(
        Guid id, Uri newUrl, ChangeUrlMode mode, ChangeUrlCredentials? credentials, DownloadItem oldItem, SecretPayload? oldSecrets,
        ProxySettings proxy, string? userAgent, HttpVersionPreference httpVersion, bool keepHeaders, CancellationToken cancellationToken)
    {
        var oldUri = oldItem.Url;
        var finalPath = oldItem.FinalPath;
        var sameOrigin = CaptureOptions.IsSameOrigin(oldUri, newUrl);

        // Devam edilecek ilerleme: yalnız bu öğenin adresine ait, sağlam bir journal.
        DownloadMetadata? meta = null;
        if (finalPath is not null)
        {
            try
            {
                var (status, loaded) = ResumeJournal.TryLoad(finalPath);
                if (status == JournalLoadStatus.Ok && string.Equals(loaded!.Url, oldUri.AbsoluteUri, StringComparison.Ordinal))
                {
                    meta = loaded;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Devam bilgisi (journal) okunamadı.");
            }
        }

        if (meta is null)
        {
            return ApplyChange(id, oldItem, newUrl, ChangeKind.NoProgress, sameOrigin, credentials, null, null);
        }

        long? existingTotal = meta.TotalBytes;
        long? existingPersisted = meta.Segments.Sum(static s => s.PersistedOffset - s.Start);
        if (mode == ChangeUrlMode.Restart)
        {
            return ApplyChange(id, oldItem, newUrl, ChangeKind.Restart, sameOrigin, credentials, null, meta);
        }

        // Probe (kilit dışında) yeni adrese, sır kuralına göre kurulan başlık/cookie ile.
        var probeSecrets = BuildChangedSecrets(oldSecrets, sameOrigin, credentials, newUrl);
        DownloadPreview? preview = null;
        string? probeError = null;
        try
        {
            preview = await _engine.ProbeAsync(
                new DownloadRequest
                {
                    Uri = newUrl,
                    Headers = [.. probeSecrets.Headers.Select(static h => new KeyValuePair<string, string>(h.Name, h.Value))],
                    Cookie = probeSecrets.Cookie,
                    UserAgent = userAgent,
                    KeepHeadersOnRedirect = keepHeaders,
                    HttpVersion = httpVersion,
                    Connections = oldItem.Connections,
                    Proxy = proxy,
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            // İleti URL/sorgu/cookie içerebilir; yalnız hata kodu ve HTTP durumu bildirilir.
            probeError = ex is BoltFetchException b
                ? $"Yeni adres sınanamadı ({b.Code}{(b.StatusCode is { } sc ? $", HTTP {(int)sc}" : string.Empty)})."
                : "Yeni adrese bağlanılamadı.";
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Probe sırasında Resume/Retry/Remove/başka Add gelmiş olabilir: hata eşlemesinden ÖNCE yeniden denetle.
        lock (_lock)
        {
            if (CheckChangeableLocked(Find(id), newUrl, oldItem, owned: true) is { } changed)
            {
                return changed;
            }
        }

        if (probeError is not null || preview is null)
        {
            return new ChangeUrlResult(ChangeUrlStatus.ProbeFailed, ExistingTotalBytes: existingTotal, ExistingPersistedBytes: existingPersisted, Message: probeError);
        }

        if (EvaluateCompatibility(meta, preview) is { } incompatible
            && !(incompatible == ChangeUrlStatus.ValidatorMismatch && mode == ChangeUrlMode.ResumeIgnoringValidators))
        {
            return new ChangeUrlResult(incompatible, preview, existingTotal, existingPersisted, IncompatibleMessage(incompatible));
        }

        return ApplyChange(id, oldItem, newUrl, ChangeKind.Resume, sameOrigin, credentials, preview, meta, mode);
    }

    private static string IncompatibleMessage(ChangeUrlStatus status) => status switch
    {
        ChangeUrlStatus.SizeMismatch => "Yeni adresteki dosyanın boyutu farklı.",
        ChangeUrlStatus.NotResumable => "Yeni adres kaldığı yerden devamı desteklemiyor (Range/boyut/doğrulayıcı yok).",
        _ => "Sunucu dosyanın aynı olduğunu doğrulamıyor (ETag/Last-Modified farklı ya da karşılaştırılamıyor).",
    };

    /// <summary>Journal <paramref name="meta"/> ile yeni adresin probe'u uyumlu mu? Uyumluysa null (kural tablosu sırasıyla).</summary>
    internal static ChangeUrlStatus? EvaluateCompatibility(DownloadMetadata meta, DownloadPreview preview)
    {
        if (preview.TotalBytes != meta.TotalBytes)
        {
            return ChangeUrlStatus.SizeMismatch;
        }

        if (!preview.CanResume)
        {
            return ChangeUrlStatus.NotResumable;
        }

        var probe = preview.Probe;
        if (IsStrongETag(meta.ETag, meta.IsWeakETag) && IsStrongETag(probe.ETag, probe.IsWeakETag))
        {
            // İki tarafta da güçlü ETag varsa karar ETag'indir; farklıysa Last-Modified'a düşülmez (ayna sunucular aynı tarihi taşıyabilir).
            return string.Equals(meta.ETag, probe.ETag, StringComparison.Ordinal) ? null : ChangeUrlStatus.ValidatorMismatch;
        }

        if (meta.LastModified is { } a && probe.LastModified is { } b)
        {
            return a == b ? null : ChangeUrlStatus.ValidatorMismatch;
        }

        return ChangeUrlStatus.ValidatorMismatch;
    }

    private static bool IsStrongETag(string? etag, bool weak) =>
        !weak && !string.IsNullOrEmpty(etag) && !etag.StartsWith("W/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Kilit altında: öğe değiştirilebilir mi (Paused/Failed, çalışmıyor, beklenen eski adreste, çakışma yok). Değilse sonuç.</summary>
    private ChangeUrlResult? CheckChangeableLocked(Entry? e, Uri newUrl, DownloadItem? snapshot, bool owned)
    {
        if (e is null)
        {
            return new ChangeUrlResult(ChangeUrlStatus.NotFound);
        }

        if (e.Removing)
        {
            return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Öğe siliniyor.");
        }

        if (e.Item.Media != MediaKind.File)
        {
            return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Akış (HLS/DASH/YouTube) indirmelerinin adresi bu sürümde değiştirilemez.");
        }

        if (e.Item.State is not (DownloadState.Paused or DownloadState.Failed) || e.Run is not null
            || e.ChangingUrl != owned // başka bir değiştirme sürüyor (ya da bayrak bizden düşmüş)
            || (snapshot is not null
                && (e.Item.State != snapshot.State || e.Item.FinalPath != snapshot.FinalPath
                    || !string.Equals(e.Item.Url.AbsoluteUri, snapshot.Url.AbsoluteUri, StringComparison.Ordinal))))
        {
            return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Yalnız duraklatılmış ya da başarısız bir öğenin adresi değiştirilebilir.");
        }

        if (string.Equals(e.Item.Url.AbsoluteUri, newUrl.AbsoluteUri, StringComparison.Ordinal))
        {
            return new ChangeUrlResult(ChangeUrlStatus.SameUrl);
        }

        foreach (var other in _entries)
        {
            if (!ReferenceEquals(other, e)
                && other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled)
                && string.Equals(other.Item.Url.AbsoluteUri, newUrl.AbsoluteUri, StringComparison.Ordinal)
                && string.Equals(other.Item.TargetFolder, e.Item.TargetFolder, StringComparison.OrdinalIgnoreCase))
            {
                return new ChangeUrlResult(ChangeUrlStatus.Conflict, Message: "Aynı klasörde bu adresle başka bir indirme var.");
            }
        }

        return null;
    }

    /// <summary>Yeni adres için sırlar: özel başlık/cookie yalnız aynı kökte taşınır; <c>Referer</c> başlığı ve proxy kimlik bilgisi her zaman kalır.</summary>
    private static SecretPayload BuildChangedSecrets(SecretPayload? old, bool sameOrigin, ChangeUrlCredentials? credentials, Uri newUrl)
    {
        var headers = new List<SecretHeader>();
        foreach (var h in old?.Headers ?? [])
        {
            if (sameOrigin || string.Equals(h.Name, "Referer", StringComparison.OrdinalIgnoreCase))
            {
                headers.Add(new SecretHeader { Name = h.Name, Value = h.Value });
            }
        }

        var cookie = sameOrigin ? old?.Cookie : null;
        if (credentials is not null)
        {
            if (credentials.Referer is { IsAbsoluteUri: true } referer
                && (referer.Scheme == Uri.UriSchemeHttp || referer.Scheme == Uri.UriSchemeHttps))
            {
                headers.RemoveAll(static h => string.Equals(h.Name, "Referer", StringComparison.OrdinalIgnoreCase));
                headers.Add(new SecretHeader { Name = "Referer", Value = referer.AbsoluteUri });
            }

            // Yakalanan cookie başka siteye sızmasın: yalnız kaynağı yeni adresle aynı kökteyse (Source verilmeden asla).
            if (!string.IsNullOrEmpty(credentials.Cookie)
                && credentials.Source is { IsAbsoluteUri: true } source && CaptureOptions.IsSameOrigin(source, newUrl))
            {
                cookie = credentials.Cookie;
            }
        }

        return new SecretPayload { Headers = headers, Cookie = cookie, ProxyUser = old?.ProxyUser, ProxyPassword = old?.ProxyPassword };
    }

    private static bool SameSecrets(SecretPayload? a, SecretPayload b)
    {
        var headersA = a?.Headers ?? [];
        if (headersA.Count != b.Headers.Count || !string.Equals(a?.Cookie ?? string.Empty, b.Cookie ?? string.Empty, StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = 0; i < headersA.Count; i++)
        {
            if (headersA[i].Name != b.Headers[i].Name || headersA[i].Value != b.Headers[i].Value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Uygulama. Kilit sırası: journal kilidi (<see cref="ResumeJournal.Acquire"/>) → yönetici kilidi; denetimler/journal yazımı/öğe güncellemesi
    /// yönetici kilidi altında tek parça (arada Resume başlayamaz), journal kilidi olaylardan önce bırakılır, kuyruk dosyası kilit dışında yazılır.
    /// </summary>
    private ChangeUrlResult ApplyChange(
        Guid id, DownloadItem oldItem, Uri newUrl, ChangeKind kind, bool sameOrigin, ChangeUrlCredentials? credentials,
        DownloadPreview? preview, DownloadMetadata? meta, ChangeUrlMode mode = ChangeUrlMode.ResumeIfCompatible)
    {
        var oldUri = oldItem.Url;
        var finalPath = oldItem.FinalPath;
        ResumeJournal? journalLock = null;
        if (kind != ChangeKind.NoProgress)
        {
            try
            {
                journalLock = ResumeJournal.Acquire(finalPath!);
            }
            catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress)
            {
                return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Bu dosya şu anda başka bir indirme tarafından kullanılıyor.");
            }
        }

        var p = new Pending();
        ChangeUrlResult result;
        try
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(_disposing, this);
                var e = Find(id);
                if (CheckChangeableLocked(e, newUrl, oldItem, owned: true) is { } refused)
                {
                    return refused;
                }

                var item = e!.Item with
                {
                    Url = newUrl,
                    FinalUrl = null,
                    ForceRestart = false, // "Baştan indir" niyeti eski adrese aitti
                    RestartReason = RestartReason.None,
                    ErrorCode = null,
                    ErrorMessage = null,
                    HttpStatus = null,
                    FinishedAt = null,
                    GrantedConnections = null,
                    State = DownloadState.Paused,
                };

                long? total = null;
                long? persisted = null;
                try
                {
                    switch (kind)
                    {
                        case ChangeKind.NoProgress:
                            item = item with { TotalBytes = null, CanResume = null, ValidatorKind = null, PersistedBytes = 0 };
                            result = new ChangeUrlResult(ChangeUrlStatus.Applied);
                            break;

                        case ChangeKind.Resume:
                        {
                            // Sahiplik + uyum denetimi ve yeniden yazım TEK okuma üzerinden yapılır (Rewrite).
                            var pv = preview!;
                            var probe = pv.Probe;
                            ChangeUrlResult? refusal = null;
                            var (status, written) = ResumeJournal.Rewrite(
                                finalPath!,
                                m =>
                                {
                                    if (!string.Equals(m.Url, oldUri.AbsoluteUri, StringComparison.Ordinal))
                                    {
                                        refusal = new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Devam bilgisi (journal) bu arada başka bir adrese ait oldu.");
                                        return false;
                                    }

                                    if (EvaluateCompatibility(m, pv) is { } incompatible
                                        && !(incompatible == ChangeUrlStatus.ValidatorMismatch && mode == ChangeUrlMode.ResumeIgnoringValidators))
                                    {
                                        refusal = new ChangeUrlResult(incompatible, pv, m.TotalBytes, null, IncompatibleMessage(incompatible));
                                        return false;
                                    }

                                    total = m.TotalBytes;
                                    persisted = m.Segments.Sum(static s => s.PersistedOffset - s.Start);
                                    m.Url = newUrl.AbsoluteUri;
                                    m.FinalUrl = probe.FinalUri.AbsoluteUri;
                                    m.ETag = probe.ETag;
                                    m.IsWeakETag = probe.IsWeakETag;
                                    m.LastModified = probe.LastModified;
                                    m.Date = probe.Date;
                                    m.ValidatorKind = pv.ValidatorKind;
                                    return true;
                                },
                                _time);
                            if (status != JournalLoadStatus.Ok)
                            {
                                return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Devam bilgisi (journal) bu arada kayboldu ya da bozuldu; hiçbir şey değişmedi.");
                            }

                            if (!written)
                            {
                                return refusal ?? new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Devam bilgisi (journal) yazılamadı; hiçbir şey değişmedi.");
                            }

                            item = item with { TotalBytes = total, CanResume = true, ValidatorKind = pv.ValidatorKind };
                            result = new ChangeUrlResult(ChangeUrlStatus.Applied, pv, total, persisted);
                            break;
                        }

                        default:
                        {
                            var (status, current) = ResumeJournal.TryLoad(finalPath!);
                            if (status == JournalLoadStatus.Ok && !string.Equals(current!.Url, oldUri.AbsoluteUri, StringComparison.Ordinal))
                            {
                                return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Devam bilgisi (journal) bu arada değişti.");
                            }

                            ResumeJournal.DiscardFiles(finalPath!, includePart: true); // hataları yutar: silinip silinmediği aşağıda denetlenir
                            if (ExistingCandidates(finalPath!, completed: false).Count > 0)
                            {
                                return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Dosya silinemedi (kilitli olabilir); hiçbir şey değişmedi.");
                            }

                            item = item with
                            {
                                TotalBytes = null,
                                CanResume = null,
                                ValidatorKind = null,
                                PersistedBytes = 0,
                                RestartedFromScratch = true,
                            };
                            result = new ChangeUrlResult(
                                ChangeUrlStatus.AppliedRestart, null, meta?.TotalBytes, meta?.Segments.Sum(static s => s.PersistedOffset - s.Start));
                            break;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new ChangeUrlResult(ChangeUrlStatus.InvalidState, Message: "Devam bilgisi (journal) yazılamadı; hiçbir şey değişmedi.");
                }

                var newSecrets = BuildChangedSecrets(e.Secrets, sameOrigin, credentials, newUrl);
                if (!SameSecrets(e.Secrets, newSecrets))
                {
                    ApplySecrets(e, newSecrets);
                }

                SetItem(e, item, p);
                p.Write = false; // aşağıda senkron yazılır
                journalLock?.Dispose(); // olaylar/Resume'dan önce bırakılır (motorun Acquire'ı DownloadInProgress almasın)
                journalLock = null;
            }
        }
        finally
        {
            journalLock?.Dispose();
        }

        try
        {
            WriteQueueFile(); // senkron: yeni adres journal'dan sonra hemen kalıcı
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _lastPersistError, ex);
            RequestWrite();
        }

        Complete(p);
        return result;
    }
}
