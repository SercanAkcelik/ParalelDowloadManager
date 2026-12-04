using System.Runtime.InteropServices;

namespace BoltFetch.Desktop.Services;

internal static partial class Win32
{
    /// <summary>Hedef sürece (ilk örneğe) öne alma hakkı tanır.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(int processId);

    /// <summary>Pencere etkin mi (modal bir sahipli pencere açıkken sahip devre dışıdır).</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowEnabled(IntPtr hWnd);
}
