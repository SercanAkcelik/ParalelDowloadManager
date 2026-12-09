using System.Windows.Interop;

namespace BoltFetch.Desktop.Services;

/// <summary>
/// Sistem tepsisi simgesi: doğrudan Shell_NotifyIconW (NOTIFYICON_VERSION_4) + gizli üst düzey pencere (HwndSource).
/// Pencere HWND_MESSAGE değildir: "TaskbarCreated" yayını (Explorer yeniden başlayınca) yalnız üst düzey pencerelere gelir.
/// Pano dinleyicisi (WM_CLIPBOARDUPDATE) aynı pencerede kaydolur. UI iş parçacığında oluşturulur ve kullanılır.
/// </summary>
public sealed unsafe class TrayIcon : IDisposable
{
    private const int CallbackMessage = Win32.WM_APP + 1;
    private const uint IconId = 1;
    private const int MaxTip = 127;
    private const int MaxTitle = 63;
    private const int MaxText = 255;
    private const long SelectDedupeTicks = 3_000_000; // 300 ms: v4 hem WM_LBUTTONUP hem NIN_SELECT gönderebilir

    private readonly HwndSource _source;
    private readonly uint _taskbarCreated;
    private readonly IntPtr _icon;
    private readonly bool _ownsIcon;
    private readonly IntPtr _balloonIcon;
    private string _tip;
    private Action? _balloonAction;
    private bool _added;
    private bool _clipboardListening;
    private long _lastSelectTicks;
    private bool _disposed;

    public TrayIcon(string tip)
    {
        _tip = Truncate(tip, MaxTip);
        _taskbarCreated = Win32.RegisterWindowMessage("TaskbarCreated");
        _icon = LoadAppIcons(out _ownsIcon, out _balloonIcon);
        var parameters = new HwndSourceParameters("BoltFetchTray")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ExtendedWindowStyle = 0x00000080 | 0x08000000, // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE: görev çubuğunda/Alt+Tab'ta yok
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
        AddIcon();
    }

    /// <summary>Simge tepside gerçekten var mı (yoksa pencere tepsiye gizlenmemeli).</summary>
    public bool IsAdded => _added;

    /// <summary>Gizli pencerenin tanıtıcısı (menü açmadan önce ön plana alınır).</summary>
    public IntPtr Handle => _source.Handle;

    /// <summary>Sol tık / seçim.</summary>
    public event Action? Selected;

    /// <summary>Sağ tık / bağlam menüsü isteği.</summary>
    public event Action? ContextMenuRequested;

    /// <summary>WM_CLIPBOARDUPDATE (yalnız dinleyici açıkken).</summary>
    public event Action? ClipboardUpdated;

    public void SetTooltip(string tip)
    {
        tip = Truncate(tip, MaxTip);
        if (_disposed || tip == _tip)
        {
            return;
        }

        _tip = tip;
        if (_added)
        {
            var data = NewData(Win32.NIF_TIP | Win32.NIF_SHOWTIP);
            WriteString(data.szTip, 128, _tip);
            Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, ref data);
        }
    }

    /// <summary>Balon/bildirim gösterir; tıklanırsa <paramref name="onClick"/> çalışır (son balonun eylemi saklanır).</summary>
    public bool ShowBalloon(string title, string text, bool isError, Action? onClick, bool useAppIcon = false)
    {
        if (_disposed || !_added)
        {
            return false;
        }

        var data = NewData(Win32.NIF_INFO);
        WriteString(data.szInfoTitle, 64, Truncate(title, MaxTitle));
        WriteString(data.szInfo, 256, Truncate(text, MaxText));
        data.dwInfoFlags = isError ? Win32.NIIF_ERROR : Win32.NIIF_INFO;
        if (useAppIcon && !isError && _balloonIcon != IntPtr.Zero)
        {
            data.dwInfoFlags = Win32.NIIF_USER | Win32.NIIF_LARGE_ICON;
            data.hBalloonIcon = _balloonIcon;
        }

        if (!Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, ref data))
        {
            return false;
        }

        _balloonAction = onClick;
        return true;
    }

    /// <summary>Pano dinleyicisini kaydeder/kaldırır (kapalıyken hiç kayıtlı değildir; yoklama yok).</summary>
    public void SetClipboardListener(bool enabled)
    {
        if (_disposed || enabled == _clipboardListening)
        {
            return;
        }

        if (enabled)
        {
            _clipboardListening = Win32.AddClipboardFormatListener(_source.Handle);
        }
        else
        {
            Win32.RemoveClipboardFormatListener(_source.Handle);
            _clipboardListening = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_clipboardListening)
        {
            Win32.RemoveClipboardFormatListener(_source.Handle);
            _clipboardListening = false;
        }

        if (_added)
        {
            var data = NewData(0);
            Win32.Shell_NotifyIcon(Win32.NIM_DELETE, ref data);
            _added = false;
        }

        _source.RemoveHook(WndProc);
        _source.Dispose();
        if (_ownsIcon)
        {
            Win32.DestroyIcon(_icon);
        }

        if (_balloonIcon != IntPtr.Zero)
        {
            Win32.DestroyIcon(_balloonIcon);
        }
    }

    /// <summary>
    /// Exe'ye gömülü uygulama simgesini tepsi ve bildirim boyutlarında yükler.
    /// Tepsi simgesi bulunamazsa paylaşılan sistem simgesi kullanılır.
    /// </summary>
    private static IntPtr LoadAppIcons(out bool ownsTrayIcon, out IntPtr balloonIcon)
    {
        var trayIcon = IntPtr.Zero;
        balloonIcon = IntPtr.Zero;
        if (Environment.ProcessPath is { } executable)
        {
            var dpi = Math.Max(Win32.GetDpiForSystem(), 96u);
            var traySize = Win32.GetSystemMetricsForDpi(Win32.SM_CXSMICON, dpi);
            var balloonSize = Win32.GetSystemMetricsForDpi(Win32.SM_CXICON, dpi);
            var sizes = (uint)balloonSize | ((uint)traySize << 16);
            // İlk simgeyi al: .NET apphost'ta kaynak numarası derleyicinin ürettiği DLL'den farklıdır.
            Win32.SHDefExtractIcon(executable, 0, 0, out balloonIcon, out trayIcon, sizes);
        }

        ownsTrayIcon = trayIcon != IntPtr.Zero;
        return ownsTrayIcon ? trayIcon : Win32.LoadIcon(IntPtr.Zero, Win32.IDI_APPLICATION);
    }

    private void AddIcon()
    {
        var data = NewData(Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP | Win32.NIF_SHOWTIP);
        data.uCallbackMessage = CallbackMessage;
        data.hIcon = _icon;
        WriteString(data.szTip, 128, _tip);
        _added = Win32.Shell_NotifyIcon(Win32.NIM_ADD, ref data);
        if (!_added)
        {
            // Simge zaten varsa (ör. TaskbarCreated geldiğinde) NIM_ADD başarısız olur; değiştirmeyi dene.
            _added = Win32.Shell_NotifyIcon(Win32.NIM_MODIFY, ref data);
        }

        if (_added)
        {
            var version = NewData(0);
            version.uTimeoutOrVersion = Win32.NOTIFYICON_VERSION_4;
            Win32.Shell_NotifyIcon(Win32.NIM_SETVERSION, ref version);
        }
    }

    private Win32.NOTIFYICONDATAW NewData(uint flags)
    {
        var data = default(Win32.NOTIFYICONDATAW);
        data.cbSize = (uint)sizeof(Win32.NOTIFYICONDATAW);
        data.hWnd = _source.Handle;
        data.uID = IconId;
        data.uFlags = flags;
        return data;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed)
        {
            return IntPtr.Zero;
        }

        if (msg == CallbackMessage)
        {
            switch ((int)(lParam.ToInt64() & 0xFFFF))
            {
                case Win32.WM_LBUTTONUP or Win32.NIN_SELECT or Win32.NIN_KEYSELECT:
                    var now = Environment.TickCount64 * TimeSpan.TicksPerMillisecond;
                    if (now - _lastSelectTicks > SelectDedupeTicks)
                    {
                        _lastSelectTicks = now;
                        Selected?.Invoke();
                    }

                    break;
                case Win32.WM_CONTEXTMENU:
                    ContextMenuRequested?.Invoke();
                    break;
                case Win32.NIN_BALLOONTIMEOUT or Win32.NIN_BALLOONHIDE:
                    _balloonAction = null; // eski bildirim tıklaması yanlış (son) eylemi çalıştırmasın
                    break;
                case Win32.NIN_BALLOONUSERCLICK:
                    if (_balloonAction is { } action)
                    {
                        action();
                    }
                    else
                    {
                        Selected?.Invoke(); // eylemi kalmamış eski bildirim: yalnız pencereyi göster
                    }

                    break;
            }

            handled = true;
        }
        else if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            AddIcon(); // Explorer yeniden başladı: simge yeniden eklenir
            handled = true;
        }
        else if (msg == Win32.WM_CLIPBOARDUPDATE)
        {
            ClipboardUpdated?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1), "…");

    private static void WriteString(char* destination, int capacity, string text)
    {
        var length = Math.Min(text.Length, capacity - 1);
        for (var i = 0; i < length; i++)
        {
            destination[i] = text[i];
        }

        destination[length] = '\0';
    }
}
