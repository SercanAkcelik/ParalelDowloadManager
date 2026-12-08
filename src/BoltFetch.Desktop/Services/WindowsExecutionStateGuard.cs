using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using BoltFetch.Scheduling;

namespace BoltFetch.Desktop.Services;

internal sealed partial class WindowsExecutionStateGuard(Dispatcher dispatcher) : IExecutionStateGuard
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private bool _busy;

    public void SetBusy(bool busy)
    {
        dispatcher.VerifyAccess();
        if (_busy == busy)
        {
            return;
        }

        if (SetThreadExecutionState(EsContinuous | (busy ? EsSystemRequired : 0)) != 0)
        {
            _busy = busy;
        }
        else
        {
            Trace.TraceWarning("BoltFetch: Windows uyku engelleme durumu değiştirilemedi.");
        }
    }

    public void Dispose() => SetBusy(false);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);
}
