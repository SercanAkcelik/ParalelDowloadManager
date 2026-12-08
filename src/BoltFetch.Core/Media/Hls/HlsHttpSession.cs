using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Throttling;

namespace BoltFetch.Media.Hls;

internal sealed class HlsHttpSession : IDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);
    private readonly DownloadRequest _network;
    private readonly HttpClient _client;
    private readonly string _userAgent;
    private readonly SharedTokenBucket? _rate;
    private readonly SharedTokenBucket? _global;

    public HlsHttpSession(HlsDownloadRequest request)
    {
        _network = new DownloadRequest
        {
            Uri = request.PlaylistUri,
            Connections = request.Connections,
            Proxy = request.Proxy,
            Headers = request.Headers.ToArray(),
            Cookie = request.Cookie,
            UserAgent = request.UserAgent,
            KeepHeadersOnRedirect = request.KeepHeadersOnRedirect,
            HttpVersion = request.HttpVersion,
        };
        _userAgent = UserAgentPolicy.Resolve(_network);
        _client = new HttpClient(ConnectionFactory.CreateHandler(_network)) { Timeout = ReadTimeout };
        _rate = request.RateBucket ?? SharedTokenBucket.Create(request.MaxBytesPerSecond);
        _global = request.GlobalBucket;
    }

    public async Task<HlsPlaylist> ReadPlaylistAsync(Uri uri, CancellationToken token)
    {
        var (bytes, length, effectiveUri) = await ReadSmallAsync(uri, HlsPlaylistParser.MaxPlaylistBytes,
            HlsPlaylistParser.TooLarge, token).ConfigureAwait(false);
        try
        {
            return HlsPlaylistParser.Parse(StrictUtf8.GetString(bytes, 0, length), effectiveUri);
        }
        catch (DecoderFallbackException ex)
        {
            throw new HlsException(HlsErrorCode.Malformed, "HLS listesi geçerli UTF-8 içermiyor.", ex);
        }
    }

    public async Task<byte[]> ReadKeyAsync(Uri uri, CancellationToken token)
    {
        static HlsException InvalidKey() => new(HlsErrorCode.InvalidEncryption, "AES-128 anahtarı 16 bayt olmalı.");
        var (bytes, length, _) = await ReadSmallAsync(uri, 16, InvalidKey, token).ConfigureAwait(false);
        if (length != 16)
        {
            throw InvalidKey();
        }

        return bytes;
    }

    private Task<(byte[] Bytes, int Length, Uri EffectiveUri)> ReadSmallAsync(
        Uri uri, int limit, Func<HlsException> tooLarge, CancellationToken token) =>
        RetryAsync(async ct =>
        {
            var (response, effectiveUri) = await SendAsync(uri, null, ct).ConfigureAwait(false);
            using (response)
            {
                if (response.Content.Headers.ContentLength > limit)
                {
                    throw tooLarge();
                }

                using var output = new MemoryStream();
                await CopyBodyAsync(response, output, null, limit, tooLarge, applyRate: false, ct).ConfigureAwait(false);
                return (output.ToArray(), (int)output.Length, effectiveUri);
            }
        }, token);

    public async Task DownloadAsync(Uri uri, HlsByteRange? range, Stream destination, CancellationToken token)
    {
        var (response, _) = await SendAsync(uri, range, token).ConfigureAwait(false);
        using (response)
        {
            await CopyBodyAsync(response, destination, range, range?.Length, RangeError, applyRate: true, token)
                .ConfigureAwait(false);
        }
    }

    private async Task<(HttpResponseMessage Response, Uri EffectiveUri)> SendAsync(
        Uri uri, HlsByteRange? range, CancellationToken token)
    {
        // Opt-in only applies to redirects. A cross-origin URI named by a playlist gets no custom headers.
        var keep = RedirectPolicy.ShouldKeepHeaders(_network.Uri, uri, keepOptIn: false);
        for (var followed = 0; ; followed++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, uri);
            ConnectionFactory.ApplyVersion(message, _network.HttpVersion);
            message.Headers.TryAddWithoutValidation(UserAgentPolicy.HeaderName, keep ? _userAgent : UserAgentPolicy.Default);
            message.Headers.AcceptEncoding.ParseAdd("identity");
            if (range is not null)
            {
                message.Headers.Range = new RangeHeaderValue(range.Start, range.End);
            }

            if (keep)
            {
                foreach (var (name, value) in _network.Headers)
                {
                    if (!UserAgentPolicy.IsUserAgent(name) && !IsManagedHeader(name))
                    {
                        message.Headers.TryAddWithoutValidation(name, value);
                    }
                }

                if (!string.IsNullOrWhiteSpace(_network.Cookie))
                {
                    message.Headers.TryAddWithoutValidation("Cookie", _network.Cookie);
                }
            }

            var response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (RedirectPolicy.IsRedirect(response.StatusCode))
            {
                using (response)
                {
                    RedirectPolicy.EnsureWithinLimit(followed, _network.MaxRedirects);
                    var target = RedirectPolicy.ResolveLocation(uri, response.Headers.Location?.OriginalString);
                    if (!HlsPlaylistParser.IsHttpUri(target))
                    {
                        throw HlsPlaylistParser.Malformed("HLS yönlendirme adresi geçersiz.");
                    }

                    keep &= RedirectPolicy.ShouldKeepHeaders(uri, target, _network.KeepHeadersOnRedirect);
                    uri = target;
                }

                continue;
            }

            try
            {
                CheckResponse(response, range);
                return (response, uri);
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    private static bool IsManagedHeader(string name) =>
        name.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Range", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("If-Range", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase);

    private static void CheckResponse(HttpResponseMessage response, HlsByteRange? range)
    {
        var status = response.StatusCode;
        if (status == HttpStatusCode.TooManyRequests || (int)status >= 500 || status == HttpStatusCode.RequestTimeout)
        {
            var retry = response.Headers.RetryAfter;
            var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow);
            throw new RetryableStatusException(status, status == HttpStatusCode.TooManyRequests ? delay : null);
        }

        if (range is not null)
        {
            if (status != HttpStatusCode.PartialContent)
            {
                if (response.IsSuccessStatusCode || status == HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    throw RangeError();
                }

                response.EnsureSuccessStatusCode();
            }

            var received = response.Content.Headers.ContentRange;
            if (received is null || !received.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase) ||
                received.From != range.Start || received.To != range.End || received.Length <= range.End ||
                response.Content.Headers.ContentLength is { } size && size != range.Length)
            {
                throw RangeError();
            }
        }
        else
        {
            response.EnsureSuccessStatusCode();
            if (status == HttpStatusCode.PartialContent)
            {
                throw RangeError();
            }
        }

        if (response.Content.Headers.ContentEncoding.Any(encoding =>
            !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)))
        {
            throw new BoltFetchException(BoltFetchErrorCode.ContentEncodingNotIdentity,
                "HLS yanıtında desteklenmeyen Content-Encoding var.");
        }
    }

    private async Task CopyBodyAsync(
        HttpResponseMessage response, Stream output, HlsByteRange? range, long? limit,
        Func<HlsException> tooLarge, bool applyRate, CancellationToken token)
    {
        using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var buffer = ArrayPool<byte>.Shared.Rent(applyRate && (_rate is not null || _global is not null) ? SharedTokenBucket.MinBurstBytes : 64 * 1024);
        try
        {
            long total = 0;
            while (true)
            {
                int read;
                try
                {
                    timeout.CancelAfter(ReadTimeout);
                    var size = limit is { } max && max - total < buffer.Length
                        ? (int)(max - total) + 1 : buffer.Length;
                    read = await input.ReadAsync(buffer.AsMemory(0, size), timeout.Token).ConfigureAwait(false);
                    timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                }
                catch (IOException ex)
                {
                    throw new HttpRequestException("HLS yanıtı okunamadı.", ex);
                }

                if (read == 0)
                {
                    break;
                }

                if (limit is { } bound && read > bound - total)
                {
                    throw tooLarge();
                }

                total = checked(total + read);
                if (applyRate)
                {
                    if (_rate is not null)
                    {
                        await _rate.ConsumeAsync(read, token).ConfigureAwait(false);
                    }

                    if (_global is not null)
                    {
                        await _global.ConsumeAsync(read, token).ConfigureAwait(false);
                    }
                }

                await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }

            if (range is not null && total != range.Length)
            {
                throw RangeError();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: !applyRate);
        }
    }

    // İlk istekten sonra en fazla üç yeniden deneme.
    public static async Task<T> RetryAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken token)
    {
        for (var retry = 0; ; retry++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return await action(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsTransient(ex, token))
            {
                if (retry == 3)
                {
                    if (ex is OperationCanceledException)
                    {
                        throw new TimeoutException("HLS isteği zaman aşımına uğradı.", ex);
                    }

                    throw;
                }

                var backoff = TimeSpan.FromMilliseconds(250 * (1 << retry));
                var wait = (ex as RetryableStatusException)?.RetryAfter;
                if (wait > backoff)
                {
                    backoff = wait.Value;
                }

                // Task.Delay'in üst sınırını aşabilen Retry-After değerlerini de iptal edilebilir bekle.
                while (backoff > TimeSpan.FromDays(1))
                {
                    await Task.Delay(TimeSpan.FromDays(1), token).ConfigureAwait(false);
                    backoff -= TimeSpan.FromDays(1);
                }

                await Task.Delay(backoff, token).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransient(Exception error, CancellationToken token) =>
        !token.IsCancellationRequested && error is
            (RetryableStatusException or HttpRequestException { StatusCode: null } or OperationCanceledException);

    private static HlsException RangeError() =>
        new(HlsErrorCode.RangeNotHonored, "Sunucu HLS BYTERANGE aralığını doğru döndürmedi.");

    public void Dispose() => _client.Dispose();

    private sealed class RetryableStatusException(HttpStatusCode status, TimeSpan? retryAfter)
        : HttpRequestException($"HLS isteği HTTP {(int)status} yanıtını aldı.", null, status)
    {
        public TimeSpan? RetryAfter { get; } = retryAfter;
    }
}
