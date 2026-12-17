using System.Diagnostics;

namespace BoltFetch.BenchServer;

/// <summary>
/// Sanal saatli hız sınırlayıcı. Take() ilgili baytı göndermeden önce beklenecek süreyi döner; küçük bir
/// geri kalma kredisi (burst) uyku zamanlayıcı kabalığını telafi eder, ortalama hız korunur.
/// </summary>
internal sealed class RateLimiter(long bytesPerSecond)
{
    private static readonly long BurstTicks = Stopwatch.Frequency / 20; // 50 ms
    private readonly Lock _gate = new();
    private long _next;

    public long BytesPerSecond { get; } = bytesPerSecond;

    public TimeSpan Take(long bytes)
    {
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            var floor = now - BurstTicks;
            if (_next < floor)
            {
                _next = floor;
            }

            _next += bytes * Stopwatch.Frequency / BytesPerSecond;
            var wait = _next - now;
            return wait > 0 ? Stopwatch.GetElapsedTime(0, wait) : TimeSpan.Zero;
        }
    }
}
