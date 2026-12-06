using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using BoltFetch.Engine;

namespace BoltFetch.Telemetry;

/// <summary>
/// Hata için kayda girebilen GÜVENLİ özet: serbest hata metni (sunucu ReasonPhrase'i, URL, başlık değeri yankılayabilir) asla alınmaz;
/// yalnız tür adı ve sayısal/enum kodlar.
/// </summary>
public readonly record struct TraceError(string Type, int? Status, string? Socket, string? HttpError, string? Code)
{
    public static TraceError From(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        int? status = null;
        string? socket = null, httpError = null, code = null;
        var depth = 0;
        for (var e = ex; e is not null && depth < 6; e = e.InnerException, depth++)
        {
            switch (e)
            {
                case BoltFetchException be:
                    code ??= be.Code.ToString();
                    status ??= be.StatusCode is { } bs ? (int)bs : null;
                    break;
                case HttpRequestException hre:
                    httpError ??= hre.HttpRequestError.ToString();
                    status ??= hre.StatusCode is { } hs ? (int)hs : null;
                    break;
                case SocketException se:
                    socket ??= se.SocketErrorCode.ToString();
                    break;
                case TransientFailureException tf:
                    status ??= tf.HttpStatus;
                    break;
                case RateLimitedException:
                    status ??= (int)HttpStatusCode.TooManyRequests;
                    break;
                case ReProbeRequiredException rp:
                    status ??= (int)rp.Status;
                    break;
            }
        }

        return new TraceError(ex.GetType().Name, status, socket, httpError, code);
    }
}
