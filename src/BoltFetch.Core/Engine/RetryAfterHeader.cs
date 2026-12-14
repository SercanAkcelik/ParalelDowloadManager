using System.Net.Http;

namespace BoltFetch.Engine;

/// <summary>Retry-After başlığı ayrıştırma (segment yanıtları ve probe için ortak).</summary>
internal static class RetryAfterHeader
{
    /// <summary>
    /// Retry-After (saniye ya da HTTP-date) → bekleme; negatifse sıfır; <paramref name="max"/> verilirse onunla sınırlı.
    /// Yoksa/geçersizse null.
    /// </summary>
    public static TimeSpan? Parse(HttpResponseMessage response, TimeProvider time, TimeSpan? max = null)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? wait = header?.Delta ?? (header?.Date is { } date ? date - time.GetUtcNow() : null);
        if (wait is null)
        {
            return null;
        }

        var value = wait.Value < TimeSpan.Zero ? TimeSpan.Zero : wait.Value;
        return max is { } cap && value > cap ? cap : value;
    }
}
