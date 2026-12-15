using System.Net;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;

namespace BoltFetch.Engine;

/// <summary>Yönlendirmeleri manuel (RedirectPolicy ile) izleyen yanıt; Dispose yanıtı kapatır.</summary>
public sealed class RedirectedResponse(HttpResponseMessage response, Uri finalUri, bool headersKept = true) : IDisposable
{
    public HttpResponseMessage Response { get; } = response;

    public Uri FinalUri { get; } = finalUri;

    /// <summary>Nihai istekte kullanıcı başlıkları/cookie hâlâ gönderiliyor muydu (zincirde düşmediyse true).</summary>
    public bool HeadersKept { get; } = headersKept;

    public void Dispose() => Response.Dispose();
}

/// <summary>Teşhis kaydı için bir gönderimin bağlamı (evre: probe/reprobe/segment).</summary>
internal sealed record TraceRequestInfo(string Phase, int Worker, int Segment, int Attempt);

/// <summary>Sunucu yeteneklerini ve dosya bilgisini keşfeder: önce HEAD, olmazsa <c>Range: bytes=0-0</c> GET.</summary>
public sealed class HttpProbe(HttpMessageInvoker client)
{
    private int _ids;
    private int _sends;

    /// <summary>İsteğe bağlı teşhis kaydı; her gönderim (yönlendirme adımları dahil) <c>request</c> olarak yazılır.</summary>
    public IDownloadTrace? Trace { get; init; }

    /// <summary>Doluysa her gerçek HTTP gönderimi (HEAD ve GET ayrı ayrı) kapıdan geçer ve 429 kapıyı kapatır.</summary>
    internal RequestGate? Gate { get; init; }

    /// <summary>
    /// Yeniden denemeler arasında taşınan probe ilerlemesi: HEAD zaten yanıtlandıysa (başarılı önceki adım) tekrarlanmaz,
    /// yalnız GET adımı yinelenir.
    /// </summary>
    internal sealed class ProbeProgress
    {
        public bool HeadAnswered { get; set; }

        public ProbeResult? HeadResult { get; set; }

        /// <summary>
        /// Deneme zaman aşımını BAŞLATIR (motor verir). Her istek, kapı beklemesi (Retry-After kapanışı ve aralıklı bilet) bittikten
        /// sonra, gönderilmeden hemen önce çağırır; böylece kapı beklemesi (HEAD→GET geçişindeki ikinci istek dahil) bütçeyi yemez.
        /// </summary>
        public Action? ArmTimeout { get; set; }

        /// <summary>Çalışan deneme zaman aşımını DURDURUR (her istekte kapı beklemesinden önce; ardından <see cref="ArmTimeout"/> yeniden kurar).</summary>
        public Action? DisarmTimeout { get; set; }
    }

    /// <summary>Retry-After tarih biçimi için saat kaynağı.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>İndirme genelinde artan HTTP istek kimliği (yalnız kayıt açıkken çağrılır).</summary>
    internal int NextRequestId() => Interlocked.Increment(ref _ids);

    internal int IssuedIds => Volatile.Read(ref _ids);

    /// <summary>Kayıt açıkken yapılan gerçek HTTP gönderimi sayısı (yönlendirme adımları dahil).</summary>
    internal int SendCount => Volatile.Read(ref _sends);

    private TraceRequestInfo? Info(string phase) => Trace is null ? null : new TraceRequestInfo(phase, -1, -1, NextRequestId());

    public Task<ProbeResult> ProbeAsync(DownloadRequest request, CancellationToken cancellationToken = default, string phase = "probe") =>
        ProbeAsync(request, cancellationToken, phase, progress: null);

    internal async Task<ProbeResult> ProbeAsync(DownloadRequest request, CancellationToken cancellationToken, string phase, ProbeProgress? progress)
    {
        ArgumentNullException.ThrowIfNull(request);
        progress ??= new ProbeProgress();

        if (!progress.HeadAnswered)
        {
            try
            {
                using var head = await SendGatedAsync(request, HttpMethod.Head, null, cancellationToken, phase, progress).ConfigureAwait(false);
                ThrowIfThrottled(head.Response);
                progress.HeadAnswered = true;
                if (head.Response.IsSuccessStatusCode)
                {
                    progress.HeadResult = BuildResult(head, request);
                    // Accept-Ranges açıkça bildirildiyse (bytes/none) ek istek gerekmez.
                    if (head.Response.Headers.AcceptRanges.Count > 0 && progress.HeadResult.TotalBytes is not null)
                    {
                        var done = progress.HeadResult;
                        progress.HeadAnswered = false;
                        progress.HeadResult = null;
                        return done;
                    }
                }
            }
            catch (HttpRequestException)
            {
                // HEAD başarısız: GET ile dene.
            }
        }

        var headResult = progress.HeadResult;

        try
        {
            var result = await ProbeWithRangeGetAsync(request, cancellationToken, phase, progress).ConfigureAwait(false);
            progress.HeadAnswered = false; // başarı: bir sonraki probe baştan başlasın
            progress.HeadResult = null;
            return result;
        }
        catch (HttpRequestException) when (headResult is not null)
        {
            progress.HeadAnswered = false;
            progress.HeadResult = null;
            return headResult;
        }
        catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.HttpStatus && headResult is not null && !IsThrottleStatus(ex.StatusCode))
        {
            progress.HeadAnswered = false;
            progress.HeadResult = null;
            return headResult;
        }
    }

    private async Task<ProbeResult> ProbeWithRangeGetAsync(DownloadRequest request, CancellationToken ct, string phase, ProbeProgress progress)
    {
        using var get = await SendGatedAsync(request, HttpMethod.Get, (0, 0), ct, phase, progress).ConfigureAwait(false);
        var response = get.Response;

        // 416: boş dosya (Content-Range: bytes */0). Toplamı oradan al.
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            return BuildResult(get, request);
        }

        ThrowIfThrottled(response);
        if (!response.IsSuccessStatusCode)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.HttpStatus,
                $"Sunucu {(int)response.StatusCode} {response.ReasonPhrase} döndü.",
                response.StatusCode);
        }

        // Gövde okunmaz; using bitince yanıt (ve 200 dönmüşse tam gövde akışı) hemen kapanır.
        return BuildResult(get, request);
    }

    /// <summary>Kapıdan (aralıklı kipteyse) sırasını bekleyerek tek bir probe isteği gönderir; 429 kapıyı kapatır. Bilet yanıt başlığında bırakılır.</summary>
    private async Task<RedirectedResponse> SendGatedAsync(
        DownloadRequest request, HttpMethod method, (long From, long ToInclusive)? range, CancellationToken ct, string phase,
        ProbeProgress? progress = null)
    {
        // Retry-After kapanışı zaman aşımı sayılmadan beklenir; zaman aşımı ancak istek gönderilmeden hemen önce (bilet alındıktan sonra) başlar.
        // Önceki isteğin (ör. HEAD) kurduğu zamanlayıcı da bekleme boyunca durdurulur; bekleme sonrası ArmTimeout yeniden kurar.
        progress?.DisarmTimeout?.Invoke();
        while (Gate is not null && Gate.ClosedRemaining is { Ticks: > 0 } closed)
        {
            await Task.Delay(closed, Time, ct).ConfigureAwait(false);
        }

        using var ticket = Gate is null ? null : await Gate.AcquireAsync(ct).ConfigureAwait(false);
        progress?.ArmTimeout?.Invoke();
        var response = await SendFollowingRedirectsAsync(
            request, method, range, request.Uri, keepHeaders: true, ct, null, Info(phase)).ConfigureAwait(false);
        if (Gate is not null && response.Response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retryAfter = RetryAfterHeader.Parse(response.Response, Time);
            Gate.OnRateLimited(retryAfter ?? TimeSpan.Zero, retryAfter, response.Response.RequestMessage?.RequestUri ?? request.Uri);
        }

        return response;
    }

    internal static bool IsThrottleStatus(HttpStatusCode? status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;

    /// <summary>
    /// 429/503: sunucu şu an istek kabul etmiyor. HEAD'den sonra ek GET denenmez (hız sınırlı sunucuda her deneme iki istek olurdu);
    /// Retry-After taşıyan hata fırlatılır ve çağıran bekleyip yeniden dener.
    /// </summary>
    private void ThrowIfThrottled(HttpResponseMessage response)
    {
        if (!IsThrottleStatus(response.StatusCode))
        {
            return;
        }

        throw new BoltFetchException(
            BoltFetchErrorCode.HttpStatus,
            $"Sunucu {(int)response.StatusCode} {response.ReasonPhrase} döndü.",
            response.StatusCode)
        {
            RetryAfter = RetryAfterHeader.Parse(response, Time),
        };
    }

    private static ProbeResult BuildResult(RedirectedResponse redirected, DownloadRequest request)
    {
        var response = redirected.Response;
        var content = response.Content.Headers;
        var status = response.StatusCode;

        long? total = null;
        var supportsRanges = false;

        if (response.Content.Headers.NonValidated.TryGetValues("Content-Range", out var crValues))
        {
            var cr = crValues.ToString();
            if (status == HttpStatusCode.PartialContent)
            {
                supportsRanges = true;
                if (RangeResponseValidator.TryParseContentRange(cr, out _, out _, out var t))
                {
                    total = t;
                }
            }
            else if (status == HttpStatusCode.RequestedRangeNotSatisfiable
                && cr.AsSpan().Trim().StartsWith("bytes */", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(cr.AsSpan().Trim()["bytes */".Length..], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var t416))
            {
                total = t416;
            }
        }

        if (total is null && status != HttpStatusCode.PartialContent)
        {
            total = content.ContentLength;
        }

        foreach (var value in response.Headers.AcceptRanges)
        {
            if (value.Equals("bytes", StringComparison.OrdinalIgnoreCase))
            {
                supportsRanges = true;
            }
        }

        string? etag = null;
        var weak = false;
        if (response.Headers.NonValidated.TryGetValues("ETag", out var etagValues))
        {
            var raw = etagValues.ToString().Trim();
            if (raw.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
            {
                weak = true;
            }
            else if (raw.Length > 0)
            {
                etag = raw;
            }
        }

        string? disposition = null;
        if (content.NonValidated.TryGetValues("Content-Disposition", out var cd))
        {
            disposition = cd.ToString();
        }

        var encoding = content.ContentEncoding.Count > 0 ? string.Join(", ", content.ContentEncoding) : null;

        return new ProbeResult(
            redirected.FinalUri,
            total,
            supportsRanges,
            etag,
            weak,
            content.LastModified,
            response.Headers.Date,
            FilenameSanitizer.Resolve(disposition, uri: redirected.FinalUri, originalUri: request.Uri),
            encoding,
            response.Version,
            redirected.HeadersKept,
            content.ContentType?.MediaType);
    }

    /// <summary>
    /// İsteği yönlendirmeleri manuel izleyerek gönderir (G1). Başlık/cookie politikası her adımda uygulanır
    /// ve bir kez düşünce sonraki adımlarda geri gelmez. Başarısız durumlar çağırana bırakılır
    /// (yalnız yönlendirme hataları fırlatılır). Range başlığı kullanıcı başlığı sayılmaz, her adımda korunur.
    /// </summary>
    public Task<RedirectedResponse> SendFollowingRedirectsAsync(
        DownloadRequest request, HttpMethod method, (long From, long ToInclusive)? range, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendFollowingRedirectsAsync(request, method, range, request.Uri, keepHeaders: true, cancellationToken);
    }

    /// <summary>
    /// Önceden çözülmüş nihai URL'den (probe'un <see cref="ProbeResult.FinalUri"/> değeri) başlar. <paramref name="keepHeaders"/>
    /// probe zincirinde başlıkların korunup korunmadığını taşır (<see cref="ProbeResult.FinalHeadersKept"/>);
    /// böylece cross-host sonrası düşen başlıklar worker isteklerinde geri gelmez (G1).
    /// <paramref name="ifRange"/> doluysa ve <paramref name="range"/> verilmişse If-Range başlığı eklenir (G3).
    /// </summary>
    public Task<RedirectedResponse> SendFollowingRedirectsAsync(
        DownloadRequest request, HttpMethod method, (long From, long ToInclusive)? range,
        Uri startUri, bool keepHeaders, CancellationToken cancellationToken, string? ifRange = null) =>
        SendFollowingRedirectsAsync(request, method, range, startUri, keepHeaders, cancellationToken, ifRange, traceInfo: null);

    internal async Task<RedirectedResponse> SendFollowingRedirectsAsync(
        DownloadRequest request, HttpMethod method, (long From, long ToInclusive)? range,
        Uri startUri, bool keepHeaders, CancellationToken cancellationToken, string? ifRange, TraceRequestInfo? traceInfo,
        AttemptState? attempt = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(startUri);
        var current = startUri;
        var followed = 0;
        var userAgent = UserAgentPolicy.Resolve(request);

        while (true)
        {
            using var message = new HttpRequestMessage(method, current);
            ConnectionFactory.ApplyVersion(message, request.HttpVersion);

            // User-Agent hassas sayılmaz: her yönlendirme adımında gönderilir, kullanıcı başlıklarından ayrı ele alınır (G1).
            message.Headers.TryAddWithoutValidation(UserAgentPolicy.HeaderName, userAgent);
            if (keepHeaders)
            {
                foreach (var (name, value) in request.Headers)
                {
                    if (UserAgentPolicy.IsUserAgent(name))
                    {
                        continue; // zaten userAgent içinde
                    }

                    message.Headers.TryAddWithoutValidation(name, value);
                }

                if (!string.IsNullOrEmpty(request.Cookie))
                {
                    message.Headers.TryAddWithoutValidation("Cookie", request.Cookie);
                }
            }

            if (range is { } r)
            {
                message.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(r.From, r.ToInclusive);
                if (ifRange is not null)
                {
                    // Range gibi her yönlendirme adımında korunur (G3); yalnız Range'li isteklerde anlamlıdır.
                    message.Headers.TryAddWithoutValidation("If-Range", ifRange);
                }
            }

            var tr = Trace;
            var info = tr is null ? null : traceInfo ?? new TraceRequestInfo("other", -1, -1, NextRequestId());
            if (tr is not null)
            {
                Interlocked.Increment(ref _sends);
                tr.Write(
                    "request", info!.Worker, info.Segment, info.Attempt,
                    ("phase", info.Phase), ("method", method.Method), ("range_start", range?.From), ("range_end", range?.ToInclusive),
                    ("hop", followed), ("url", TraceSanitizer.Url(current)));
            }

            if (attempt is not null)
            {
                attempt.RequestUri = current;
            }

            var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
            tr?.Write("response", info!.Worker, info.Segment, info.Attempt, ("phase", info.Phase), ("hop", followed), ("status", (int)response.StatusCode));
            if (!RedirectPolicy.IsRedirect(response.StatusCode))
            {
                return new RedirectedResponse(response, current, keepHeaders);
            }

            try
            {
                RedirectPolicy.EnsureWithinLimit(followed, request.MaxRedirects);
                response.Headers.NonValidated.TryGetValues("Location", out var location);
                var next = RedirectPolicy.ResolveLocation(current, location.ToString());
                keepHeaders &= RedirectPolicy.ShouldKeepHeaders(current, next, request.KeepHeadersOnRedirect);
                method = RedirectPolicy.NextMethod(response.StatusCode, method);
                current = next;
                followed++;
            }
            finally
            {
                response.Dispose();
            }
        }
    }
}
