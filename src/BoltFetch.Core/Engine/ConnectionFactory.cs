using System.Net;
using System.Net.Quic;
using System.Text;
using BoltFetch.Models;

namespace BoltFetch.Engine;

/// <summary>SocketsHttpHandler/HttpClient üretimi ve HTTP sürüm seçimi.</summary>
public static class ConnectionFactory
{
    /// <param name="maxConnectionsPerServer">
    /// Handler bağlantı tavanı; null ise <see cref="DownloadRequest.Connections"/>. Çalışma anında bağlantı sayısı artırılabilen
    /// indirmelerde (<see cref="DownloadControl"/>) tavan verilir; gerçek eşzamanlılığı yine <c>ConcurrencyGate</c> sınırlar.
    /// </param>
    /// <param name="connectTimeout">TCP/TLS kurulum süresi; null ise 30 sn (motor dışı çağıranlar). Motor <see cref="DownloadEngineOptions.ConnectTimeout"/> verir.</param>
    public static SocketsHttpHandler CreateHandler(
        DownloadRequest request, Action<SocketsHttpHandler>? configure = null, int? maxConnectionsPerServer = null,
        TimeSpan? connectTimeout = null)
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
            ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(30),
            MaxConnectionsPerServer = Math.Max(1, maxConnectionsPerServer ?? request.Connections),
            EnableMultipleHttp2Connections = true,
            ResponseHeaderEncodingSelector = static (name, _) =>
                string.Equals(name, "Content-Disposition", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8 : null,
        };
        ApplyProxy(handler, request.Proxy);
        configure?.Invoke(handler);
        return handler;
    }

    private static void ApplyProxy(SocketsHttpHandler handler, ProxySettings? proxy)
    {
        switch (proxy?.Mode ?? ProxyMode.System)
        {
            case ProxyMode.None:
                handler.UseProxy = false; // sistem/ortam proxy'si yok sayılır
                break;
            case ProxyMode.Manual:
                handler.UseProxy = true;
                handler.Proxy = new FixedWebProxy(proxy!.Address!, proxy.GetCredential());
                break;
            default:
                break; // System: SocketsHttpHandler varsayılanı (HttpClient.DefaultProxy)
        }
    }

    /// <summary>
    /// Her hedef için aynı proxy'yi verir. <see cref="WebProxy"/> loopback hedefleri otomatik atladığından (yerel sunucu/test)
    /// kullanılmaz; kullanıcı proxy'yi açıkça seçtiyse bypass listesi uygulanmaz.
    /// </summary>
    private sealed class FixedWebProxy(Uri address, ICredentials? credentials) : IWebProxy
    {
        public ICredentials? Credentials { get; set; } = credentials;

        public Uri GetProxy(Uri destination) => address;

        public bool IsBypassed(Uri host) => false;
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
