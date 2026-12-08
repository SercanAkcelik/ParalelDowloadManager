using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BoltFetch.Ipc;
using BoltFetch.NativeMessaging;

namespace BoltFetch.NativeHost;

/// <summary>Üretim arka ucu: tek örnek pipe istemcisi + <c>BoltFetch.exe --minimized</c> başlatıcı.</summary>
[SupportedOSPlatform("windows")]
internal sealed class PipeHostBackend(string baseDirectory, NativeCaptureMetadata metadata = default) : INativeHostBackend
{
    public const string AppExeName = "BoltFetch.exe";

    public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
    {
        if (metadata.Refresh || metadata.TotalBytes.HasValue || metadata.Media.HasValue)
        {
            var capture = (request.Capture ?? new CaptureOptions()) with
            {
                Refresh = metadata.Refresh,
                TotalBytes = metadata.TotalBytes,
                Media = metadata.Media,
            };
            request = request with { Capture = capture };
        }

        return SingleInstancePipeClient.SendAsync(SingleInstancePipe.DefaultPipeName(), request, connectTimeout, null, cancellationToken);
    }

    public bool PipeExists() => SingleInstancePipeClient.PipeExists(SingleInstancePipe.DefaultPipeName());

    public bool TryLaunchApp()
    {
        var exe = Path.Combine(baseDirectory, AppExeName);
        if (!File.Exists(exe))
        {
            return false;
        }

        // Tarayıcı host'u bir job nesnesinde çalıştırıyorsa çocuk süreç host'la birlikte ölmesin: önce breakaway ile dene.
        if (ProcessLauncher.TryStartBreakaway(exe, "--minimized", baseDirectory))
        {
            return true;
        }

        try
        {
            // UseShellExecute=true: tarayıcının stdin/stdout boruları çocuğa miras kalmaz. Cookie/referer argüman olarak GİTMEZ.
            using var process = Process.Start(new ProcessStartInfo(exe, "--minimized") { UseShellExecute = true, WorkingDirectory = baseDirectory });
            return process is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}

/// <summary>CreateProcessW + CREATE_BREAKAWAY_FROM_JOB (job buna izin vermiyorsa ERROR_ACCESS_DENIED → false).</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class ProcessLauncher
{
    private const uint CreateBreakawayFromJob = 0x01000000;
    private const uint CreateNoWindow = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public uint Cb;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, Reserved2Size;
        public IntPtr Reserved2;
        public IntPtr StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process;
        public IntPtr Thread;
        public uint ProcessId;
        public uint ThreadId;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcess(
        string applicationName, char* commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags, IntPtr environment, string currentDirectory,
        ref StartupInfo startupInfo, out ProcessInformation processInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    public static bool TryStartBreakaway(string exePath, string arguments, string workingDirectory)
    {
        var commandLine = ("\"" + exePath + "\" " + arguments + "\0").ToCharArray(); // CreateProcessW tamponu değiştirebilir: yazılabilir kopya
        var startup = new StartupInfo { Cb = (uint)sizeof(StartupInfo) };
        fixed (char* buffer = commandLine)
        {
            // bInheritHandles=false: tarayıcının stdin/stdout boruları çocuğa geçmez.
            if (!CreateProcess(exePath, buffer, IntPtr.Zero, IntPtr.Zero, false, CreateBreakawayFromJob | CreateNoWindow, IntPtr.Zero, workingDirectory, ref startup, out var info))
            {
                return false;
            }

            CloseHandle(info.Thread);
            CloseHandle(info.Process);
            return true;
        }
    }
}
