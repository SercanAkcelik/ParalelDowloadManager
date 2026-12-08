using BoltFetch.Engine;
using BoltFetch.Media.Hls;
using BoltFetch.Models;

namespace BoltFetch.Media.Dash;

internal static class DashHttpSession
{
    public static async Task<DashManifest> ReadManifestAsync(DashDownloadRequest request, CancellationToken token)
    {
        var network = new DownloadRequest
        {
            Uri = request.ManifestUri,
            Headers = request.Headers.ToArray(),
            Cookie = request.Cookie,
            UserAgent = request.UserAgent,
            Proxy = request.Proxy,
            HttpVersion = request.HttpVersion,
            KeepHeadersOnRedirect = request.KeepHeadersOnRedirect,
            Connections = request.Connections,
        };
        var userAgent = UserAgentPolicy.Resolve(network);
        using var client = new HttpClient(ConnectionFactory.CreateHandler(network));
        return await HlsHttpSession.RetryAsync(async ct =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var uri = network.Uri;
            var keep = true;
            for (var followed = 0; ; followed++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Get, uri);
                ConnectionFactory.ApplyVersion(message, network.HttpVersion);
                message.Headers.TryAddWithoutValidation(UserAgentPolicy.HeaderName, keep ? userAgent : UserAgentPolicy.Default);
                message.Headers.AcceptEncoding.ParseAdd("identity");
                if (keep)
                {
                    foreach (var (name, value) in network.Headers)
                    {
                        if (!UserAgentPolicy.IsUserAgent(name) &&
                            !name.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
                            !name.Equals("Range", StringComparison.OrdinalIgnoreCase) &&
                            !name.Equals("If-Range", StringComparison.OrdinalIgnoreCase) &&
                            !name.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase))
                        {
                            message.Headers.TryAddWithoutValidation(name, value);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(network.Cookie))
                    {
                        message.Headers.TryAddWithoutValidation("Cookie", network.Cookie);
                    }
                }

                using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (RedirectPolicy.IsRedirect(response.StatusCode))
                {
                    RedirectPolicy.EnsureWithinLimit(followed, network.MaxRedirects);
                    var target = RedirectPolicy.ResolveLocation(uri, response.Headers.Location?.OriginalString);
                    if (!DashManifestParser.IsHttpUri(target))
                    {
                        throw new DashException(DashErrorCode.Malformed, "MPD yönlendirme adresi geçersiz.");
                    }

                    keep &= RedirectPolicy.ShouldKeepHeaders(uri, target, network.KeepHeadersOnRedirect);
                    uri = target;
                    continue;
                }

                response.EnsureSuccessStatusCode();
                if (response.StatusCode == System.Net.HttpStatusCode.PartialContent || response.Content.Headers.ContentEncoding
                    .Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new DashException(DashErrorCode.Malformed, "Sunucu MPD içeriğinin tamamını identity kodlamasıyla göndermedi.");
                }

                using var manifest = await ReadBodyAsync(response.Content, timeout.Token).ConfigureAwait(false);
                return DashManifestParser.Parse(manifest, uri);
            }
        }, token).ConfigureAwait(false);
    }

    private static async Task<MemoryStream> ReadBodyAsync(HttpContent content, CancellationToken token)
    {
        if (content.Headers.ContentLength > DashManifestParser.MaxManifestBytes)
        {
            throw DashManifestParser.TooLarge();
        }

        using var body = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var output = new MemoryStream();
        try
        {
            var buffer = new byte[64 * 1024];
            while (await body.ReadAsync(buffer, token).ConfigureAwait(false) is var read && read != 0)
            {
                if (read > DashManifestParser.MaxManifestBytes - output.Length)
                {
                    throw DashManifestParser.TooLarge();
                }

                output.Write(buffer, 0, read);
            }

            output.Position = 0;
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    public static HlsHttpSession OpenSegments(DashDownloadRequest request) => new(new HlsDownloadRequest
    {
        PlaylistUri = request.ManifestUri,
        Headers = request.Headers,
        Cookie = request.Cookie,
        UserAgent = request.UserAgent,
        Proxy = request.Proxy,
        KeepHeadersOnRedirect = request.KeepHeadersOnRedirect,
        HttpVersion = request.HttpVersion,
        Connections = request.Connections,
        MaxBytesPerSecond = request.MaxBytesPerSecond,
        RateBucket = request.RateBucket,
        GlobalBucket = request.GlobalBucket,
    });
}
