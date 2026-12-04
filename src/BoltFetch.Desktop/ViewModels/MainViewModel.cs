using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using BoltFetch.Desktop.Services;
using BoltFetch.Engine;
using BoltFetch.Queue;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>Ana pencere: indirme listesi, komutlar ve durum çubuğu. İş kuralı <see cref="DownloadManager"/>'dadır.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan UiTick = TimeSpan.FromMilliseconds(250);

    private readonly DownloadManager _manager;
    private readonly DownloadEngine _probeEngine = new();
    private readonly IDialogService _dialogs;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<Guid, DownloadItemViewModel> _byId = [];

    /// <summary>İş parçacığından gelen son ilerleme (kimlik başına yalnız en yeni değer tutulur).</summary>
    private readonly ConcurrentDictionary<Guid, BoltFetch.Telemetry.DownloadProgress> _latestProgress = new();

    private IReadOnlyList<DownloadItemViewModel> _selected = [];
    private bool _initialized;

    public MainViewModel(DownloadManager manager, IDialogService dialogs, Dispatcher dispatcher)
    {
        _manager = manager;
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        _timer = new DispatcherTimer(UiTick, DispatcherPriority.Background, OnTick, dispatcher) { IsEnabled = false };
    }

    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];

    /// <summary>Çağıran, ekleme sonrası satırı seçip görünür kılmak için kullanır.</summary>
    public event Action<DownloadItemViewModel>? ItemRevealRequested;

    [ObservableProperty]
    private string _totalSpeedText = "0 B/sn";

    [ObservableProperty]
    private string _countsText = "Aktif: 0 · Kuyrukta: 0";

    [ObservableProperty]
    private string _persistWarning = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInteractive))]
    private bool _isClosing;

    public bool IsInteractive => !IsClosing;

    partial void OnIsClosingChanged(bool value) => RaiseCommandStates();

    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        foreach (var item in _manager.Items)
        {
            AddRow(item);
        }

        _manager.ItemChanged += OnItemChanged;
        _manager.ItemProgress += OnItemProgress;
        _manager.ItemRemoved += OnItemRemoved;
        _timer.Start();
        _manager.Start();
        UpdateStatusBar();
        RaiseCommandStates();
    }

    /// <summary>Seçim değişince görünüm tarafından çağrılır (komut durumları yenilenir).</summary>
    public void SetSelection(IEnumerable<DownloadItemViewModel> selected)
    {
        _selected = [.. selected];
        RaiseCommandStates();
    }

    // ---- Olaylar (iş parçacığından bağımsız) ----

    private void OnItemChanged(DownloadItem item)
    {
        if (!item.IsActive)
        {
            _latestProgress.TryRemove(item.Id, out _);
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (_byId.TryGetValue(item.Id, out var row))
            {
                row.Update(item);
            }
            else if (_manager.Get(item.Id) is not null)
            {
                AddRow(item);
            }

            RaiseCommandStates();
            UpdateStatusBar();
        });
    }

    private void OnItemProgress(ItemProgressEventArgs e) => _latestProgress[e.Id] = e.Progress;

    private void OnItemRemoved(Guid id)
    {
        _latestProgress.TryRemove(id, out _);
        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (_byId.Remove(id, out var row))
            {
                Items.Remove(row);
            }

            RaiseCommandStates();
            UpdateStatusBar();
        });
    }

    private void OnTick(object? sender, EventArgs e)
    {
        foreach (var id in _latestProgress.Keys)
        {
            if (_latestProgress.TryRemove(id, out var progress) && _byId.TryGetValue(id, out var row))
            {
                row.ApplyProgress(progress); // aktif olmayan öğede yok sayılır
            }
        }

        UpdateStatusBar();
        PersistWarning = _manager.LastPersistError is { } error ? "Kuyruk dosyası yazılamadı: " + error.Message : string.Empty;
    }

    private void AddRow(DownloadItem item)
    {
        var row = new DownloadItemViewModel(item);
        _byId[item.Id] = row;
        Items.Add(row);
    }

    private void UpdateStatusBar()
    {
        double speed = 0;
        int active = 0, queued = 0;
        foreach (var row in Items)
        {
            if (row.Item.IsActive)
            {
                active++;
                speed += row.BytesPerSecond;
            }
            else if (row.State == DownloadState.Queued)
            {
                queued++;
            }
        }

        TotalSpeedText = Formatting.Speed(speed) is "—" ? "0 B/sn" : Formatting.Speed(speed);
        CountsText = $"Aktif: {active} · Kuyrukta: {queued}";
    }

    // ---- Komutlar ----

    private IEnumerable<DownloadItemViewModel> Selected => _selected;

    private void RaiseCommandStates()
    {
        AddUrlCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        PauseCommand.NotifyCanExecuteChanged();
        RemoveFromListCommand.NotifyCanExecuteChanged();
        DeleteWithFilesCommand.NotifyCanExecuteChanged();
        OpenFileCommand.NotifyCanExecuteChanged();
        ShowInFolderCommand.NotifyCanExecuteChanged();
        StartAllCommand.NotifyCanExecuteChanged();
        PauseAllCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(IsInteractive))]
    private void AddUrl()
    {
        if (_dialogs.ShowAddUrl() is not { Count: > 0 } requests)
        {
            return;
        }

        var errors = new List<string>();
        DownloadItem? last = null;
        var existed = 0;
        var added = new List<DownloadItem>();
        foreach (var request in requests)
        {
            try
            {
                var item = _manager.Add(request, out var already);
                if (already)
                {
                    existed++;
                }

                last = item;
                added.Add(item);
            }
            catch (Exception ex) when (ex is ArgumentException or ObjectDisposedException or IOException)
            {
                errors.Add($"{request.Uri}: {ex.Message}");
            }
        }

        // Satırlar yöneticinin ekleme sırasıyla hemen eklenir (ItemChanged sonradan Update ile birleşir).
        foreach (var item in added)
        {
            if (!_byId.ContainsKey(item.Id))
            {
                AddRow(item);
            }
        }

        if (last is not null && _byId.TryGetValue(last.Id, out var row))
        {
            ItemRevealRequested?.Invoke(row);
        }

        if (errors.Count > 0)
        {
            _dialogs.ShowMessage("Eklenemedi", string.Join(Environment.NewLine, errors));
        }

        if (existed > 0)
        {
            _dialogs.ShowMessage("Zaten listede", existed == 1
                ? "Bu URL aynı klasör için zaten listede; mevcut satır seçildi."
                : $"{existed} URL aynı klasör için zaten listede; yeniden eklenmedi.");
        }
    }

    public AddUrlViewModel CreateAddUrlViewModel() => new(_probeEngine, _dialogs);

    private bool CanStart() => IsInteractive && Selected.Any(static r => r.State is DownloadState.Paused or DownloadState.Failed);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        foreach (var row in Selected.ToList())
        {
            if (row.State == DownloadState.Failed)
            {
                _manager.Retry(row.Id);
            }
            else if (row.State == DownloadState.Paused)
            {
                _manager.Resume(row.Id);
            }
        }
    }

    private bool CanPause() => IsInteractive && Selected.Any(static r => r.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading);

    [RelayCommand(CanExecute = nameof(CanPause))]
    private async Task PauseAsync()
    {
        var needConfirm = new List<DownloadItemViewModel>();
        foreach (var row in Selected.Where(static r => r.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading).ToList())
        {
            if (await _manager.PauseAsync(row.Id) == PauseResult.RequiresConfirmation)
            {
                needConfirm.Add(row);
            }
        }

        if (needConfirm.Count > 0 && _dialogs.Confirm(
                "İlerleme kaybolacak",
                $"{needConfirm.Count} indirme için sunucu devam etmeyi desteklemiyor. Duraklatırsanız bu indirmeler baştan başlar. Yine de duraklatılsın mı?"))
        {
            foreach (var row in needConfirm)
            {
                await _manager.PauseAsync(row.Id, allowProgressLoss: true);
            }
        }
    }

    private bool CanStartAll() => IsInteractive && Items.Any(static r => r.State is DownloadState.Paused);

    [RelayCommand(CanExecute = nameof(CanStartAll))]
    private void StartAll() => _manager.ResumeAll();

    private bool CanPauseAll() => IsInteractive && Items.Any(static r => r.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading);

    [RelayCommand(CanExecute = nameof(CanPauseAll))]
    private async Task PauseAllAsync()
    {
        var needConfirm = await _manager.PauseAllAsync();
        if (needConfirm.Count > 0 && _dialogs.Confirm(
                "İlerleme kaybolacak",
                $"{needConfirm.Count} indirme için sunucu devam etmeyi desteklemiyor. Duraklatırsanız bu indirmeler baştan başlar. Yine de duraklatılsın mı?"))
        {
            foreach (var id in needConfirm)
            {
                await _manager.PauseAsync(id, allowProgressLoss: true);
            }
        }
    }

    private bool HasSelection() => IsInteractive && _selected.Count > 0;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RemoveFromListAsync()
    {
        foreach (var row in Selected.ToList())
        {
            await _manager.RemoveAsync(row.Id, deleteFiles: false);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteWithFilesAsync()
    {
        var rows = Selected.ToList();
        var message = rows.Count == 1
            ? $"\"{rows[0].Name}\" listeden kaldırılacak ve diskteki dosyası (ya da yarım kalan parçası) silinecek. Devam edilsin mi?"
            : $"{rows.Count} indirme listeden kaldırılacak ve diskteki dosyaları silinecek. Devam edilsin mi?";
        if (!_dialogs.Confirm("Dosyayla birlikte sil", message))
        {
            return;
        }

        foreach (var row in rows)
        {
            await _manager.RemoveAsync(row.Id, deleteFiles: true);
        }
    }

    private DownloadItemViewModel? SingleCompletedWithFile()
    {
        if (IsInteractive && _selected is [var row] && row.State == DownloadState.Completed && row.Item.FinalPath is not null)
        {
            return row;
        }

        return null;
    }

    private bool CanOpen() => SingleCompletedWithFile() is not null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void OpenFile()
    {
        if (SingleCompletedWithFile()?.Item.FinalPath is not { } path)
        {
            return;
        }

        if (!File.Exists(path))
        {
            _dialogs.ShowMessage("Dosya bulunamadı", path);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _dialogs.ShowMessage("Dosya açılamadı", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void ShowInFolder()
    {
        if (SingleCompletedWithFile()?.Item.FinalPath is not { } path)
        {
            return;
        }

        if (!File.Exists(path))
        {
            _dialogs.ShowMessage("Dosya bulunamadı", path);
            return;
        }

        try
        {
            // ArgumentList kullanılmaz: explorer "/select,\"yol\"" biçimini tek argüman olarak bekler.
            Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"", UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _dialogs.ShowMessage("Klasör açılamadı", ex.Message);
        }
    }

    /// <summary>Ayarlar Faz 10'a kadar pasif yer tutucudur.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenSettings))]
    private void OpenSettings()
    {
    }

    private static bool CanOpenSettings() => false;

    // ---- Kapanış ----

    /// <summary>İndirme sürüyor mu (kapanışta sorulur).</summary>
    public bool HasRunningDownloads => Items.Any(static r => r.State is DownloadState.Starting or DownloadState.Downloading or DownloadState.Pausing);

    /// <summary>
    /// Yöneticiyi serbest bırakır: aktif indirmeler temiz duraklatılır (görev dönene kadar beklenir) ve kuyruk yazılır.
    /// Queued öğeler Queued kalır. 15 sn içinde bitmezse false döner (çağıran uyarıp yine de kapatır).
    /// </summary>
    public async Task<bool> ShutdownAsync()
    {
        IsClosing = true;
        _timer.Stop();
        _manager.ItemChanged -= OnItemChanged;
        _manager.ItemProgress -= OnItemProgress;
        _manager.ItemRemoved -= OnItemRemoved;
        var dispose = _manager.DisposeAsync().AsTask();
        var finished = await Task.WhenAny(dispose, Task.Delay(TimeSpan.FromSeconds(15)));
        if (finished == dispose)
        {
            await dispose; // hata varsa çağırana iletilir
            return true;
        }

        _ = dispose.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default); // gözlemlenmeyen hata süreci düşürmesin
        return false;
    }
}
