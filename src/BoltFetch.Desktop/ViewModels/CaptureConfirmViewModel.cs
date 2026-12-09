using System.ComponentModel;
using BoltFetch.Desktop.Services;
using BoltFetch.Ipc;
using BoltFetch.Queue;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>
/// Tarayıcıdan yakalanan indirme için küçük onay penceresi. Ön izleme, kalite, ffmpeg/yt-dlp önerisi, klasör/kategori ve kimlik bilgisi
/// mantığı yeniden yazılmadan <see cref="AddUrlViewModel"/> içinde kalır; bu sınıf onu sarar ve yalnız kısa bir görünüm sunar.
/// </summary>
public sealed partial class CaptureConfirmViewModel : ObservableObject, IDisposable
{
    public CaptureConfirmViewModel(AddUrlViewModel inner, CaptureOptions capture)
    {
        Inner = inner;
        // Tarayıcının bildirdiği ad ön doldurulur; kullanıcı sayılan ad olarak aynen kullanılır (kategori yine addan seçilir).
        // Akış (HLS/DASH/YouTube) için tarayıcı adı anlamsız: ad probe/başlıktan gelir.
        if (!string.IsNullOrWhiteSpace(capture.FileName) && !inner.IsStream)
        {
            inner.FileName = capture.FileName;
        }

        inner.PropertyChanged += OnInnerChanged;
        inner.AddCommand.CanExecuteChanged += OnCanAddChanged;
        inner.CloseRequested += OnInnerClose;
    }

    /// <summary>Uzantı yakalaması (yenileme/adres değiştirme dışı) onay penceresiyle sorulur; uzantının start bayrağı yok sayılır. Komut satırı (yakalama yok) sormaz.</summary>
    public static bool Applies(CaptureOptions? capture) => capture is { Refresh: false };

    public AddUrlViewModel Inner { get; }

    /// <summary>Ön izleme sürerken verilen karar (true: İndir, false: Sonra indir); ön izleme bitince uygulanır.</summary>
    private bool? _pendingStart;

    /// <summary>Karar verildi, ön izleme (tür/kalite sınıflandırması) bitmesi bekleniyor.</summary>
    public bool IsWaitingForProbe => _pendingStart is not null;

    /// <summary>Pencereyi kapatma isteği (true: ekle).</summary>
    public event Action<bool>? CloseRequested;

    /// <summary>İndir / Sonra indir sonrası eklenecek istek(ler); iptalde boş.</summary>
    public IReadOnlyList<AddDownloadRequest> Result { get; private set; } = [];

    /// <summary>Düzenlenebilir dosya adı (ön izlemeden ya da tarayıcıdan gelir).</summary>
    public string FileName
    {
        get => Inner.FileName;
        set => Inner.FileName = value;
    }

    public string TargetFolder => Inner.TargetFolder;

    public bool IsMedia => Inner.IsStream;

    /// <summary>Boyut satırı: probe sürerken "Boyut alınıyor…", başarıda biçimli boyut, hata/zaman aşımı/akışta "bilinmiyor".</summary>
    public string SizeText
    {
        get
        {
            if (Inner.ProbedBytes is > 0 and var bytes)
            {
                return Formatting.Bytes(bytes);
            }

            if (Inner.IsStream)
            {
                return "Boyut bilinmiyor (akış)";
            }

            return Inner.IsProbing ? "Boyut alınıyor…" : "Boyut bilinmiyor";
        }
    }

    /// <summary>Sunucu devam etmeyi desteklemiyorsa küçük not; aksi halde null.</summary>
    public string? ResumeNote => Inner.ProbedBytes is > 0 && Inner.ResumeWarning is not null ? "Devam ettirilemez" : null;

    private bool CanSubmit() => _pendingStart is null && Inner.AddCommand.CanExecute(null);

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private void Download() => Submit(true);

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private void Later() => Submit(false);

    private void Submit(bool start)
    {
        if (Inner.IsProbing)
        {
            // Uzantısız HLS/DASH gibi türler ön izlemeyle belli olur; erken onay yanlış türle (dosya) kuyruğa yazılmasın.
            // Karar saklanır, ön izleme bitince (başarı, hata ya da zaman aşımı) uygulanır; hata/zaman aşımında yine eklenebilir.
            _pendingStart = start;
            OnPropertyChanged(nameof(IsWaitingForProbe));
            OnCanAddChanged(this, EventArgs.Empty);
            return;
        }

        Inner.StartImmediately = start;
        Inner.AddCommand.Execute(null); // Result dolar, CloseRequested(true) gelir
    }

    private void OnInnerClose(bool accepted)
    {
        Result = accepted ? Inner.Result : [];
        CloseRequested?.Invoke(accepted);
    }

    private void OnCanAddChanged(object? sender, EventArgs e)
    {
        DownloadCommand.NotifyCanExecuteChanged();
        LaterCommand.NotifyCanExecuteChanged();
    }

    private void OnInnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AddUrlViewModel.FileName):
                OnPropertyChanged(nameof(FileName));
                break;
            case nameof(AddUrlViewModel.TargetFolder):
                OnPropertyChanged(nameof(TargetFolder));
                break;
            case nameof(AddUrlViewModel.IsProbing):
                ApplyPendingDecision();
                goto case nameof(AddUrlViewModel.ProbedBytes);
            case nameof(AddUrlViewModel.ProbedBytes):
            case nameof(AddUrlViewModel.IsHls):
            case nameof(AddUrlViewModel.IsDash):
            case nameof(AddUrlViewModel.IsYouTube):
            case nameof(AddUrlViewModel.ResumeWarning):
                OnPropertyChanged(nameof(SizeText));
                OnPropertyChanged(nameof(ResumeNote));
                OnPropertyChanged(nameof(IsMedia));
                break;
        }
    }

    private void ApplyPendingDecision()
    {
        if (Inner.IsProbing || _pendingStart is not { } start)
        {
            return;
        }

        _pendingStart = null;
        OnPropertyChanged(nameof(IsWaitingForProbe));
        OnCanAddChanged(this, EventArgs.Empty);
        if (CanSubmit())
        {
            Submit(start);
        }
    }

    public void Dispose()
    {
        Inner.PropertyChanged -= OnInnerChanged;
        Inner.AddCommand.CanExecuteChanged -= OnCanAddChanged;
        Inner.CloseRequested -= OnInnerClose;
        Inner.Dispose();
    }
}
