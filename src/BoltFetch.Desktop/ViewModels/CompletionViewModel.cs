using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using BoltFetch.Desktop.Services;
using BoltFetch.Queue;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>"İndirme tamamlandı" penceresinde gösterilen tek kayıt (yalnız biçimlenmiş metin ve öğenin FinalPath'i).</summary>
public sealed record CompletionEntry(Guid ItemId, string Name, string SizeText, string FullPath, string? DurationText, string? SpeedText);

/// <summary>Bu oturumda gözlenen etkin aktarım: süre (kuyruk/duraklatma hariç) ve ilk gözlemden sonra indirilen bayt (bilinmiyorsa null).</summary>
public sealed record TransferStats(TimeSpan Elapsed, long? Bytes);

/// <summary>
/// Tamamlanma penceresi: tek pencere, birden çok tamamlanma kısa bir sıra olarak ileri/geri gezilir. WPF'ye bağlı değildir;
/// dosya erişimi ve ayar yazımı sınırdan verilir (testlenebilir). Dosya yalnız kullanıcı <see cref="OpenCommand"/>'ı tetiklerse çalıştırılır.
/// </summary>
public sealed partial class CompletionViewModel : ObservableObject
{
    /// <summary>Bellekte tutulan en çok kayıt; taşınca en eskisi düşer.</summary>
    public const int MaxEntries = 50;

    /// <summary>Bundan kısa etkin sürede süre/hız güvenilmez sayılır ve gizlenir.</summary>
    private static readonly TimeSpan MinStatsDuration = TimeSpan.FromSeconds(0.5);

    private readonly Func<string, bool> _fileExists;
    private readonly Action<string> _open;
    private readonly Action<string> _reveal;
    private readonly Action<bool> _setShowDialog;

    /// <param name="fileExists">Dosya hâlâ var mı.</param>
    /// <param name="open">Dosyayı varsayılan uygulamayla açar (<c>UseShellExecute</c>).</param>
    /// <param name="reveal">Explorer'da dosyayı seçili gösterir.</param>
    /// <param name="setShowDialog">"Bir daha gösterme" ayarını kalıcı yazar (argüman: pencere gösterilsin mi).</param>
    public CompletionViewModel(Func<string, bool> fileExists, Action<string> open, Action<string> reveal, Action<bool> setShowDialog)
    {
        _fileExists = fileExists;
        _open = open;
        _reveal = reveal;
        _setShowDialog = setShowDialog;
    }

    public ObservableCollection<CompletionEntry> Entries { get; } = [];

    /// <summary>Pencerenin kapanması istendi.</summary>
    public event Action? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(CounterText), nameof(HasMultiple), nameof(HasDuration), nameof(HasSpeed))]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    private int _index;

    /// <summary>Kullanıcıya gösterilen kısa uyarı (ör. dosya artık yok); yoksa null.</summary>
    [ObservableProperty]
    private string? _warning;

    [ObservableProperty]
    private bool _dontShowAgain;

    public CompletionEntry? Current => Index >= 0 && Index < Entries.Count ? Entries[Index] : null;

    public bool HasMultiple => Entries.Count > 1;

    public string CounterText => string.Create(CultureInfo.CurrentCulture, $"{Index + 1}/{Entries.Count}");

    public bool HasDuration => Current?.DurationText is not null;

    public bool HasSpeed => Current?.SpeedText is not null;

    /// <summary>
    /// Bitmiş bir indirmeyi sıraya ekler (gösterilen kayıt değişmez). FinalPath yoksa ya da aynı öğe zaten sıradaysa false.
    /// </summary>
    public bool Add(DownloadItem item, TransferStats? stats = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrEmpty(item.FinalPath) || Entries.Any(e => e.ItemId == item.Id))
        {
            return false;
        }

        Entries.Add(Build(item, item.FinalPath, stats));
        if (Entries.Count > MaxEntries)
        {
            Entries.RemoveAt(0);
            if (Index > 0)
            {
                Index--; // gösterilen kayıt aynı kalır; 0'daysa en eski düştüğü için sıradaki kayıt görünür
            }
            else
            {
                OnPropertyChanged(nameof(Current));
            }
        }

        OnPropertyChanged(nameof(HasMultiple));
        OnPropertyChanged(nameof(CounterText));
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(HasDuration));
        OnPropertyChanged(nameof(HasSpeed));
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        return true;
    }

    internal static CompletionEntry Build(DownloadItem item, string finalPath, TransferStats? stats)
    {
        string? duration = null;
        string? speed = null;
        if (stats is { } s && s.Elapsed >= MinStatsDuration)
        {
            duration = Formatting.Eta(s.Elapsed);
            if (s.Bytes is > 0 and var bytes)
            {
                var text = Formatting.Speed(bytes / s.Elapsed.TotalSeconds);
                speed = text == "—" ? null : text;
            }
        }

        return new CompletionEntry(item.Id, System.IO.Path.GetFileName(finalPath), Formatting.Bytes(item.TotalBytes), finalPath, duration, speed);
    }

    partial void OnDontShowAgainChanged(bool value)
    {
        _setShowDialog(!value);
    }

    private bool CanPrevious() => Index > 0;

    private bool CanNext() => Index < Entries.Count - 1;

    [RelayCommand(CanExecute = nameof(CanPrevious))]
    private void Previous()
    {
        Warning = null;
        Index--;
    }

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next()
    {
        Warning = null;
        Index++;
    }

    [RelayCommand]
    private void Open() => Run(_open);

    [RelayCommand]
    private void Reveal() => Run(_reveal);

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();

    private void Run(Action<string> action)
    {
        if (Current is not { } entry)
        {
            return;
        }

        if (!_fileExists(entry.FullPath))
        {
            Warning = "Dosya artık yok (silinmiş ya da taşınmış olabilir).";
            return;
        }

        Warning = null;
        try
        {
            action(entry.FullPath);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            Warning = "Açılamadı: " + ex.Message;
        }
    }
}

/// <summary>
/// Tamamlanma penceresi sahipsiz olduğu için WPF'in <c>ShowDialog</c>'u (EnableWindow(false)) onu da devre dışı bırakır.
/// Pencere WM_ENABLE(wParam=0) alınca kendini yeniden etkinleştirir; karar mantığı test edilebilir olsun diye ayrıdır.
/// </summary>
public static class CompletionWindowGuard
{
    public const int WmEnable = 0x000A;

    /// <summary>İleti, pencerenin devre dışı bırakılması ise (WM_ENABLE, wParam == 0) true.</summary>
    public static bool ShouldReenable(int msg, nint wParam) => msg == WmEnable && wParam == 0;
}
