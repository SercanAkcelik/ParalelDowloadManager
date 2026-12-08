using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using BoltFetch.Scheduling;
using Microsoft.Win32.SafeHandles;

namespace BoltFetch.Desktop.Services;

internal sealed partial class WindowsPowerActions(Action requestExit, Action<string> reportError) : IPowerActions
{
    private const uint TokenQuery = 0x0008;
    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint PrivilegeEnabled = 0x0002;

    public void RequestExitApp() => requestExit();

    public void Sleep() => Guard("Bilgisayar uykuya alınamadı", SleepCore);

    public void Shutdown() => Guard("Bilgisayar kapatılamadı", ShutdownCore);

    // Güç çağrısı hatası uygulamayı düşürmesin: kullanıcıya bildirilir.
    private void Guard(string title, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            reportError(title + ": " + ex.Message);
        }
    }

    private static unsafe void SleepCore()
    {
        if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var luid) ||
            !OpenProcessToken(GetCurrentProcess(), TokenQuery | TokenAdjustPrivileges, out var token))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        using (token)
        {
            var requested = new TokenPrivileges { Count = 1, Luid = luid, Attributes = PrivilegeEnabled };
            TokenPrivileges previous = default;
            var adjusted = AdjustTokenPrivileges(token, 0, in requested, (uint)sizeof(TokenPrivileges), &previous, out _);
            var error = Marshal.GetLastPInvokeError();
            if (adjusted == 0 || error != 0)
            {
                throw new Win32Exception(error);
            }

            try
            {
                if (SetSuspendState(0, 0, 0) == 0)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }
            finally
            {
                if (previous.Count != 0)
                {
                    AdjustTokenPrivileges(token, 0, in previous, 0, null, out _);
                }
            }
        }
    }

    private static void ShutdownCore()
    {
        var path = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        using var process = Process.Start(new ProcessStartInfo(path, "/s /t 0")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("Windows kapatma işlemi başlatılamadı.");
        if (!process.WaitForExit(TimeSpan.FromSeconds(10)) || process.ExitCode != 0)
        {
            throw new InvalidOperationException("shutdown.exe başarısız oldu.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint Count;
        public Luid Luid;
        public uint Attributes;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupPrivilegeValueW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValue(string? systemName, string name, out Luid luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    private static unsafe partial int AdjustTokenPrivileges(
        SafeAccessTokenHandle token, int disableAllPrivileges, in TokenPrivileges requested,
        uint bufferLength, TokenPrivileges* previous, out uint returnLength);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    private static partial byte SetSuspendState(byte hibernate, byte force, byte disableWakeEvent);
}
