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

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* buffer, uint length, uint flags);

    /// <summary>
    /// Klasörün fiziksel (junction/symlink çözülmüş) yolu; Windows dışında ya da hata halinde null. Çağıran null'ı "güvenilmez" sayıp reddetmelidir.
    /// </summary>
    internal static unsafe string? TryGetPhysicalDirectory(string directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        // access 0 (yalnız sorgu), paylaşım 7, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS (klasör tutamacı)
        using var handle = CreateFile(PathHelper.ToLongPath(directory), 0, 7, 0, 3, 0x02000000, 0);
        if (handle.IsInvalid)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[1024];
        fixed (char* p = buffer)
        {
            var length = GetFinalPathNameByHandle(handle, p, (uint)buffer.Length, 0);
            return length is > 0 && length < buffer.Length ? new string(p, 0, (int)length) : null;
        }
    }
}
