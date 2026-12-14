using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.IO.Compression;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BoltFetch.Tests.TestServer;

/// <summary>
/// Testler için Kestrel tabanlı sahte indirme sunucusu. Her test kendi örneğini (ve rastgele portunu) oluşturur.
/// Uç noktalar: /file (ana içerik veya redirect başlangıcı), /redirect/{token}/{k}, /signed/{token}.
/// </summary>
public sealed class MockDownloadServer : IAsyncDisposable
{
    private delegate void FillDelegate(long offset, Span<byte> destination);

    private sealed record Entity(long Length, FillDelegate Fill, bool IsGzip);

    private enum RangeKind { None, Satisfiable, Unsatisfiable }

    private sealed class RequestLog
    {
        private readonly List<RecordedRequest> _items = [];
        private readonly Lock _gate = new();

        public void Add(HttpRequest request)
        {
            var headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in request.Headers)
            {
                headers[header.Key] = header.Value.ToArray()!;
            }

            var recorded = new RecordedRequest(
                request.Method,
                request.Path + request.QueryString.Value,
                headers)
            {
                Protocol = request.Protocol,
                ConnectionId = request.HttpContext.Connection.Id,
            };

            lock (_gate)
            {
                _items.Add(recorded);
            }
        }

        public IReadOnlyList<RecordedRequest> Snapshot()
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    private readonly WebApplication _primary;
    private readonly WebApplication? _secondary;
    private readonly RequestLog _primaryLog = new();
    private readonly RequestLog _secondaryLog = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int[]> _tokens = new();
    private readonly Lazy<byte[]> _gzipBytes;

    private int _contentRequests;
    private int _tokenCounter;
    private int _drops;
    private int _stalls;
    private int _fileRequests;
    private int _preHeaderAborts;

    private MockDownloadServer(
        MockServerOptions options,
        WebApplication primary,
        WebApplication? secondary,
        Uri baseUri,
        Uri? secondaryBaseUri)
    {
        Options = options;
        _primary = primary;
        _secondary = secondary;
        BaseUri = baseUri;
        SecondaryBaseUri = secondaryBaseUri;
        _gzipBytes = new Lazy<byte[]>(CreateGzip);
        ExpectedSha256 = DeterministicContent.Sha256(options.Seed, options.Size);
    }

    public MockServerOptions Options { get; }

    /// <summary>Birincil dinleyicinin gerçek adresi (ör. http://127.0.0.1:54321/).</summary>
    public Uri BaseUri { get; }

    /// <summary>CrossHost açıksa ikinci dinleyicinin adresi, değilse null.</summary>
    public Uri? SecondaryBaseUri { get; }

    /// <summary>İçerik URL'si (/file).</summary>
    public Uri FileUri => new(BaseUri, "/file");

    /// <summary>Başlangıçtaki (değişmemiş) içeriğin SHA-256 değeri.</summary>
    public byte[] ExpectedSha256 { get; }

    public string ExpectedSha256Hex => Convert.ToHexString(ExpectedSha256).ToLowerInvariant();

    /// <summary>Birincil sunucunun aldığı istekler (thread-safe anlık görüntü).</summary>
    public IReadOnlyList<RecordedRequest> Requests => _primaryLog.Snapshot();

    /// <summary>İkinci sunucunun aldığı istekler.</summary>
    public IReadOnlyList<RecordedRequest> SecondaryRequests => _secondaryLog.Snapshot();

    /// <summary>Verilen token sayısı.</summary>
    public int TokensIssued => Volatile.Read(ref _tokenCounter);

    /// <summary>Aynı anda fiilen sunulan (429'lanmayan, askıya alınmayan) GET'lerin görülen en yüksek sayısı.</summary>
    public int PeakConcurrentServed => Volatile.Read(ref _peakServing);

    /// <summary>Şu anda fiilen sunulan içerik GET sayısı.</summary>
    public int CurrentConcurrentServed => Volatile.Read(ref _serving);

    /// <summary>Gzip senaryosunda sunulan sıkıştırılmış baytlar.</summary>
    public byte[] GzipBytes => _gzipBytes.Value;

    /// <summary>Başlangıç içeriğinden [offset, offset+count) baytlarını üretir (assert için).</summary>
    public byte[] GetExpectedBytes(long offset, int count)
    {
        var data = new byte[count];
        DeterministicContent.Fill(Options.Seed, offset, data);
        return data;
    }

    public static async Task<MockDownloadServer> StartAsync(MockServerOptions? options = null)
    {
        options ??= new MockServerOptions();

        if ((options.CrossHost || options.TokenValidRequests is not null) && options.RedirectStatusCode is null)
        {
            throw new ArgumentException("CrossHost/TokenValidRequests için RedirectStatusCode gerekir.", nameof(options));
        }

        MockDownloadServer? server = null;
        WebApplication? secondary = null;
        Uri? secondaryUri = null;

        var primary = Build(options, ctx => server!.HandleAsync(ctx, server._primaryLog));
        try
        {
            await primary.StartAsync();
            var baseUri = GetAddress(primary);

            if (options.CrossHost)
            {
                secondary = Build(options, ctx => server!.HandleAsync(ctx, server._secondaryLog));
                await secondary.StartAsync();
                secondaryUri = GetAddress(secondary);
            }

            server = new MockDownloadServer(options, primary, secondary, baseUri, secondaryUri);
            return server;
        }
        catch
        {
            await primary.DisposeAsync();
            if (secondary is not null)
            {
                await secondary.DisposeAsync();
            }

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _primary.DisposeAsync();
        if (_secondary is not null)
        {
            await _secondary.DisposeAsync();
        }
    }

    private static WebApplication Build(MockServerOptions options, RequestDelegate handler)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        if (options.Http2)
        {
            var certificate = CreateSelfSignedCertificate();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                if (options.MaxConcurrentStreams is { } streams)
                {
                    kestrel.Limits.Http2.MaxStreamsPerConnection = streams;
                }

                kestrel.Listen(IPAddress.Loopback, 0, listen =>
                {
                    listen.Protocols = HttpProtocols.Http1AndHttp2; // TLS + ALPN
                    listen.UseHttps(certificate);
                });
            });
        }
        else
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        }

        var app = builder.Build();
        // Sunucu örneği StartAsync'ten sonra atanır; ilk istekten önce hazırdır.
        app.Run(handler);
        return app;
    }

    /// <summary>Test için bellekte üretilen self-signed sertifika (dosyaya yazılmaz). Windows SChannel için PFX'ten yeniden yüklenir.</summary>
    private static X509Certificate2 CreateSelfSignedCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
    }

    private static Uri GetAddress(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new Uri(address.TrimEnd('/') + "/");
    }

    private async Task HandleAsync(HttpContext ctx, RequestLog log)
    {
        log.Add(ctx.Request);

        if (Options.RequireUserAgent && !ctx.Request.Headers.ContainsKey("User-Agent"))
        {
            ctx.Abort();
            return;
        }

        var path = ctx.Request.Path.Value ?? "/";
        var response = ctx.Response;
        if (ctx.Request.Method is "HEAD" or "GET"
            && Options.RequiredAuthorization is { Length: > 0 } authorization
            && !string.Equals(ctx.Request.Headers.Authorization.ToString(), authorization, StringComparison.Ordinal))
        {
            response.StatusCode = StatusCodes.Status401Unauthorized;
            response.Headers.WWWAuthenticate = "Basic realm=\"mock\"";
            return;
        }

        if (path == "/file")
        {
            if (Options.AbortRangeRequestsBeforeHeaders is { } abortPre
                && ctx.Request.Method == "GET"
                && ctx.Request.Headers.TryGetValue("Range", out var rangeHeader)
                && rangeHeader.ToString() != "bytes=0-0"
                && Interlocked.Increment(ref _preHeaderAborts) <= abortPre)
            {
                await AbortBeforeHeadersAsync(ctx, Options.RangeAbortDelay);
                return;
            }

            if (Options.HangFileRequestsAfter is { } hangAfter
                && Interlocked.Increment(ref _fileRequests) > hangAfter)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ctx.RequestAborted); // başlık göndermeden asılı kal
                }
                catch (OperationCanceledException)
                {
                }

                return;
            }

            if (Options.RedirectStatusCode is null)
            {
                await ServeEntityAsync(ctx);
                return;
            }

            var token = "tok" + Interlocked.Increment(ref _tokenCounter).ToString(CultureInfo.InvariantCulture);
            _tokens[token] = [0];
            Redirect(response, Options.RedirectHops >= 2
                ? new Uri(BaseUri, $"/redirect/{token}/{Options.RedirectHops - 2}")
                : FinalUri(token));
            return;
        }

        if (path.StartsWith("/redirect/", StringComparison.Ordinal))
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 3 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var k))
            {
                Redirect(response, k > 0
                    ? new Uri(BaseUri, $"/redirect/{parts[1]}/{k - 1}")
                    : FinalUri(parts[1]));
                return;
            }
        }
        else if (path.StartsWith("/signed/", StringComparison.Ordinal))
        {
            var token = path.Split('/')[2];
            if (!_tokens.TryGetValue(token, out var counter))
            {
                response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var used = Interlocked.Increment(ref counter[0]);
            if (Options.TokenValidRequests is { } valid && used > valid)
            {
                response.StatusCode = Options.ExpiredStatusCode;
                await response.WriteAsync("expired");
                return;
            }

            await ServeEntityAsync(ctx);
            return;
        }

        response.StatusCode = StatusCodes.Status404NotFound;
    }

    private Uri FinalUri(string token) =>
        new(SecondaryBaseUri ?? BaseUri, Options.RedirectFileName is { } fileName
            ? $"/signed/{token}/{Uri.EscapeDataString(fileName)}"
            : $"/signed/{token}");

    private void Redirect(HttpResponse response, Uri target)
    {
        response.StatusCode = Options.RedirectStatusCode!.Value;
        response.Headers.Location = target.AbsoluteUri;
        response.ContentLength = 0;
    }

    private Entity ResolveEntity(int requestNumber)
    {
        if (Options.Gzip)
        {
            var gz = GzipBytes;
            return new Entity(gz.Length, (offset, dest) => gz.AsSpan((int)offset, dest.Length).CopyTo(dest), true);
        }

        var size = Options.SizeChangesAfterRequests is { } after && requestNumber > after
            ? Options.ChangedSize
            : Options.Size;
        var seed = Options.Seed;
        return new Entity(size, (offset, dest) => DeterministicContent.Fill(seed, offset, dest), false);
    }

    private byte[] CreateGzip()
    {
        using var output = new MemoryStream();
        using (var gz = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var buffer = new byte[64 * 1024];
            for (long offset = 0; offset < Options.Size; offset += buffer.Length)
            {
                var count = (int)Math.Min(buffer.Length, Options.Size - offset);
                DeterministicContent.Fill(Options.Seed, offset, buffer.AsSpan(0, count));
                gz.Write(buffer, 0, count);
            }
        }

        return output.ToArray();
    }

    private int _bodyCount;
    private int _serving;
    private int _peakServing;
    private int _concurrentGets;
    private int _getRequests;
    private int _tooManySent;
    private int _headsSeen;
    private int _probeGets;
    private readonly Lock _intervalGate = new();
    private long _lastAcceptedTimestamp;
    private readonly List<TimeSpan> _getArrivals = [];
    private readonly List<TimeSpan> _rateLimitedAt = [];
    private readonly long _startTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();

    /// <summary>Sunucunun başlangıcından beri içerik GET'lerinin geliş zamanları (429 alanlar dahil).</summary>
    public IReadOnlyList<TimeSpan> GetArrivals
    {
        get { lock (_intervalGate) { return [.. _getArrivals]; } }
    }

    /// <summary>429 gönderilen isteklerin (GET ve HEAD) zamanları.</summary>
    public IReadOnlyList<TimeSpan> RateLimitedAt
    {
        get { lock (_intervalGate) { return [.. _rateLimitedAt]; } }
    }

    private async Task ServeEntityAsync(HttpContext ctx)
    {
        var isGet = HttpMethods.IsGet(ctx.Request.Method);
        var concurrent = isGet ? Interlocked.Increment(ref _concurrentGets) : 0;
        try
        {
            var headLimited = HttpMethods.IsHead(ctx.Request.Method) && Interlocked.Increment(ref _headsSeen) <= Options.HeadRateLimitCount;
            if (headLimited)
            {
                lock (_intervalGate)
                {
                    _rateLimitedAt.Add(System.Diagnostics.Stopwatch.GetElapsedTime(_startTimestamp));
                }
            }

            var probeGetLimited = isGet && ctx.Request.Headers.Range == "bytes=0-0"
                && Interlocked.Increment(ref _probeGets) <= Options.ProbeGetRateLimitCount;
            if (probeGetLimited)
            {
                lock (_intervalGate)
                {
                    _rateLimitedAt.Add(System.Diagnostics.Stopwatch.GetElapsedTime(_startTimestamp));
                }
            }

            if (headLimited || probeGetLimited || (isGet && ShouldRateLimit(concurrent)))
            {
                if (Options.RateLimitResponseDelay > TimeSpan.Zero)
                {
                    ctx.Response.OnStarting(() => Task.Delay(Options.RateLimitResponseDelay, ctx.RequestAborted));
                }

                ctx.Response.StatusCode = 429;
                if (Options.RetryAfter is { } retryAfter)
                {
                    ctx.Response.Headers["Retry-After"] = retryAfter;
                }

                ctx.Response.ContentLength = 0;
                return;
            }

            if (!isGet)
            {
                await ServeEntityCoreAsync(ctx);
                return;
            }

            if (Options.ContentGetHeadersGate is { } headersGate && ctx.Request.Headers.Range != "bytes=0-0")
            {
                await headersGate.WaitAsync(ctx.RequestAborted);
            }

            var serving = Interlocked.Increment(ref _serving);
            try
            {
                if (Options.AbortRequestsAboveConcurrency is { } max && serving > max)
                {
                    Interlocked.Decrement(ref _serving);
                    serving = -1;
                    await AbortBeforeHeadersAsync(ctx, Options.ConcurrentAbortDelay);
                    return;
                }

                if (Options.HoldRequestsAboveConcurrency is { } hold && serving > hold)
                {
                    // Sunulmuyor: sayaçtan hemen düş (askıdakiler sonraki istekleri de askıya almasın), başlık göndermeden bekle.
                    Interlocked.Decrement(ref _serving);
                    serving = -1;
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ctx.RequestAborted);
                    }
                    catch (OperationCanceledException)
                    {
                    }

                    return;
                }

                int peak;
                while (serving > (peak = Volatile.Read(ref _peakServing))
                    && Interlocked.CompareExchange(ref _peakServing, serving, peak) != peak)
                {
                }

                await ServeEntityCoreAsync(ctx);
            }
            finally
            {
                if (serving >= 0)
                {
                    Interlocked.Decrement(ref _serving);
                }
            }
        }
        finally
        {
            if (isGet)
            {
                Interlocked.Decrement(ref _concurrentGets);
            }
        }
    }

    private static async Task AbortBeforeHeadersAsync(HttpContext ctx, TimeSpan delay)
    {
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, ctx.RequestAborted);
        }

        ctx.Abort();
    }

    private bool ShouldRateLimit(int concurrent)
    {
        var number = Interlocked.Increment(ref _getRequests);
        var limited = (Options.MaxConcurrentRequests is { } max && concurrent > max)
            || (Options.TooManyRequestsAfter is { } after && number > after);
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_intervalGate)
        {
            _getArrivals.Add(System.Diagnostics.Stopwatch.GetElapsedTime(_startTimestamp, now));
            if (!limited && Options.MinRequestInterval is { } interval)
            {
                if (_lastAcceptedTimestamp != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_lastAcceptedTimestamp, now) < interval)
                {
                    limited = true;
                }
                else
                {
                    _lastAcceptedTimestamp = now;
                }
            }
        }

        var send = limited && Interlocked.Increment(ref _tooManySent) <= Options.TooManyRequestsCount;
        if (send)
        {
            lock (_intervalGate)
            {
                _rateLimitedAt.Add(System.Diagnostics.Stopwatch.GetElapsedTime(_startTimestamp, now));
            }
        }

        return send;
    }

    private async Task ServeEntityCoreAsync(HttpContext ctx)
    {
        var requestNumber = Interlocked.Increment(ref _contentRequests);
        var entity = ResolveEntity(requestNumber);
        var request = ctx.Request;
        var response = ctx.Response;
        var isHead = HttpMethods.IsHead(request.Method);

        if (isHead && Options.HeadStatusCode is { } headStatus)
        {
            response.StatusCode = headStatus;
            response.ContentLength = 0;
            return;
        }

        if (Options.AcceptRanges && !Options.HideAcceptRangesHeader)
        {
            response.Headers.AcceptRanges = "bytes";
        }

        if (Options.ETag is not null)
        {
            response.Headers.ETag = (Options.WeakETag ? "W/" : string.Empty) + Options.ETag;
        }

        if (Options.LastModified is { } lastModified)
        {
            response.Headers.LastModified = lastModified.UtcDateTime.ToString("R", CultureInfo.InvariantCulture);
            if (Options.DateMinusLastModified is { } gap)
            {
                response.Headers.Date = (lastModified + gap).UtcDateTime.ToString("R", CultureInfo.InvariantCulture);
            }
        }

        if (entity.IsGzip)
        {
            response.Headers.ContentEncoding = "gzip";
        }

        response.ContentType = "application/octet-stream";
        if (Options.ContentDisposition is { } disposition)
        {
            response.Headers.ContentDisposition = disposition;
        }

        long start = 0;
        long end = entity.Length - 1;
        var status = StatusCodes.Status200OK;

        if (!isHead && Options.AcceptRanges && !Options.IgnoreRange
            && request.Headers.TryGetValue("Range", out var rangeHeader)
            && IfRangeMatches(request))
        {
            switch (ParseRange(rangeHeader.ToString(), entity.Length, out var a, out var b))
            {
                case RangeKind.Unsatisfiable:
                    response.StatusCode = StatusCodes.Status416RangeNotSatisfiable;
                    response.Headers.ContentRange = $"bytes */{entity.Length}";
                    response.ContentLength = 0;
                    return;
                case RangeKind.Satisfiable:
                    start = a;
                    end = b;
                    status = StatusCodes.Status206PartialContent;
                    response.Headers.ContentRange = $"bytes {a}-{b}/{entity.Length}";
                    break;
            }
        }

        var length = end - start + 1;
        response.StatusCode = status;
        if (!(Options.OmitContentLength && status == StatusCodes.Status200OK))
        {
            response.ContentLength = length;
        }

        if (isHead || length <= 0)
        {
            return;
        }

        await WriteBodyAsync(ctx, entity, start, length);
    }

    private async Task WriteBodyAsync(HttpContext ctx, Entity entity, long start, long length)
    {
        var response = ctx.Response;
        var token = ctx.RequestAborted;

        var limit = length;
        var willDrop = false;
        if (Options.DropAfterBytes is { } dropAfter && dropAfter < length)
        {
            var dropNumber = Interlocked.Increment(ref _drops);
            if (Options.MaxDrops is not { } max || dropNumber <= max)
            {
                limit = dropAfter;
                willDrop = true;
            }
        }

        var chunkSize = 16 * 1024;
        TimeSpan? delay = null;
        var effectiveBps = Options.BytesPerSecond;
        if (Options.BytesPerSecondPattern is { Count: > 0 } pattern)
        {
            effectiveBps = pattern[(Interlocked.Increment(ref _bodyCount) - 1) % pattern.Count];
        }

        if (Options.SlowRangeStarts is { } slowStarts && slowStarts.Contains(start))
        {
            effectiveBps = Options.SlowBytesPerSecond;
        }

        if (((Options.StallRangeStart is { } stallStart && stallStart == start) || (Options.StallAnyRange && start >= 0))
            && Interlocked.Increment(ref _stalls) <= Options.StallCount)
        {
            try
            {
                await response.StartAsync(token); // başlıklar gider, gövde baytı gelmez
                await Task.Delay(Options.StallFor, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (effectiveBps is { } bps and > 0)
        {
            chunkSize = (int)Math.Clamp(bps / 10, 1, Options.LargeChunks && bps >= 1_000_000 ? 256 * 1024 : chunkSize);
            delay = TimeSpan.FromSeconds((double)chunkSize / bps);
        }

        var buffer = new byte[chunkSize];
        try
        {
            long written = 0;
            while (written < limit)
            {
                var count = (int)Math.Min(chunkSize, limit - written);
                entity.Fill(start + written, buffer.AsSpan(0, count));
                await response.Body.WriteAsync(buffer.AsMemory(0, count), token);
                written += count;

                if (delay is { } d && written < limit)
                {
                    await response.Body.FlushAsync(token);
                    await Task.Delay(d, token);
                }
            }

            if (willDrop)
            {
                await response.Body.FlushAsync(token);
                await Task.Delay(50, token); // RST'den önce istemci başlık/gövdeyi görsün (test kararlılığı)
                ctx.Abort();
            }
        }
        catch (OperationCanceledException)
        {
            // İstemci bağlantıyı kapattı.
        }
        catch (IOException)
        {
            // İstemci tarafı kopma.
        }
    }

    /// <summary>
    /// RFC 9110 If-Range: başlık yoksa Range işlenir. ETag ise güçlü karşılaştırma (zayıf ETag asla eşleşmez);
    /// tarih ise Last-Modified ile tam eşitlik. Eşleşmezse Range yok sayılır (tam 200).
    /// </summary>
    private bool IfRangeMatches(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("If-Range", out var raw) || raw.Count == 0)
        {
            return true;
        }

        if (Options.IfRangeAlwaysMismatch)
        {
            return false;
        }

        var value = raw.ToString().Trim();
        if (value.StartsWith('"'))
        {
            return Options.ETag is { } etag && !Options.WeakETag && string.Equals(value, etag, StringComparison.Ordinal);
        }

        if (value.StartsWith("W/", StringComparison.Ordinal))
        {
            return false;
        }

        return Options.LastModified is { } lm
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            && date.ToUnixTimeSeconds() == lm.ToUnixTimeSeconds();
    }

    /// <summary>Tek aralıklı "bytes=a-b", "bytes=a-" ve "bytes=-n" biçimlerini ayrıştırır.</summary>
    private static RangeKind ParseRange(string header, long total, out long start, out long end)
    {
        start = end = 0;
        const string prefix = "bytes=";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || header.Contains(','))
        {
            return RangeKind.None; // desteklenmeyen birim/çoklu aralık: yok say
        }

        var spec = header[prefix.Length..].Trim();
        var dash = spec.IndexOf('-');
        if (dash < 0)
        {
            return RangeKind.Unsatisfiable;
        }

        var left = spec[..dash];
        var right = spec[(dash + 1)..];

        if (left.Length == 0)
        {
            if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix) || suffix == 0 || total == 0)
            {
                return RangeKind.Unsatisfiable;
            }

            start = Math.Max(0, total - suffix);
            end = total - 1;
            return RangeKind.Satisfiable;
        }

        if (!long.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out start))
        {
            return RangeKind.Unsatisfiable;
        }

        if (right.Length == 0)
        {
            end = total - 1;
        }
        else if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out end))
        {
            return RangeKind.Unsatisfiable;
        }

        if (start >= total || end < start)
        {
            return RangeKind.Unsatisfiable;
        }

        end = Math.Min(end, total - 1);
        return RangeKind.Satisfiable;
    }
}
