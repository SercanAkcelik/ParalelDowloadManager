using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using BoltFetch.Integration;

namespace BoltFetch.Desktop.Services;

/// <summary>
/// Pano değişince (WM_CLIPBOARDUPDATE; yoklama yok) tek bir http/https URL varsa <see cref="UrlCopied"/> olayını tetikler.
/// Pano içeriği hiçbir yere yazılmaz/loglanmaz. Uygulamanın kendi yazdığı pano içeriği yok sayılır (pano sahibi bu süreç).
/// </summary>
public sealed class ClipboardMonitor : IDisposable
{
    /// <summary>Bundan uzun pano metni filtreye hiç verilmez (URL en çok 4096).</summary>
    private const int MaxTextToInspect = 8 * 1024;

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(150);

    private readonly TrayIcon _tray;
    private readonly Func<Uri, bool> _isAlreadyQueued;
    private readonly DispatcherTimer _retryTimer;
    private string? _lastNotifiedUrl;

    public ClipboardMonitor(TrayIcon tray, Func<Uri, bool> isAlreadyQueued, Dispatcher dispatcher)
    {
        _tray = tray;
        _isAlreadyQueued = isAlreadyQueued;
        _retryTimer = new DispatcherTimer(RetryDelay, DispatcherPriority.Background, (_, _) =>
        {
            _retryTimer!.Stop();
            Process(retry: false);
        }, dispatcher) { IsEnabled = false };
        _tray.ClipboardUpdated += OnClipboardUpdated;
    }

    /// <summary>Kopyalanan yeni URL için (art arda aynı URL ve kuyrukta olan URL bildirilmez).</summary>
    public event Action<Uri>? UrlCopied;

    /// <summary>Ayar açıkken dinleyici kayıtlı, kapalıyken kayıtsızdır.</summary>
    public void SetEnabled(bool enabled)
    {
        _tray.SetClipboardListener(enabled);
        if (!enabled)
        {
            _retryTimer.Stop();
            _lastNotifiedUrl = null;
        }
    }

    public void Dispose()
    {
        _retryTimer.Stop();
        _tray.ClipboardUpdated -= OnClipboardUpdated;
    }

    private void OnClipboardUpdated()
    {
        _retryTimer.Stop();
        Process(retry: true);
    }

    private void Process(bool retry)
    {
        if (IsOwnedByThisProcess())
        {
            return;
        }

        string? text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (ExternalException)
        {
            // Pano başka süreçte kilitli olabilir: bir kez kısa gecikmeyle yeniden dene.
            if (retry)
            {
                _retryTimer.Start();
            }

            return;
        }

        if (text is null || text.Length > MaxTextToInspect || !ClipboardUrlFilter.TryGetUrl(text, out var url))
        {
            return;
        }

        var key = url.AbsoluteUri;
        if (string.Equals(key, _lastNotifiedUrl, StringComparison.Ordinal) || _isAlreadyQueued(url))
        {
            return;
        }

        _lastNotifiedUrl = key;
        UrlCopied?.Invoke(url);
    }

    private static bool IsOwnedByThisProcess()
    {
        var owner = Win32.GetClipboardOwner();
        return owner != IntPtr.Zero
            && Win32.GetWindowThreadProcessId(owner, out var pid) != 0
            && pid == (uint)Environment.ProcessId;
    }
}
