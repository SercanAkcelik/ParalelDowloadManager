using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BoltFetch.Storage;

internal static partial class NativeMethods
{
    internal const uint FsctlSetSparse = 0x000900C4;

    [LibraryImport("kernel32.dll", EntryPoint = "DeviceIoControl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize,
        nint lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

    /// <summary>Dosyayı sparse işaretler (yalnız Windows). Başarısızlıkta false.</summary>
    internal static bool TrySetSparse(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        return DeviceIoControl(handle, FsctlSetSparse, 0, 0, 0, 0, out _, 0);
    }
}
