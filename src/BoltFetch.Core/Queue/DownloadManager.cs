using System.Collections.Immutable;
using BoltFetch.Engine;
using BoltFetch.Media;
using BoltFetch.Media.YtDlp;
using BoltFetch.Models;
using BoltFetch.Settings;
using BoltFetch.Storage;
using BoltFetch.Throttling;

namespace BoltFetch.Queue;

/// <summary>
/// İndirme kuyruğu: durum makinesi, zamanlayıcı (eşzamanlılık sınırı + host bağlantı bütçesi), küresel hız sınırı ve
/// kalıcılık (<c>queue.json</c>). Arayüz teknolojisinden bağımsızdır; olaylar herhangi bir iş parçacığından tetiklenir
/// (UI kendi Dispatcher'ına taşımalıdır) ve HİÇBİR ZAMAN yöneticinin kilidi tutulurken çağrılmaz.
/// <para>Bütün durum geçişleri tek bir kilit altında yapılır. Zamanlama: <see cref="Start"/> çağrılana kadar hiçbir öğe başlamaz.
/// Sıra: <see cref="Items"/> listesi sırasıyla (FIFO; <see cref="Move"/> ile değiştirilir) — <see cref="DownloadState.Queued"/> öğeler
/// bu sırayla başlatılır, devam ettirilen öğe listedeki yerini korur.</para>
/// <para>Host bütçesi anahtarı <b>ilk URL'nin</b> <c>IdnHost:port</c> değeridir; yönlendirmeyle farklı host'a gidilse de bütçe
/// ilk URL'nin host'una göre sayılır (basit kural).</para>
/// </summary>
public sealed partial class DownloadManager : IAsyncDisposable, IDuplicateLookup
{
    private enum StopIntent
    {
        None = 0,
        Pause,
        Cancel,
        Remove,
    }

    /// <summary>Çalışan bir indirme denemesi (Starting..Pausing). Alanlara yalnız yönetici kilidi altında dokunulur.</summary>
    private sealed class Run
    {
        public required CancellationTokenSource Cts { get; init; }

        public required DownloadControl Control { get; init; }

        public required string HostKey { get; init; }

        public int Granted { get; set; }

        public StopIntent Intent { get; set; }

        public bool ResumeAfterPause { get; set; }

        /// <summary>Görev duraklatma (iptal) nedeniyle döndü; sonradan yeniden kuyruğa alınmış olsa bile.</summary>
        public bool StoppedByPause { get; set; }

        /// <summary>HLS/DASH: işçi sayısı çalışırken değişmez; zamanlayıcı bu çalışmanın bağlantı payını azaltıp başkasına vermez.</summary>
        public bool FixedShare { get; init; }

        /// <summary>HLS/DASH: çalışırken hızı değişebilen öğe kovası (<see cref="SetMaxSpeed"/> buna ulaşır).</summary>
        public SharedTokenBucket? HlsBucket { get; set; }

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Entry
    {
        public required DownloadItem Item { get; set; }

        public SecretPayload? Secrets { get; set; }

        public string? ProtectedSecrets { get; set; }

        public bool SecretsNotSaved { get; set; }

        /// <summary>"Üzerine yaz" taşıması şu an sürüyor (yalnız bellekte; yönetici kilidi altında okunur/yazılır).</summary>
        public bool ReplaceMoving { get; set; }

        public ProxySettings Proxy { get; set; } = ProxySettings.System;

        public string? UserAgent { get; set; }

        public HttpVersionPreference HttpVersion { get; set; } = HttpVersionPreference.Http2;

        public bool KeepHeadersOnRedirect { get; set; }

        public bool ComputeHash { get; set; }

        public bool ForceResume { get; set; }

        public Run? Run { get; set; }

        /// <summary><see cref="RemoveWithResultAsync"/> başladı: öğe artık başlatılmaz/devam ettirilmez/adres değiştirilmez.</summary>
        public bool Removing { get; set; }

        /// <summary><see cref="ChangeUrlAsync"/> sürüyor: zamanlayıcı öğeyi başlatmaz, ikinci değiştirme reddedilir.</summary>
        public bool ChangingUrl { get; set; }
    }

    /// <summary>Kilit altında toplanan, kilit bırakıldıktan sonra yapılacak işler.</summary>
    private sealed class Pending
    {
        public List<(Entry Entry, Run Run)> Starts { get; } = [];

        public List<Action> Actions { get; } = [];

        public bool Write { get; set; }
    }

    private readonly Lock _lock = new();
    private readonly Lock _eventGate = new();
    private readonly Queue<Action> _events = new();
    private bool _draining;
    private readonly List<Entry> _entries = [];
    private readonly DownloadManagerOptions _options;
    private readonly TimeProvider _time;
    private readonly DownloadEngine _engine;
    private readonly SharedTokenBucket _globalBucket;
    private readonly ISecretProtector? _protector;
    private readonly string _queuePath;
    private readonly int _ceiling;
    private int _maxConcurrent;
    private int _hostBudget;
    private ImmutableArray<DownloadCategory> _categories = DownloadCategories.Defaults;
    private bool _started;
    private bool _disposing;
    private readonly Lock _disposeGate = new();
    private Task? _disposeTask;

    public DownloadManager(DownloadManagerOptions? options = null)
    {
        _options = options ?? new DownloadManagerOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxConcurrentDownloads, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.HostConnectionBudget, 1);
        _time = _options.TimeProvider;
        _maxConcurrent = _options.MaxConcurrentDownloads;
        _hostBudget = _options.HostConnectionBudget;
        _protector = _options.SecretProtector ?? (_options.DisableDefaultSecretProtector ? null : SecretProtector.CreateDefault());
        _queuePath = _options.QueueFilePath ?? DefaultQueuePath();

        _globalBucket = SharedTokenBucket.CreateUnlimited();
        if (_options.GlobalMaxBytesPerSecond is { } limit)
        {
            _globalBucket.SetRate(limit);
        }

        var engineOptions = _options.EngineOptionsFactory?.Invoke(_globalBucket) ?? new DownloadEngineOptions { SharedBucket = _globalBucket };
        if (!ReferenceEquals(engineOptions.SharedBucket, _globalBucket))
        {
            throw new ArgumentException("EngineOptionsFactory, verilen küresel kovayı SharedBucket olarak ayarlamalı.", nameof(options));
        }

        _ceiling = Math.Max(1, engineOptions.MaxConnectionsCeiling);
        _engine = new DownloadEngine(engineOptions);
        InitializeMediaDownloaders();
        LoadQueueFile();
    }

    internal void SetDownloadCategories(ImmutableArray<DownloadCategory> categories)
    {
        lock (_lock)
        {
            _categories = categories;
        }
    }

    /// <summary>Varsayılan kuyruk dosyası: <c>%LOCALAPPDATA%\BoltFetch\queue.json</c>.</summary>
    public static string DefaultQueuePath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoltFetch", "queue.json");

    /// <summary>Öğe durumu değişti (ilerleme baytları hariç; onlar için <see cref="ItemProgress"/>). Kilit dışında, iş parçacığından bağımsız çağrılır.</summary>
    public event Action<DownloadItem>? ItemChanged;

    /// <summary>
    /// Aktif öğenin ilerlemesi (motorun raporlama sıklığında; kısma UI'nın işidir). Motor iş parçacığından doğrudan tetiklenir, sıralı
    /// <see cref="ItemChanged"/> kuyruğunun DIŞINDADIR: terminal/Paused <see cref="ItemChanged"/> sonrası geç bir ItemProgress gelebilir;
    /// tüketici aktif olmayan öğenin ilerlemesini yok saymalıdır.
    /// </summary>
    public event Action<ItemProgressEventArgs>? ItemProgress;

    /// <summary>Öğe listeden kaldırıldı.</summary>
    public event Action<Guid>? ItemRemoved;

    public int MaxConcurrentDownloads
    {
        get { lock (_lock) { return _maxConcurrent; } }
    }

    public int HostConnectionBudget
    {
        get { lock (_lock) { return _hostBudget; } }
    }

    /// <summary>Küresel hız sınırı (bayt/sn); null = sınırsız.</summary>
    public long? GlobalMaxBytesPerSecond => _globalBucket.IsLimited ? _globalBucket.BytesPerSecond : null;

    /// <summary>Öğelerin sıra düzeninde anlık görüntüsü.</summary>
    public IReadOnlyList<DownloadItem> Items
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries.Select(static e => e.Item)];
            }
        }
    }

    public DownloadItem? Get(Guid id)
    {
        lock (_lock)
        {
            return Find(id)?.Item;
        }
    }

    /// <summary>Zamanlayıcıyı açar (açılışta yüklenen Queued öğeler de başlar). Birden çok çağrı zararsızdır.</summary>
    public void Start()
    {
        var p = new Pending();
        lock (_lock)
        {
            if (_disposing)
            {
                return;
            }

            _started = true;
            ScheduleLocked(p);
        }

        Complete(p);
    }

    /// <summary>
    /// Yeni öğe ekler (<see cref="DownloadState.Queued"/>, <c>StartImmediately=false</c> ise <see cref="DownloadState.Paused"/>).
    /// Aynı URL (<c>AbsoluteUri</c>) aynı klasöre, tamamlanmamış/iptal edilmemiş bir öğe olarak zaten eklenmişse yeni öğe OLUŞTURULMAZ
    /// ve mevcut öğe (aynı <see cref="DownloadItem.Id"/>) döner; iki öğe aynı .part dosyasını paylaşamaz.
    /// Ayırt etmek için <see cref="Add(AddDownloadRequest, out bool)"/>.
    /// </summary>
    public DownloadItem Add(AddDownloadRequest request) => Add(request, out _);

    /// <inheritdoc cref="Add(AddDownloadRequest)"/>
    /// <param name="request">Eklenecek indirme.</param>
    /// <param name="alreadyExisted">true: aynı URL + klasörde öğe vardı ve o döndürüldü (yeni öğe eklenmedi).</param>
    public DownloadItem Add(AddDownloadRequest request, out bool alreadyExisted)
    {
        alreadyExisted = false;
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TargetFolder);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.Connections, 1);
        if (!Enum.IsDefined(request.Media))
        {
            throw new ArgumentException("Bilinmeyen indirme türü.", nameof(request));
        }

        if (request.MaxHeight is <= 0)
        {
            throw new ArgumentException("Yükseklik sınırı pozitif olmalı; sınırsız için null verin.", nameof(request));
        }

        if (request.Media == MediaKind.YouTube)
        {
            // yt-dlp yüzlerce siteyi çalıştırabilir: öğe olarak yalnız YouTube video sayfaları kabul edilir (uzantı ipucu tek başına yetmez).
            if (!MediaDetector.IsYouTubeUrl(request.Uri))
            {
                throw new ArgumentException("YouTube indirmesi için adres bir YouTube video sayfası olmalı.", nameof(request));
            }

            if (request.FormatSelector is not null && !YtDlpClient.IsValidFormatSelector(request.FormatSelector))
            {
                throw new ArgumentException("Geçersiz yt-dlp biçim seçicisi.", nameof(request));
            }
        }

        if (CheckUrl(request.Uri) is { } urlError)
        {
            throw new ArgumentException(urlError, nameof(request));
        }

        string? fileName = null;
        if (request.FileName is not null)
        {
            // Dizin bileşeni / ".." / boş ad sessizce kırpılmaz, açıkça reddedilir; kalan geçersiz karakterler temizlenir.
            var trimmed = request.FileName.Trim();
            if (trimmed.Length == 0 || trimmed.AsSpan().IndexOfAny('/', '\\') >= 0 || trimmed.Trim('.').Length == 0)
            {
                throw new ArgumentException("Dosya adı boş olamaz ve yol ayırıcı ya da '..' içeremez.", nameof(request));
            }

            fileName = FilenameSanitizer.Sanitize(trimmed);
            if (!request.ApplyCategory && Directory.Exists(Path.Combine(Path.GetFullPath(request.TargetFolder), fileName)))
            {
                // Motor adı klasör sayıp dosyayı o alt klasöre sunucu adıyla koyardı.
                throw new ArgumentException("Bu adda bir klasör var; başka bir dosya adı girin.", nameof(request));
            }
        }

        // Motora verilen URL her çalıştırmada aynı AbsoluteUri'dir (journal URL eşleşmesi ve (1) kaymasını önlemek için).
        var cleanUri = request.Uri;
        var folderFull = Path.GetFullPath(request.TargetFolder);
        var credential = request.Proxy.GetCredential();
        var secrets = new SecretPayload
        {
            Headers = [.. (request.Headers ?? []).Select(static h => new SecretHeader { Name = h.Key, Value = h.Value })],
            Cookie = request.Cookie,
            ProxyUser = credential?.UserName,
            ProxyPassword = credential?.Password,
        };

        string? replaceTarget = null;
        long? replaceSize = null;
        long? replaceTicks = null;
        string? replaceNote = null;
        if (request.ReplaceTarget is not null)
        {
            if (request.Media != MediaKind.File)
            {
                throw new ArgumentException("Üzerine yazma yalnız normal dosya indirmelerinde kullanılabilir.", nameof(request));
            }

            if (!IsValidReplaceTarget(request.ReplaceTarget, folderFull))
            {
                throw new ArgumentException("Üzerine yazılacak dosya yolu geçersiz ya da kayıt klasörünün dışında.", nameof(request));
            }

            if (ReplaceTargetProblem(request.ReplaceTarget) is { } targetProblem)
            {
                throw new ArgumentException(targetProblem, nameof(request));
            }

            var candidateTarget = Path.GetFullPath(request.ReplaceTarget);
            var (size, ticks) = StampOf(candidateTarget);
            if (IsReplaceTargetClaimed(candidateTarget))
            {
                replaceNote = "Aynı dosya için başka bir indirme zaten üzerine yazma bekliyor; bu indirme numaralı adla kaydedilecek, mevcut dosyaya dokunulmayacak.";
            }
            else if (request.ReplaceTargetSize is not null && (request.ReplaceTargetSize != size || request.ReplaceTargetWriteTicks != ticks))
            {
                replaceNote = "Dosya siz onayladıktan sonra değişti; üzerine yazılmadı, yeni dosya numaralı adla kaydedilecek.";
            }
            else
            {
                replaceTarget = candidateTarget;
                replaceSize = size;
                replaceTicks = ticks;
                fileName ??= Path.GetFileName(replaceTarget); // ad sunucudan farklı seçilip başka bir dosyanın yerine geçmesin
            }
        }

        var id = Guid.NewGuid();
        var entry = new Entry
        {
            Item = new DownloadItem
            {
                Id = id,
                Url = cleanUri,
                TargetFolder = folderFull,
                ApplyCategory = request.ApplyCategory,
                FileName = fileName,
                State = request.StartImmediately ? DownloadState.Queued : DownloadState.Paused,
                AddedAt = _time.GetUtcNow(),
                Connections = request.Media == MediaKind.YouTube ? 1 : request.Connections, // yt-dlp kendi bağlantılarını yönetir
                MaxBytesPerSecond = request.MaxBytesPerSecond,
                ExpectedHash = request.ExpectedHash,
                Media = request.Media,
                MaxHeight = request.Media is MediaKind.Hls or MediaKind.Dash ? request.MaxHeight : null,
                FormatSelector = request.Media == MediaKind.YouTube ? request.FormatSelector ?? YtDlpClient.BestFormatSelector : null,
                CanResume = request.Media != MediaKind.File ? true : null, // segment durumundan devam
                ReplaceTarget = replaceTarget,
                ReplaceTargetSize = replaceSize,
                ReplaceTargetWriteTicks = replaceTicks,
                ReplaceNote = replaceNote,
                AvoidSameUrlPartials = request.AllowDuplicate && request.Media == MediaKind.File,
            },
            Proxy = request.Proxy,
            UserAgent = request.UserAgent,
            HttpVersion = request.HttpVersion,
            KeepHeadersOnRedirect = request.KeepHeadersOnRedirect,
            ComputeHash = request.ComputeHash,
            ForceResume = request.ForceResume,
        };
        ApplySecrets(entry, secrets);

        var p = new Pending();
        DownloadItem current;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            foreach (var other in _entries)
            {
                if (!request.AllowDuplicate && !other.Removing && other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled)
                    && string.Equals(other.Item.Url.AbsoluteUri, cleanUri.AbsoluteUri, StringComparison.Ordinal)
                    && string.Equals(other.Item.TargetFolder, folderFull, StringComparison.OrdinalIgnoreCase))
                {
                    alreadyExisted = true;
                    return other.Item;
                }
            }

            if (entry.Item.ReplaceTarget is { } claimedTarget && _entries.Any(other => !other.Removing
                && other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled) && SamePath(other.Item.ReplaceTarget, claimedTarget)))
            {
                // Eşzamanlı Add: denetim, ekleme ile aynı kilit altında; yalnız biri hedefi alır.
                entry.Item = entry.Item with
                {
                    ReplaceTarget = null,
                    ReplaceTargetSize = null,
                    ReplaceTargetWriteTicks = null,
                    ReplaceNote = "Aynı dosya için başka bir indirme zaten üzerine yazma bekliyor; bu indirme numaralı adla kaydedilecek, mevcut dosyaya dokunulmayacak.",
                };
            }

            _entries.Add(entry);
            SetItem(entry, entry.Item, p);
            ScheduleLocked(p);
            current = entry.Item;
        }

        Complete(p);
        return current;
    }

    /// <summary>
    /// Duraklatır ve motor görevi gerçekten dönene (kilitler bırakılana) kadar bekler. Öğe resume edilemiyorsa
    /// (<see cref="DownloadItem.CanResume"/> false) ve <paramref name="allowProgressLoss"/> false ise duraklatmaz,
    /// <see cref="PauseResult.RequiresConfirmation"/> döner (ilerleme kaybolacak bilgisi).
    /// </summary>
    public async Task<PauseResult> PauseAsync(Guid id, bool allowProgressLoss = false)
    {
        var p = new Pending();
        Run? run;
        PauseResult early;
        lock (_lock)
        {
            var e = Find(id);
            if (e is null)
            {
                return PauseResult.NotFound;
            }

            run = null;
            early = PauseResult.InvalidState;
            switch (e.Item.State)
            {
                case DownloadState.Paused:
                    early = PauseResult.Paused;
                    break;
                case DownloadState.Queued:
                    SetItem(e, e.Item with { State = DownloadState.Paused }, p);
                    ScheduleLocked(p);
                    early = PauseResult.Paused;
                    break;
                case DownloadState.Starting or DownloadState.Downloading:
                    if (e.Item.CanResume == false && !allowProgressLoss)
                    {
                        early = PauseResult.RequiresConfirmation;
                        break;
                    }

                    if (e.Run is not { } startedRun)
                    {
                        break;
                    }

                    run = startedRun;
                    run.Intent = StopIntent.Pause;
                    run.ResumeAfterPause = false;
                    SetItem(e, e.Item with { State = DownloadState.Pausing }, p);
                    p.Actions.Add(() => CancelQuietly(run.Cts));
                    break;
                case DownloadState.Pausing when e.Run is { } pausingRun:
                    run = pausingRun;
                    if (run.Intent == StopIntent.Pause)
                    {
                        run.ResumeAfterPause = false; // "duraklatma bitince yeniden kuyruğa al" iptal
                    }

                    break;
            }
        }

        Complete(p);
        if (run is null)
        {
            return early;
        }

        await run.Done.Task.ConfigureAwait(false);
        lock (_lock)
        {
            return run.StoppedByPause ? PauseResult.Paused : PauseResult.InvalidState;
        }
    }

    /// <summary>
    /// Paused → Queued. <see cref="DownloadState.Pausing"/> sırasında gelirse geçersiz sayılmaz: duraklatma bitince öğe yeniden kuyruğa alınır.
    /// Kimlik bilgisi gerekiyorsa (<see cref="DownloadItem.CredentialsRequired"/>) false.
    /// </summary>
    public bool Resume(Guid id)
    {
        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is not null && TryResumeLocked(e, p);
            if (ok)
            {
                ScheduleLocked(p);
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>Failed → Queued (yeniden dene). <c>RemoteFileChanged</c>/<c>CorruptJournal</c> sonrası motor baştan başlar.</summary>
    public bool Retry(Guid id)
    {
        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is { Removing: false, Item: { State: DownloadState.Failed, CredentialsRequired: false } };
            if (ok)
            {
                SetItem(e!, e!.Item with { State = DownloadState.Queued, ErrorCode = null, ErrorMessage = null, HttpStatus = null, FinishedAt = null }, p);
                ScheduleLocked(p);
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>
    /// Failed → Queued, ama kısmi veri (.part + devam bilgisi) atılarak baştan: motor <see cref="ResumeMode.Never"/> ile çalışır.
    /// Sunucu devamı güvenle doğrulayamadığında (<see cref="BoltFetchErrorCode.ResumeNotSafe"/>) <see cref="Retry"/> aynı hatayı
    /// verirdi; bu yol o durumun "Baştan indir" eylemidir. Öğe "İndiriliyor (baştan)" olarak işaretlenir.
    /// </summary>
    public bool RestartFromScratch(Guid id)
    {
        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is { Removing: false, Item: { State: DownloadState.Failed, CredentialsRequired: false, Media: MediaKind.File } };
            if (ok)
            {
                SetItem(e!, e!.Item with
                {
                    State = DownloadState.Queued,
                    ErrorCode = null,
                    ErrorMessage = null,
                    HttpStatus = null,
                    FinishedAt = null,
                    ForceRestart = e.Item.FinalPath is not null, // yalnız hedef kesinse Never; FinalPath yoksa normal Retry gibi (hiçbir şey silinmez)
                    RestartReason = e.Item.FinalPath is not null ? RestartReason.UserRequested : e.Item.RestartReason,
                    RestartedFromScratch = e.Item.RestartedFromScratch || e.Item.FinalPath is not null,
                    PersistedBytes = e.Item.FinalPath is not null ? 0 : e.Item.PersistedBytes,
                }, p);
                ScheduleLocked(p);
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>Başlamamış/aktif/duraklatılmış öğeyi iptal eder (dosyalara dokunmaz; silmek için <see cref="RemoveAsync"/>).</summary>
    public async Task<bool> CancelAsync(Guid id)
    {
        var p = new Pending();
        Run? run = null;
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is not null && e.Item.State is not (DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled);
            if (ok)
            {
                if (e!.Run is { } r)
                {
                    run = r;
                    r.Intent = StopIntent.Cancel;
                    r.ResumeAfterPause = false;
                    SetItem(e, e.Item with { State = DownloadState.Pausing }, p);
                    p.Actions.Add(() => CancelQuietly(r.Cts));
                }
                else
                {
                    SetItem(e, e.Item with { State = DownloadState.Cancelled, FinishedAt = _time.GetUtcNow() }, p);
                    ScheduleLocked(p);
                }
            }
        }

        Complete(p);
        if (run is not null)
        {
            await run.Done.Task.ConfigureAwait(false);
        }

        return ok;
    }

    /// <summary>
    /// Öğeyi listeden kaldırır; aktifse önce durdurulur ve görev dönene kadar beklenir. <paramref name="deleteFiles"/> true ise
    /// yalnız öğenin kendi <see cref="DownloadItem.FinalPath"/> dosyaları silinir: <c>.part</c>, <c>.idm.meta</c> ve öğe tamamlanmışsa nihai dosya.
    /// </summary>
    public async Task<bool> RemoveAsync(Guid id, bool deleteFiles) => (await RemoveWithResultAsync(id, deleteFiles).ConfigureAwait(false)).Removed;

    /// <summary>
    /// <see cref="RemoveAsync"/> ile aynıdır; ayrıca silinemeyen dosyaları bildirir (<see cref="RemoveResult.FailedPaths"/>:
    /// kilitli/izinsiz dosyalar ya da başka bir indirmenin kullandığı hedef). Öğe her durumda listeden kaldırılır.
    /// </summary>
    public async Task<RemoveResult> RemoveWithResultAsync(Guid id, bool deleteFiles)
    {
        var p = new Pending();
        Run? run = null;
        lock (_lock)
        {
            var e = Find(id);
            if (e is null)
            {
                return new RemoveResult(false, []);
            }

            e.Removing = true; // devam/yeniden dene/zamanlayıcı bu öğeyi artık başlatmaz (iki kilit arasındaki yarış)
            if (e.Run is { } r)
            {
                run = r;
                r.Intent = StopIntent.Remove;
                r.ResumeAfterPause = false;
                if (e.Item.State != DownloadState.Pausing)
                {
                    SetItem(e, e.Item with { State = DownloadState.Pausing }, p);
                }

                p.Actions.Add(() => CancelQuietly(r.Cts));
            }
        }

        Complete(p);
        if (run is not null)
        {
            await run.Done.Task.ConfigureAwait(false);
        }

        DownloadItem? removed;
        bool shared;
        var p2 = new Pending();
        lock (_lock)
        {
            var e = Find(id);
            if (e is null)
            {
                return new RemoveResult(false, []); // eşzamanlı başka kaldırma
            }

            shared = SharesFinalPathWithOther(e, activeOnly: false);
            _entries.Remove(e);
            removed = e.Item;
            EnqueueEvent(() => Raise(ItemRemoved, id));
            p2.Write = true;
            ScheduleLocked(p2);
        }

        Complete(p2);
        if (deleteFiles && removed.Media == MediaKind.YouTube)
        {
            // Hedefe taşınana kadar dosyalar öğe başına hazırlık dizinindedir (FinalPath henüz yok); bu yüzden FinalPath denetiminden önce.
            return DeleteYouTubeItemFiles(removed, shared);
        }

        if (!deleteFiles || removed.FinalPath is not { } finalPath)
        {
            return new RemoveResult(true, []);
        }

        var completed = removed.State == DownloadState.Completed;
        if (removed.FileReplaced)
        {
            // Dosya sonradan başka bir indirmeyle değiştirildi: artık bu öğeye ait değil; satır kaldırılır, dosyaya dokunulmaz.
            return new RemoveResult(true, [], File.Exists(PathHelper.ToLongPath(finalPath)) ? [finalPath] : [], FileReplacedReason);
        }

        if (shared)
        {
            // Başka bir öğe aynı FinalPath'e başvuruyorsa (elle düzenlenmiş/bozuk kuyruk dosyası) hiçbir şey silinmez; kullanıcıya bildirilir.
            return new RemoveResult(true, [], ExistingCandidates(finalPath, completed), SharedPathReason);
        }

        var (failed, skipped) = removed.Media switch
        {
            MediaKind.Hls => DeleteHlsItemFiles(finalPath, removed.Url, removed.Id, completed),
            MediaKind.Dash => DeleteDashItemFiles(finalPath, removed.Url, removed.Id, completed),
            _ => DeleteItemFiles(finalPath, removed.Url, completed),
        };
        return new RemoveResult(true, failed, skipped, skipped.Count > 0 ? OtherDownloadReason : null);
    }

    /// <summary>Öğeyi sıra listesinde verilen konuma taşır (0 tabanlı, sınırlara kırpılır).</summary>
    public bool Move(Guid id, int index)
    {
        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is not null;
            if (ok)
            {
                _entries.Remove(e!);
                _entries.Insert(Math.Clamp(index, 0, _entries.Count), e!);
                SetItem(e!, e!.Item, p);
                ScheduleLocked(p);
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>
    /// Öğenin istenen bağlantı sayısı. Aktifse hemen uygulanır, ancak host bütçesinin kalanıyla kırpılır
    /// (aynı host'taki diğer aktif indirmelerin payı düşüldükten sonra).
    /// </summary>
    public bool SetConnections(Guid id, int connections)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(connections, 1);
        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is not null;
            if (ok)
            {
                var item = e!.Item with { Connections = connections };
                if (e.Run is { Intent: StopIntent.None, FixedShare: false } run)
                {
                    var allowed = Math.Max(1, Math.Min(Math.Min(connections, _ceiling), _hostBudget - UsedBudgetLocked(run.HostKey, except: run)));
                    run.Granted = allowed;
                    item = item with { GrantedConnections = allowed };
                    run.Control.SetConnections(allowed);
                }

                SetItem(e, item, p);
                ScheduleLocked(p);
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>Öğe başına hız sınırı (bayt/sn); null = sınırsız. Çalışırken uygulanır.</summary>
    public bool SetMaxSpeed(Guid id, long? bytesPerSecond)
    {
        if (bytesPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytesPerSecond), "Hız pozitif olmalı; sınırsız için null verin.");
        }

        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is not null;
            if (ok)
            {
                SetItem(e!, e!.Item with { MaxBytesPerSecond = bytesPerSecond }, p);
                if (e.Run is { } run)
                {
                    var control = run.Control;
                    p.Actions.Add(() => control.SetMaxSpeed(bytesPerSecond));
                    if (run.HlsBucket is { } bucket)
                    {
                        p.Actions.Add(() => bucket.SetRate(bytesPerSecond));
                    }
                }
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>Tüm indirmeler için tek küresel hız sınırı (bayt/sn); null = sınırsız. Çalışırken çağrılabilir.</summary>
    public void SetGlobalSpeedLimit(long? bytesPerSecond)
    {
        if (bytesPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytesPerSecond), "Hız pozitif olmalı; sınırsız için null verin.");
        }

        _globalBucket.SetRate(bytesPerSecond);
    }

    public void SetMaxConcurrentDownloads(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        var p = new Pending();
        lock (_lock)
        {
            _maxConcurrent = value;
            ScheduleLocked(p);
        }

        Complete(p);
    }

    public void SetHostConnectionBudget(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        var p = new Pending();
        lock (_lock)
        {
            _hostBudget = value; // düşürme sürmekte olan bağlantıları kesmez; yeni başlayanlar yeni bütçeye göre alır
            ScheduleLocked(p);
        }

        Complete(p);
    }

    /// <summary>Tüm Queued/aktif öğeleri duraklatır. Onay gerektirenler (resume edilemeyen) <paramref name="allowProgressLoss"/> false iken atlanır ve döndürülür.</summary>
    public async Task<IReadOnlyList<Guid>> PauseAllAsync(bool allowProgressLoss = false)
    {
        var ids = Items.Where(static i => i.State is DownloadState.Queued or DownloadState.Starting or DownloadState.Downloading).Select(static i => i.Id).ToList();
        var needConfirm = new List<Guid>();
        foreach (var id in ids)
        {
            if (await PauseAsync(id, allowProgressLoss).ConfigureAwait(false) == PauseResult.RequiresConfirmation)
            {
                needConfirm.Add(id);
            }
        }

        return needConfirm;
    }

    /// <summary>Paused öğelerin hepsini sıraya alır; kabul edilen sayıyı döndürür.</summary>
    public int ResumeAll() => Items.Where(static i => i.State == DownloadState.Paused).Count(i => Resume(i.Id));

    /// <summary>
    /// Geri yüklenemeyen ya da değiştirilmek istenen kimlik bilgilerini (başlık/cookie/proxy) yeniden verir;
    /// <see cref="DownloadItem.CredentialsRequired"/> temizlenir.
    /// </summary>
    public bool SetCredentials(Guid id, IReadOnlyList<KeyValuePair<string, string>> headers, string? cookie, ProxySettings proxy)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(proxy);
        var credential = proxy.GetCredential();
        var p = new Pending();
        bool ok;
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            var e = Find(id);
            ok = e is not null && e.Run is null;
            if (ok)
            {
                ApplySecrets(e!, new SecretPayload
                {
                    Headers = [.. headers.Select(static h => new SecretHeader { Name = h.Key, Value = h.Value })],
                    Cookie = cookie,
                    ProxyUser = credential?.UserName,
                    ProxyPassword = credential?.Password,
                });
                e!.Proxy = proxy;
                SetItem(e, e.Item with { CredentialsRequired = false }, p);
            }
        }

        Complete(p);
        return ok;
    }

    /// <summary>Bekleyen kuyruk dosyası yazımlarının bitmesini bekler (kapanış/test).</summary>
    public Task FlushAsync()
    {
        lock (_writeGate)
        {
            return _writeLoop;
        }
    }

    /// <summary>
    /// Tüm aktif indirmeleri temizce duraklatır, <see cref="DownloadState.Pausing"/> bitene (görevler dönene) kadar bekler
    /// ve kuyruk dosyasını son kez yazar.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
        {
            _disposeTask ??= DisposeCoreAsync(); // eşzamanlı ikinci çağrı aynı görevi bekler
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        var p = new Pending();
        List<Run> runs = [];
        lock (_lock)
        {
            _disposing = true;
            foreach (var e in _entries)
            {
                if (e.Run is { } run)
                {
                    runs.Add(run);
                    if (run.Intent == StopIntent.None)
                    {
                        run.Intent = StopIntent.Pause;
                        SetItem(e, e.Item with { State = DownloadState.Pausing }, p);
                    }

                    run.ResumeAfterPause = false;
                    p.Actions.Add(() => CancelQuietly(run.Cts));
                }
            }
        }

        Complete(p);
        foreach (var run in runs)
        {
            await run.Done.Task.ConfigureAwait(false);
        }

        try
        {
            await FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _lastPersistError, ex);
        }

        try
        {
            WriteQueueFile(); // son yazım bekleyen döngüye bağlı değil
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _lastPersistError, ex);
        }
    }

    // ---- iç yardımcılar (kilit altında) ----

    private Entry? Find(Guid id)
    {
        foreach (var e in _entries)
        {
            if (e.Item.Id == id)
            {
                return e;
            }
        }

        return null;
    }

    private void SetItem(Entry e, DownloadItem item, Pending p)
    {
        e.Item = item;
        EnqueueEvent(() => Raise(ItemChanged, item));
        p.Write = true;
    }

    private bool TryResumeLocked(Entry e, Pending p)
    {
        if (e.Removing)
        {
            return false;
        }

        switch (e.Item.State)
        {
            case DownloadState.Paused when !e.Item.CredentialsRequired:
                SetItem(e, QueuedItem(e.Item), p);
                return true;
            case DownloadState.Pausing when e.Run is { Intent: StopIntent.Pause } run:
                run.ResumeAfterPause = true;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Paused → Queued. Resume edilemeyen, başlamış öğe baştan başlayacağı için bu açıkça işaretlenir.</summary>
    private static DownloadItem QueuedItem(DownloadItem item)
    {
        var restart = item.CanResume == false && item.FinalPath is not null;
        return item with
        {
            State = DownloadState.Queued,
            ErrorCode = null,
            ErrorMessage = null,
            HttpStatus = null,
            RestartedFromScratch = item.RestartedFromScratch || restart,
            PersistedBytes = restart ? 0 : item.PersistedBytes,
        };
    }

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null
        && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Başka bir öğe (yalnız aktif olanlar ya da hepsi) aynı <c>FinalPath</c>'e başvuruyor mu.</summary>
    private bool SharesFinalPathWithOther(Entry e, bool activeOnly)
    {
        if (e.Item.FinalPath is null)
        {
            return false;
        }

        foreach (var other in _entries)
        {
            if (!ReferenceEquals(other, e) && (!activeOnly || other.Run is not null) && SamePath(other.Item.FinalPath, e.Item.FinalPath))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <see cref="Add(AddDownloadRequest)"/> ve <see cref="ChangeUrlAsync"/> ortak URL kuralı: http/https mutlak adres, kullanıcı bilgisi yok.
    /// Geçerliyse null, değilse hata iletisi.
    /// </summary>
    private static string? CheckUrl(Uri uri)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "URL http:// veya https:// ile başlayan mutlak bir adres olmalı.";
        }

        if (uri.UserInfo.Length > 0)
        {
            // Motor URL'deki user:pass'i hiç göndermez; üstelik journal'a düz yazılırdı. Açıkça reddedilir.
            return "URL içinde kullanıcı adı/parola desteklenmiyor; Authorization başlığı kullanın.";
        }

        return null;
    }

    private static string HostKeyOf(Uri url) => $"{url.IdnHost.ToLowerInvariant()}:{url.Port}";

    private int UsedBudgetLocked(string hostKey, Run? except)
    {
        var used = 0;
        foreach (var e in _entries)
        {
            if (e.Run is { } r && !ReferenceEquals(r, except) && r.HostKey == hostKey)
            {
                used += r.Granted;
            }
        }

        return used;
    }

    /// <summary>
    /// Zamanlayıcı (kilit altında). Başlatılacak öğeler <paramref name="p"/>'ye eklenir; görev kilit dışında başlar.
    /// Host bütçesi doluysa çalışanlardan birer bağlantı kalacak şekilde pay alınabilir. Bu da yetmiyorsa
    /// öğe bekler ama sıradaki başka host'a ait öğeler başlayabilir.
    /// </summary>
    private void ScheduleLocked(Pending p)
    {
        if (!_started || _disposing)
        {
            return;
        }

        var active = 0;
        foreach (var e in _entries)
        {
            if (e.Run is not null)
            {
                active++;
            }
        }

        foreach (var e in _entries)
        {
            if (active >= _maxConcurrent)
            {
                break;
            }

            if (e.Item.State != DownloadState.Queued || e.Run is not null || e.Item.CredentialsRequired || e.ChangingUrl || e.Removing)
            {
                continue;
            }

            if (SharesFinalPathWithOther(e, activeOnly: true))
            {
                continue; // aynı FinalPath'i kullanan başka öğe çalışıyor: aynı .part'ı paylaşıp çakışmasınlar
            }

            var hostKey = HostKeyOf(e.Item.Url);
            var remaining = _hostBudget - UsedBudgetLocked(hostKey, except: null);
            if (remaining <= 0 && _hostBudget > 1)
            {
                remaining += ReclaimHostBudgetLocked(hostKey, p);
            }

            if (remaining <= 0)
            {
                continue;
            }

            var granted = Math.Min(Math.Min(e.Item.Connections, remaining), _ceiling);
            var control = new DownloadControl();
            control.SetConnections(granted);
            if (e.Item.MaxBytesPerSecond is { } speed)
            {
                control.SetMaxSpeed(speed);
            }

            var run = new Run
            {
                Cts = new CancellationTokenSource(), Control = control, HostKey = hostKey, Granted = granted, FixedShare = e.Item.Media != MediaKind.File,
            };
            e.Run = run;
            control.TargetSelected += info => OnTargetSelected(e, run, info);
            control.ProbeStatus += info => OnProbeStatus(e, run, info);
            control.WaitStatus += text => OnWaitStatus(e, run, text);
            SetItem(e, e.Item with { State = DownloadState.Starting, GrantedConnections = granted }, p);
            p.Starts.Add((e, run));
            active++;
        }

        // Bütçesi daralıp az bağlantıyla başlamış öğeler, bütçe boşalınca istedikleri sayıya yükseltilir.
        foreach (var e in _entries)
        {
            if (e.Run is not { Intent: StopIntent.None, FixedShare: false } run || e.Item.State is not (DownloadState.Starting or DownloadState.Downloading))
            {
                continue;
            }

            var want = Math.Min(Math.Min(e.Item.Connections, _ceiling), run.Granted + Math.Max(0, _hostBudget - UsedBudgetLocked(run.HostKey, except: null)));
            if (want > run.Granted)
            {
                SetGrantedLocked(e, run, want, p);
            }
        }
    }

    private int ReclaimHostBudgetLocked(string hostKey, Pending p)
    {
        var hostRuns = _entries.Where(e => e.Run?.HostKey == hostKey).ToArray();
        if (hostRuns.Length >= _hostBudget)
        {
            return 0; // Her çalışan en az bir yuva tutar.
        }

        var fairShare = Math.Max(1, _hostBudget / (hostRuns.Length + 1));
        var reclaimed = 0;
        foreach (var e in hostRuns)
        {
            var run = e.Run!;
            if (run.Granted > fairShare && !run.FixedShare)
            {
                reclaimed += run.Granted - fairShare;
                SetGrantedLocked(e, run, fairShare, p);
            }
        }

        return reclaimed;
    }

    private void SetGrantedLocked(Entry e, Run run, int granted, Pending p)
    {
        run.Granted = granted;
        // Kontrole de kilit altında uygula: eşzamanlı bir zamanlama eski bir payı sonradan geri yüklemesin.
        run.Control.SetConnections(granted);
        SetItem(e, e.Item with { GrantedConnections = granted }, p);
    }

    private static void CancelQuietly(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Kilit DIŞINDA: olayları tetikler, görevleri başlatır, eylemleri yürütür ve yazımı ister.</summary>
    private void Complete(Pending p)
    {
        DrainEvents();
        foreach (var action in p.Actions)
        {
            action();
        }

        if (p.Write)
        {
            RequestWrite();
        }

        foreach (var (entry, run) in p.Starts)
        {
            _ = Task.Run(() => RunAsync(entry, run));
        }
    }

    /// <summary>
    /// Olaylar geçişlerle aynı sırada (kilit altında kuyruğa alınır) ve tek seferde tek iş parçacığında teslim edilir; böylece öğe başına
    /// sıra bozulmaz. İşleyici yöneticiyi yeniden çağırırsa kilitlenme olmaz (kuyruğa eklenir, çalışan boşaltıcı teslim eder).
    /// </summary>
    private void EnqueueEvent(Action action)
    {
        lock (_eventGate)
        {
            _events.Enqueue(action);
        }
    }

    private void DrainEvents()
    {
        lock (_eventGate)
        {
            if (_draining)
            {
                return;
            }

            _draining = true;
        }

        while (true)
        {
            Action? next;
            lock (_eventGate)
            {
                if (!_events.TryDequeue(out next))
                {
                    _draining = false;
                    return;
                }
            }

            next();
        }
    }

    private static void Raise<T>(Action<T>? handler, T arg)
    {
        if (handler is null)
        {
            return;
        }

        foreach (var d in handler.GetInvocationList())
        {
            try
            {
                ((Action<T>)d)(arg);
            }
            catch (Exception)
            {
                // Abone hatası yöneticinin durumunu bozmamalı.
            }
        }
    }
}
