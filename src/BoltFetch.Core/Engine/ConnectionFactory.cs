using System.Net;
using System.Net.Quic;
using System.Text;
using BoltFetch.Models;

namespace BoltFetch.Engine;

/// <summary>SocketsHttpHandler/HttpClient üretimi ve HTTP sürüm seçimi.</summary>
public static class ConnectionFactory
{
    public static SocketsHttpHandler CreateHandler(DownloadRequest request, Action<SocketsHttpHandler>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureHttpVersionSupported(request.HttpVersion);

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false, // Cookie yalnız kullanıcı başlığı olarak, RedirectPolicy kurallarıyla gider.
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(30),
            MaxConnectionsPerServer = Math.Max(1, request.Connections),
            EnableMultipleHttp2Connections = true,
            ResponseHeaderEncodingSelector = static (name, _) =>
                string.Equals(name, "Content-Disposition", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : null,
        };
        configure?.Invoke(handler);
        return handler;
    }

    /// <summary>İndirme için HttpClient; Timeout sonsuzdur (iptal CancellationToken/watchdog ile).</summary>
    public static HttpClient CreateClient(DownloadRequest request)
    {
        var client = new HttpClient(CreateHandler(request), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return client;
    }

    /// <summary>İsteğe sürüm ve sürüm politikasını uygular.</summary>
    public static void ApplyVersion(HttpRequestMessage message, HttpVersionPreference preference)
    {
        ArgumentNullException.ThrowIfNull(message);
        switch (preference)
        {
            case HttpVersionPreference.Http11:
                message.Version = HttpVersion.Version11;
                message.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
                break;
            case HttpVersionPreference.Http2:
                message.Version = HttpVersion.Version20;
                message.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
                break;
            case HttpVersionPreference.Http3:
                message.Version = HttpVersion.Version30;
                message.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(preference));
        }
    }

    /// <summary>HTTP/3 istenmişse QUIC desteğini doğrular; yoksa <see cref="BoltFetchException"/> fırlatır.</summary>
    public static void EnsureHttpVersionSupported(HttpVersionPreference preference)
    {
        if (preference == HttpVersionPreference.Http3 && !IsHttp3Supported())
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.Http3NotSupported,
                "HTTP/3 bu platformda desteklenmiyor (QUIC/MsQuic bulunamadı). --http 1 veya --http 2 kullanın.");
        }
    }

    public static bool IsHttp3Supported() =>
        (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        && QuicConnection.IsSupported;
}
