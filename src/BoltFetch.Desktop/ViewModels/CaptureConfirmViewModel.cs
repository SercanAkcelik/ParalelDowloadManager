using System.ComponentModel;
using System.IO;
using BoltFetch.Desktop.Services;
using BoltFetch.Ipc;
using BoltFetch.Queue;
using BoltFetch.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>
/// Tarayıcıdan yakalanan indirme için küçük onay penceresi. Ön izleme, kalite, ffmpeg/yt-dlp önerisi, klasör/kategori ve kimlik bilgisi
/// mantığı yeniden yazılmadan <see cref="AddUrlViewModel"/> içinde kalır; bu sınıf onu sarar ve yalnız kısa bir görünüm sunar.
/// </summary>
/// <summary>Onay penceresindeki çakışma uyarısının türü.</summary>
public enum ConflictKind
{
    None,

    /// <summary>Aynı adres + klasörde bitmemiş bir indirme listede var.</summary>
    InList,

    /// <summary>Hedefte aynı adlı dosya var (ya da bitmiş aynı indirme listede ve dosyası duruyor).</summary>
    FileExists,
}

/// <summary>Çakışma uyarısındaki seçenekler.</summary>
public enum ConflictChoice
{
    ShowExistingDownload,
    AddNumberedDownload,
    AddNumberedFile,
    Overwrite,
    ShowExistingFile,
}

/// <summary>Pencere kapanınca çağıranın yapacağı iş.</summary>
public enum CaptureOutcome
{
    /// <summary>İptal ya da henüz karar yok.</summary>
    Cancelled,

    /// <summary><see cref="CaptureConfirmViewModel.Result"/> isteklerini ekle.</summary>
    Add,

    /// <summary>Yeni öğe yok: mevcut indirmeyi seç (İndir ise devam ettir).</summary>
    ShowExistingDownload,

    /// <summary>Yeni öğe yok: mevcut dosyayı Explorer'da göster.</summary>
    ShowExistingFile,
}

public sealed partial class CaptureConfirmViewModel : ObservableObject, IDisposable
{
    private readonly IDuplicateLookup? _lookup;
    private readonly AppSettings? _preferences;
    private readonly Action<DuplicateInListAction?, ExistingFileAction?>? _remember;
    private bool _choiceChosenByUser;
    private ConflictKind _lastKind;

    /// <param name="lookup">Kuyruk sorguları; null → çakışma denetimi yok (uyarı satırı görünmez).</param>
    /// <param name="preferences">Hatırlanmış seçimleri okumak için ayarlar (salt okunur kullanılır).</param>
    /// <param name="remember">"Seçimimi hatırla" işaretliyken çağrılır; ilgisiz olan parametre null gelir. Kalıcı kayıt çağıranın işi.</param>
    public CaptureConfirmViewModel(AddUrlViewModel inner, CaptureOptions capture, IDuplicateLookup? lookup = null,
        AppSettings? preferences = null, Action<DuplicateInListAction?, ExistingFileAction?>? remember = null)
    {
        _lookup = lookup;
        _preferences = preferences;
        _remember = remember;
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
        RecomputeConflict();
    }

    /// <summary>Uzantı yakalaması (yenileme/adres değiştirme dışı) onay penceresiyle sorulur; uzantının start bayrağı yok sayılır. Komut satırı (yakalama yok) sormaz.</summary>
    public static bool Applies(CaptureOptions? capture) => capture is { Refresh: false };

    public AddUrlViewModel Inner { get; }

    /// <summary>Ön izleme sürerken verilen karar (true: İndir, false: Sonra indir); ön izleme bitince uygulanır.</summary>
    private bool? _pendingStart;

    private (ConflictKind Kind, string? Path, Guid? Id, ConflictChoice Choice, bool CanOverwrite, long? Size, long? Ticks) _pendingConflict;

    private (ConflictKind Kind, string? Path, Guid? Id, ConflictChoice Choice, bool CanOverwrite, long? Size, long? Ticks) ConflictSnapshot()
    {
        long? size = null;
        long? ticks = null;
        if (Kind == ConflictKind.FileExists && _existingPath is { } path && new FileInfo(path) is { Exists: true } info)
        {
            size = info.Length;
            ticks = info.LastWriteTimeUtc.Ticks;
        }

        return (Kind, _existingPath, _existingItemId, Choice, CanOverwrite, size, ticks);
    }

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

    private bool CanSubmit() => _pendingStart is null && (IsShowChoice || Inner.AddCommand.CanExecute(null));

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private void Download() => Submit(true);

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private void Later() => Submit(false);

    private void Submit(bool start)
    {
        var before = ConflictSnapshot();
        RecomputeConflict(); // gönderim anındaki durum: önbellekteki yol/uygunluk kullanılmaz
        if (before != ConflictSnapshot())
        {
            return; // kullanıcının gördüğü uyarı/seçim değişti: pencere açık kalır, yeni durumu görüp yeniden onaylar
        }

        if (IsShowChoice)
        {
            // Mevcut indirme/dosya gösterilir: ön izleme beklenmez, yeni öğe eklenmez.
            Outcome = Choice == ConflictChoice.ShowExistingDownload ? CaptureOutcome.ShowExistingDownload : CaptureOutcome.ShowExistingFile;
            ResumeExisting = start;
            Result = [];
            RememberChoiceIfAsked();
            CloseRequested?.Invoke(true);
            return;
        }

        if (Inner.IsProbing)
        {
            // Uzantısız HLS/DASH gibi türler ön izlemeyle belli olur; erken onay yanlış türle (dosya) kuyruğa yazılmasın.
            // Karar saklanır, ön izleme bitince (başarı, hata ya da zaman aşımı) uygulanır; hata/zaman aşımında yine eklenebilir.
            _pendingStart = start;
            RecomputeConflict();
            _pendingConflict = ConflictSnapshot();
            OnPropertyChanged(nameof(IsWaitingForProbe));
            OnCanAddChanged(this, EventArgs.Empty);
            return;
        }

        Inner.StartImmediately = start;
        Inner.ReplaceTargetStamp = _existingPath is { } stampPath && Kind == ConflictKind.FileExists
            ? (new FileInfo(stampPath) is { Exists: true } info ? (info.Length, info.LastWriteTimeUtc.Ticks) : (null, null))
            : (null, null);
        Inner.AllowDuplicateNew = Kind == ConflictKind.InList && Choice == ConflictChoice.AddNumberedDownload;
        Inner.ReplaceTargetPath = Kind == ConflictKind.FileExists && Choice == ConflictChoice.Overwrite && CanOverwrite ? _existingPath : null;
        Inner.AddCommand.Execute(null); // Result dolar, CloseRequested(true) gelir
    }

    private void OnInnerClose(bool accepted)
    {
        Result = accepted ? Inner.Result : [];
        if (accepted)
        {
            Outcome = CaptureOutcome.Add;
            RememberChoiceIfAsked();
        }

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
                RecomputeConflict();
                break;
            case nameof(AddUrlViewModel.TargetFolder):
                OnPropertyChanged(nameof(TargetFolder));
                RecomputeConflict();
                break;
            case nameof(AddUrlViewModel.IsProbing):
                RecomputeConflict();
                ApplyPendingDecision();
                goto case nameof(AddUrlViewModel.ProbedBytes);
            case nameof(AddUrlViewModel.IsHls):
            case nameof(AddUrlViewModel.IsDash):
            case nameof(AddUrlViewModel.IsYouTube):
                RecomputeConflict(); // akış türünde "üzerine yaz"/"numaralı yeni indirme" sunulmaz
                goto case nameof(AddUrlViewModel.ProbedBytes);
            case nameof(AddUrlViewModel.ProbedBytes):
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
        if (_pendingConflict != ConflictSnapshot())
        {
            // Ön izleme beklenirken adı belli oldu ve yeni bir çakışma çıktı (ya da değişti): uyarı görülmeden ekleme/üzerine yazma yapılmaz.
            OnPropertyChanged(nameof(IsWaitingForProbe));
            OnCanAddChanged(this, EventArgs.Empty);
            return;
        }

        OnPropertyChanged(nameof(IsWaitingForProbe));
        OnCanAddChanged(this, EventArgs.Empty);
        if (CanSubmit())
        {
            Submit(start);
        }
    }

    // ---- Çakışma (aynı indirme listede / dosya zaten var) ----

    private string? _existingPath;
    private Guid? _existingItemId;

    /// <summary>Pencere kapanınca çağıranın yapacağı iş.</summary>
    public CaptureOutcome Outcome { get; private set; }

    /// <summary>Outcome = ShowExistingDownload iken: İndir'e basıldıysa duraklatılmış/hatalı öğe devam ettirilir; Sonra indir yalnız gösterir.</summary>
    public bool ResumeExisting { get; private set; }

    /// <summary>Outcome = ShowExistingDownload: listedeki öğenin kimliği.</summary>
    public Guid? ExistingItemId => _existingItemId;

    /// <summary>Outcome = ShowExistingFile: Explorer'da gösterilecek dosya.</summary>
    public string? ExistingFilePath => Kind == ConflictKind.FileExists ? _existingPath : null;

    public ConflictKind Kind { get; private set; }

    public bool HasConflict => Kind != ConflictKind.None;

    public bool IsInListConflict => Kind == ConflictKind.InList;

    public bool IsFileConflict => Kind == ConflictKind.FileExists;

    /// <summary>Uyarı satırı (çakışma yoksa null).</summary>
    public string? ConflictMessage { get; private set; }

    /// <summary>"Üzerine yaz" yalnız normal dosya indirmesinde ve hedef normal bir dosyaysa sunulur (HLS/DASH/YouTube'da gizli).</summary>
    public bool CanOverwrite { get; private set; }

    /// <summary>"Numaralandırılmış adla yeni indirme" yalnız normal dosya indirmesinde sunulur (HLS/DASH/YouTube'da aynı adresin yeni öğesi güvenle ayrılamaz).</summary>
    public bool CanAddNumberedDownload { get; private set; }

    [ObservableProperty]
    private ConflictChoice _choice = ConflictChoice.ShowExistingDownload;

    [ObservableProperty]
    private bool _rememberChoice;

    private bool IsShowChoice => Kind != ConflictKind.None && Choice is ConflictChoice.ShowExistingDownload or ConflictChoice.ShowExistingFile;

    public bool IsShowExistingDownload
    {
        get => Choice == ConflictChoice.ShowExistingDownload;
        set => SetChoiceFromUser(value, ConflictChoice.ShowExistingDownload);
    }

    public bool IsAddNumberedDownload
    {
        get => Choice == ConflictChoice.AddNumberedDownload;
        set => SetChoiceFromUser(value, ConflictChoice.AddNumberedDownload);
    }

    public bool IsAddNumberedFile
    {
        get => Choice == ConflictChoice.AddNumberedFile;
        set => SetChoiceFromUser(value, ConflictChoice.AddNumberedFile);
    }

    public bool IsOverwrite
    {
        get => Choice == ConflictChoice.Overwrite;
        set => SetChoiceFromUser(value, ConflictChoice.Overwrite);
    }

    public bool IsShowExistingFile
    {
        get => Choice == ConflictChoice.ShowExistingFile;
        set => SetChoiceFromUser(value, ConflictChoice.ShowExistingFile);
    }

    private void SetChoiceFromUser(bool selected, ConflictChoice choice)
    {
        if (selected && Choice != choice)
        {
            _choiceChosenByUser = true;
            Choice = choice;
        }
    }

    partial void OnChoiceChanged(ConflictChoice value)
    {
        OnPropertyChanged(nameof(IsShowExistingDownload));
        OnPropertyChanged(nameof(IsAddNumberedDownload));
        OnPropertyChanged(nameof(IsAddNumberedFile));
        OnPropertyChanged(nameof(IsOverwrite));
        OnPropertyChanged(nameof(IsShowExistingFile));
        OnCanAddChanged(this, EventArgs.Empty);
    }

    private static string? SafeFolder(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder.Trim()) ? folder.Trim() : null;

    /// <summary>Adres, klasör ya da ad değişince (ve ön izleme adı gelince) çakışmayı yeniden hesaplar.</summary>
    private void RecomputeConflict()
    {
        if (_lookup is null)
        {
            return;
        }

        var kind = ConflictKind.None;
        string? message = null;
        string? existingPath = null;
        Guid? existingId = null;
        var canOverwrite = false;

        var urls = AddUrlViewModel.ParseUrls(Inner.UrlText).Valid;
        var folder = SafeFolder(Inner.TargetFolder);
        if (urls.Count == 1 && folder is not null)
        {
            var url = urls[0];
            if (_lookup.FindUnfinished(url, folder) is { } unfinished)
            {
                kind = ConflictKind.InList;
                existingId = unfinished.Id;
                message = $"Bu indirme listede zaten var (durum: {Formatting.State(unfinished)}).";
            }
            else
            {
                var target = DuplicateCheck.ResolveTargetPath(folder, Inner.FileName, Inner.CategoryApplies, Inner.Categories);
                if (target is not null && (File.Exists(target) || Directory.Exists(target)))
                {
                    kind = ConflictKind.FileExists;
                    existingPath = target;
                    canOverwrite = !Inner.IsStream && DuplicateCheck.IsPlainExistingFile(target) && !_lookup.IsReplaceTargetClaimed(target);
                }
                else if (_lookup.FindCompletedWithFile(url, folder) is { FinalPath: { } finished })
                {
                    kind = ConflictKind.FileExists;
                    existingPath = finished;
                    // Önceki indirme "ad (1).uzantı" olarak bittiyse "üzerine yaz" o dosya içindir (hedef = gösterilen dosya).
                    canOverwrite = !Inner.IsStream && DuplicateCheck.IsPlainExistingFile(finished) && !_lookup.IsReplaceTargetClaimed(finished);
                }

                if (kind == ConflictKind.FileExists)
                {
                    message = $"Bu dosya zaten var: {Path.GetFileName(existingPath)}.";
                }
            }
        }

        var kindChanged = kind != _lastKind;
        _lastKind = kind;
        _existingPath = existingPath;
        _existingItemId = existingId;
        Kind = kind;
        ConflictMessage = message;
        CanOverwrite = canOverwrite;
        CanAddNumberedDownload = !Inner.IsStream;
        if (kindChanged)
        {
            _choiceChosenByUser = false;
        }

        // Kullanıcı bu çakışma için seçim yaptıysa korunur (geçerliyse); aksi halde hatırlanan seçim ya da varsayılan.
        if (kind != ConflictKind.None && !(_choiceChosenByUser && IsChoiceValid(Choice)))
        {
            Choice = DefaultChoice(kind, canOverwrite);
        }

        OnPropertyChanged(nameof(Kind));
        OnPropertyChanged(nameof(HasConflict));
        OnPropertyChanged(nameof(IsInListConflict));
        OnPropertyChanged(nameof(IsFileConflict));
        OnPropertyChanged(nameof(ConflictMessage));
        OnPropertyChanged(nameof(CanOverwrite));
        OnPropertyChanged(nameof(CanAddNumberedDownload));
        OnPropertyChanged(nameof(ExistingItemId));
        OnPropertyChanged(nameof(ExistingFilePath));
        OnCanAddChanged(this, EventArgs.Empty);
    }

    private bool IsChoiceValid(ConflictChoice choice) => Kind switch
    {
        ConflictKind.InList => choice == ConflictChoice.ShowExistingDownload || choice == ConflictChoice.AddNumberedDownload && CanAddNumberedDownload,
        ConflictKind.FileExists => choice is ConflictChoice.AddNumberedFile or ConflictChoice.ShowExistingFile || choice == ConflictChoice.Overwrite && CanOverwrite,
        _ => false,
    };

    private ConflictChoice DefaultChoice(ConflictKind kind, bool canOverwrite)
    {
        if (kind == ConflictKind.InList)
        {
            return _preferences?.DuplicateInListAction == DuplicateInListAction.AddNumbered && CanAddNumberedDownload
                ? ConflictChoice.AddNumberedDownload
                : ConflictChoice.ShowExistingDownload;
        }

        return _preferences?.ExistingFileAction == ExistingFileAction.Overwrite && canOverwrite
            ? ConflictChoice.Overwrite
            : ConflictChoice.AddNumberedFile;
    }

    private void RememberChoiceIfAsked()
    {
        if (!RememberChoice || _remember is null || Kind == ConflictKind.None)
        {
            return;
        }

        if (Kind == ConflictKind.InList)
        {
            _remember(Choice == ConflictChoice.AddNumberedDownload ? DuplicateInListAction.AddNumbered : DuplicateInListAction.ShowExisting, null);
        }
        else if (Choice == ConflictChoice.AddNumberedFile)
        {
            _remember(null, ExistingFileAction.AddNumbered);
        }
        else if (Choice == ConflictChoice.Overwrite)
        {
            _remember(null, ExistingFileAction.Overwrite);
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
