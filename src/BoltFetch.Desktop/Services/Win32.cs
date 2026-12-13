using System.Runtime.InteropServices;

namespace BoltFetch.Desktop.Services;

internal static unsafe partial class Win32
{
    /// <summary>Hedef sürece (ilk örneğe) öne alma hakkı tanır.</summary>
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AllowSetForegroundWindow(int processId);

    /// <summary>Pencere etkin mi (modal bir sahipli pencere açıkken sahip devre dışıdır).</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowEnabled(IntPtr hWnd);

    /// <summary>Pencereyi etkinleştirir/devre dışı bırakır (WPF modal diyalog diğer pencereleri devre dışı bırakır).</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EnableWindow(IntPtr hWnd, [MarshalAs(UnmanagedType.Bool)] bool enable);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>Kullanıcı bildirim durumu (QUNS_*); 5 = bildirim kabul ediyor. HRESULT döner.</summary>
    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    /// <summary>
    /// Tam ekran uygulama, sunum ya da "Rahatsız etmeyin" varken false. Sorgu başarısızsa true (pencere açılabilir).
    /// </summary>
    internal static bool UserAcceptsNotifications() =>
        SHQueryUserNotificationState(out var state) != 0 || state == 5; // QUNS_ACCEPTS_NOTIFICATIONS

    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")]
    internal static partial IntPtr LoadIcon(IntPtr hInstance, IntPtr iconName);

    [LibraryImport("shell32.dll", EntryPoint = "SHDefExtractIconW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int SHDefExtractIcon(
        string fileName, int index, uint flags, out IntPtr largeIcon, out IntPtr smallIcon, uint sizes);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyIcon(IntPtr hIcon);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial uint RegisterWindowMessage(string message);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool AddClipboardFormatListener(IntPtr hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RemoveClipboardFormatListener(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    internal static partial IntPtr GetClipboardOwner();

    [LibraryImport("user32.dll")]
    internal static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATAW data);

    internal const uint NIM_ADD = 0;
    internal const uint NIM_MODIFY = 1;
    internal const uint NIM_DELETE = 2;
    internal const uint NIM_SETVERSION = 4;

    internal const uint NIF_MESSAGE = 0x01;
    internal const uint NIF_ICON = 0x02;
    internal const uint NIF_TIP = 0x04;
    internal const uint NIF_INFO = 0x10;
    internal const uint NIF_SHOWTIP = 0x80;

    internal const uint NIIF_INFO = 0x01;
    internal const uint NIIF_ERROR = 0x03;
    internal const uint NIIF_USER = 0x04;
    internal const uint NIIF_LARGE_ICON = 0x20;

    internal const uint NOTIFYICON_VERSION_4 = 4;

    internal const int WM_APP = 0x8000;
    internal const int WM_CONTEXTMENU = 0x007B;
    internal const int WM_LBUTTONUP = 0x0202;
    internal const int WM_CLIPBOARDUPDATE = 0x031D;
    internal const int NIN_SELECT = 0x0400;
    internal const int NIN_KEYSELECT = 0x0401;
    internal const int NIN_BALLOONHIDE = 0x0403;
    internal const int NIN_BALLOONTIMEOUT = 0x0404;
    internal const int NIN_BALLOONUSERCLICK = 0x0405;

    internal const int IDI_APPLICATION = 32512;
    internal const int SM_CXICON = 11;
    internal const int SM_CXSMICON = 49;

    /// <summary>Shell_NotifyIconW için NOTIFYICONDATAW (Vista+ düzeni; x64'te 976 bayt).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        public fixed char szTip[128];
        public uint dwState;
        public uint dwStateMask;
        public fixed char szInfo[256];
        public uint uTimeoutOrVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }
}
