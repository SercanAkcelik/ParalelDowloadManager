namespace BoltFetch.Engine;

/// <summary>
/// G2: süresi dolan imzalı URL'lerin yenilenmesi. Eşzamanlı birçok worker aynı anda 403/410 alsa da tek bir
/// re-probe çalışır; diğerleri sonucu bekler ve yeni URL'yi kullanır (nesil sayacı ile tekilleştirme).
/// </summary>
public sealed class UrlRefresher
{
    public readonly record struct UrlState(Uri Uri, bool HeadersKept, int Generation);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _stateLock = new();
    private readonly Func<CancellationToken, Task<ProbeResult>> _probe;
    private readonly long? _expectedTotal;
    private readonly string? _etag;
    private readonly DateTimeOffset? _lastModified;
    private readonly TimeSpan _probeTimeout;
    private UrlState _current;
    private int _probeCount;

    public UrlRefresher(
        ProbeResult baseline, Func<CancellationToken, Task<ProbeResult>> probe, TimeSpan? probeTimeout = null)
    {
        _probeTimeout = probeTimeout ?? Timeout.InfiniteTimeSpan;
        ArgumentNullException.ThrowIfNull(baseline);
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _expectedTotal = baseline.TotalBytes;
        _etag = baseline.ETag;
        _lastModified = baseline.LastModified;
        _current = new UrlState(baseline.FinalUri, baseline.FinalHeadersKept, 0);
    }

    public UrlState Current
    {
        get { lock (_stateLock) { return _current; } }
    }

    /// <summary>Gerçekten çalıştırılan probe sayısı.</summary>
    public int ProbeCount => Volatile.Read(ref _probeCount);

    /// <summary>
    /// <paramref name="observedGeneration"/> nesliyle 403/410 alan worker çağırır. Bu arada başka bir worker
    /// yenilemişse probe yapılmaz. Toplam boyut veya güçlü doğrulayıcı değişmişse <see cref="BoltFetchErrorCode.RemoteFileChanged"/>.
    /// </summary>
    public async Task RefreshAsync(int observedGeneration, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Current.Generation != observedGeneration)
            {
                return;
            }

            Interlocked.Increment(ref _probeCount);
            ProbeResult result;
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutCts.CancelAfter(_probeTimeout);
                try
                {
                    result = await _probe(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // Sunucu yanıt vermiyor: geçici hata sayılır (worker yeniden deneme sınırına tabi).
                    throw new TimeoutException($"Bağlantı yenileme probe'u {_probeTimeout.TotalSeconds:0.#} sn içinde yanıtlanmadı.");
                }
            }

            EnsureUnchanged(result);
            lock (_stateLock)
            {
                _current = new UrlState(result.FinalUri, result.FinalHeadersKept, _current.Generation + 1);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnsureUnchanged(ProbeResult result)
    {
        var changed = false;
        if (_expectedTotal is { } expected && result.TotalBytes is { } total && total != expected)
        {
            changed = true;
        }
        else if (_etag is not null)
        {
            // Baseline'da güçlü ETag vardı: ETag'siz ya da zayıf dönen re-probe doğrulanamaz → değişti say (RemoteFileChanged).
            changed = result.ETag is null || result.IsWeakETag || !string.Equals(_etag, result.ETag, StringComparison.Ordinal);
        }
        else if (_etag is null && _lastModified is { } lm && result.LastModified is { } newLm)
        {
            changed = lm != newLm;
        }

        if (changed)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.RemoteFileChanged,
                "Süresi dolan bağlantı yenilenirken uzak dosyanın değiştiği anlaşıldı (boyut/ETag/Last-Modified farklı).");
        }
    }
}
