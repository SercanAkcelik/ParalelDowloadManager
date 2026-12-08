using System.Windows.Threading;

namespace BoltFetch.Desktop.Services;

/// <summary>Saat sistemden okunur, zamanlayıcı geri çağrıları Dispatcher üzerinde çalışır.</summary>
internal sealed class DispatcherTimeProvider(Dispatcher dispatcher) : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        TimeProvider.System.CreateTimer(_ => dispatcher.BeginInvoke(DispatcherPriority.Background, () => callback(state)),
            null, dueTime, period);
}
