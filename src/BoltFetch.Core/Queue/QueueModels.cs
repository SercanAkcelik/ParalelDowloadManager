using BoltFetch.Media;
using BoltFetch.Models;
using BoltFetch.Telemetry;

namespace BoltFetch.Queue;

/// <summary>Kuyruk öğesinin durumu. <c>Queued → Starting → Downloading → (Pausing → Paused) | Completed | Failed | Cancelled</c>.</summary>
public enum DownloadState
{
    Queued = 0,
    Starting,
    Downloading,

    /// <summary>Duraklatma istendi; motor görevi gerçekten dönene (kilitler bırakılana) kadar sürer.</summary>
    Pausing,
    Paused,
    Completed,
    Failed,
    Cancelled,
}

/// <summary><see cref="DownloadManager.PauseAsync"/> sonucu.</summary>
public enum PauseResult
{
    /// <summary>Öğe duraklatıldı (görev dönene kadar beklendi).</summary>
    Paused,

    /// <summary>Öğe resume edilemiyor (<see cref="DownloadItem.CanResume"/> false): duraklatma ilerlemeyi kaybettirir. <c>allowProgressLoss: true</c> ile yeniden çağırın.</summary>
    RequiresConfirmation,

    /// <summary>Öğe bu durumda duraklatılamaz (tamamlandı/başarısız/iptal) ya da duraklatma istenirken bitti.</summary>
    InvalidState,

    NotFound,
}

/// <summary>
/// Kuyruğa eklenecek indirme. Başlıklar, cookie, proxy kimlik bilgisi ve URL'deki kullanıcı bilgisi hassastır:
/// kuyruk dosyasına yalnız <see cref="ISecretProtector"/> ile korunarak yazılır.
/// </summary>
public sealed class AddDownloadRequest
{
    public required Uri Uri { get; init; }

    /// <summary>Hedef klasör (yoksa oluşturulur).</summary>
    public required string TargetFolder { get; init; }

    /// <summary>İlk hedef seçilirken kategoriye göre alt klasör kullanmaya izin verir.</summary>
    public bool ApplyCategory { get; init; }

    public int Connections { get; init; } = 8;

    /// <summary>İsteğe bağlı dosya adı (dizin bileşeni içermez; <see cref="Storage.FilenameSanitizer"/> ile temizlenir). null → ad probe/başlıklardan seçilir.</summary>
    public string? FileName { get; init; }

    public long? MaxBytesPerSecond { get; init; }

    /// <summary>Beklenen özet (bkz. <see cref="DownloadRequest.ExpectedHash"/>).</summary>
    public string? ExpectedHash { get; init; }

    public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];

    public string? Cookie { get; init; }

    public ProxySettings Proxy { get; init; } = ProxySettings.System;

    public string? UserAgent { get; init; }

    public HttpVersionPreference HttpVersion { get; init; } = HttpVersionPreference.Http2;

    public bool KeepHeadersOnRedirect { get; init; }

    public bool ComputeHash { get; init; }

    public bool ForceResume { get; init; }

    /// <summary>true (varsayılan): <see cref="DownloadState.Queued"/>; false: <see cref="DownloadState.Paused"/> olarak eklenir.</summary>
    public bool StartImmediately { get; init; } = true;

    /// <summary>İndirme türü; <see cref="MediaKind.Hls"/> ise adres bir .m3u8 listesi, <see cref="MediaKind.Dash"/> ise bir .mpd bildirimidir (segmentler birleştirilir).</summary>
    public MediaKind Media { get; init; } = MediaKind.File;

    /// <summary>
    /// true: aynı adres + klasörde bitmemiş öğe olsa bile yeni öğe eklenir ("numaralandırılmış adla yeni indirme"); yeni öğe, o öğenin
    /// bitmemiş dosyasına bağlanmaz, yeni numaralı ad seçer. Varsayılan false (mevcut öğe döner).
    /// </summary>
    public bool AllowDuplicate { get; init; }

    /// <summary>
    /// Yalnız <see cref="MediaKind.File"/>: indirme başarıyla bitince bu mevcut dosyanın yerine geçer ("üzerine yaz"). Tam yol olmalı ve
    /// <see cref="TargetFolder"/> içinde kalmalı. İndirme bugünkü gibi benzersiz adla yapılır; mevcut dosya yalnız tamamlanınca değiştirilir.
    /// </summary>
    public string? ReplaceTarget { get; init; }

    /// <summary>Onay anında hedef dosyanın boyutu (null: yok). Taşımadan hemen önce yeniden okunur; değiştiyse taşıma yapılmaz.</summary>
    public long? ReplaceTargetSize { get; init; }

    /// <summary>Onay anında hedef dosyanın son yazma zamanı (UTC ticks).</summary>
    public long? ReplaceTargetWriteTicks { get; init; }

    /// <summary>HLS/DASH yükseklik sınırı (örn. 720); null = en yüksek. Yalnız akış türleri için.</summary>
    public int? MaxHeight { get; init; }

    /// <summary>
    /// Yalnız <see cref="MediaKind.YouTube"/>: yt-dlp biçim seçicisi (<c>-f</c>); boş/null → <see cref="Media.YtDlp.YtDlpClient.BestFormatSelector"/>.
    /// Geçersiz (denetim karakteri, <c>-</c> ile başlayan, çok uzun) seçici <see cref="DownloadManager.Add(AddDownloadRequest)"/> içinde reddedilir.
    /// </summary>
    public string? FormatSelector { get; init; }

    /// <summary>
    /// Bu isteğin kopyası; yalnız başlıklar (ör. Referer) ve cookie değiştirilir. Tarayıcıdan gelen referer/cookie'yi
    /// (kullanıcının Ekle penceresinde oluşturduğu) isteğe eklemek için; başka bir alan eklenirse burada da kopyalanmalı.
    /// </summary>
    public AddDownloadRequest WithSecrets(IReadOnlyList<KeyValuePair<string, string>> headers, string? cookie, string? fileName = null) =>
        new()
        {
            Uri = Uri,
            TargetFolder = TargetFolder,
            ApplyCategory = ApplyCategory,
            Connections = Connections,
            FileName = fileName ?? FileName,
            MaxBytesPerSecond = MaxBytesPerSecond,
            ExpectedHash = ExpectedHash,
            Headers = headers,
            Cookie = cookie,
            Proxy = Proxy,
            UserAgent = UserAgent,
            HttpVersion = HttpVersion,
            KeepHeadersOnRedirect = KeepHeadersOnRedirect,
            ComputeHash = ComputeHash,
            ForceResume = ForceResume,
            StartImmediately = StartImmediately,
            Media = Media,
            AllowDuplicate = AllowDuplicate,
            ReplaceTarget = ReplaceTarget,
            ReplaceTargetSize = ReplaceTargetSize,
            ReplaceTargetWriteTicks = ReplaceTargetWriteTicks,
            MaxHeight = MaxHeight,
            FormatSelector = FormatSelector,
        };
}

/// <summary>
/// Kuyruk öğesinin değişmez anlık görüntüsü (olaylarla iş parçacığı güvenle taşınır). Hassas veriler burada yoktur.
/// </summary>
public sealed record DownloadItem
{
    public required Guid Id { get; init; }

    /// <summary>Kullanıcı bilgisi içermeyen URL.</summary>
    public required Uri Url { get; init; }

    public required string TargetFolder { get; init; }

    /// <summary>İlk hedef seçilirken kategoriye göre alt klasör kullanmaya izin verir.</summary>
    public bool ApplyCategory { get; init; }

    /// <summary>Kullanıcının istediği dosya adı (yoksa null; ad motor tarafından seçilir).</summary>
    public string? FileName { get; init; }

    /// <summary>Motorun seçtiği nihai yol (<c>TargetSelected</c> anında yazılır); henüz seçilmediyse null.</summary>
    public string? FinalPath { get; init; }

    public long? TotalBytes { get; init; }

    public DownloadState State { get; init; }

    public BoltFetchErrorCode? ErrorCode { get; init; }

    public string? ErrorMessage { get; init; }

    /// <summary>Hata <see cref="BoltFetchErrorCode.HttpStatus"/> ise sunucunun HTTP durum kodu (yoksa null).</summary>
    public int? HttpStatus { get; init; }

    public DateTimeOffset AddedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>İstenen en çok bağlantı (kullanıcı değeri).</summary>
    public int Connections { get; init; } = 8;

    /// <summary>Host bütçesi sonrası şu an verilen bağlantı sınırı (aktif değilse null).</summary>
    public int? GrantedConnections { get; init; }

    public long? MaxBytesPerSecond { get; init; }

    public string? ExpectedHash { get; init; }

    /// <summary>Probe'a göre resume edilebilir mi; bilinmiyorsa null.</summary>
    public bool? CanResume { get; init; }

    /// <summary>
    /// Yönlendirmeler sonrası nihai URL (<c>TargetSelected</c> anında dolar). Yalnız bellekte tutulur, <c>queue.json</c>'a YAZILMAZ
    /// (imzalı/tokenli yönlendirme adresleri olabilir); yeniden başlatmada null olur.
    /// </summary>
    public Uri? FinalUrl { get; init; }

    /// <summary>Resume için kullanılan doğrulayıcı türü (<c>TargetSelected</c> anında dolar); bilinmiyorsa null.</summary>
    public ResumeValidatorKind? ValidatorKind { get; init; }

    /// <summary>Diske yazılmış bayt (son bilinen).</summary>
    public long PersistedBytes { get; init; }

    /// <summary>
    /// Resume edilemeyen öğe duraklatılıp devam ettirildiği için ya da sunucu devamdaki probe'da Range desteğini bildirmediği için
    /// indirme baştan başladı.
    /// </summary>
    public bool RestartedFromScratch { get; init; }

    /// <summary>
    /// Başlıyor durumunda kullanıcıya gösterilen geçici ayrıntı (ör. "Sunucuya bağlanılıyor (deneme 2/3)…"). Yalnız bellekte tutulur,
    /// <c>queue.json</c>'a YAZILMAZ; hedef seçilince ya da çalışma bitince temizlenir.
    /// </summary>
    public string? StatusNote { get; init; }

    /// <summary>
    /// Kullanıcı "Baştan indir" dedi: sonraki çalışma <see cref="FinalPath"/> henüz kayıtlı olmasa da <c>ResumeMode.Never</c> ile başlar
    /// (eski journal/.part kilit altında doğrulanan hedefte silinir). Yalnız bellekte; hedef seçilince ya da çalışma bitince temizlenir.
    /// </summary>
    public bool ForceRestart { get; init; }

    /// <summary>Baştan başlamanın nedeni (araç ipucu için); yalnız bellekte.</summary>
    public RestartReason RestartReason { get; init; }

    /// <summary>Kimlik bilgileri (başlık/cookie/proxy) geri yüklenemedi; <see cref="DownloadManager.SetCredentials"/> ile yeniden verilmeli.</summary>
    public bool CredentialsRequired { get; init; }

    /// <summary>Tamamlandıysa hesaplanan özet.</summary>
    public string? Hash { get; init; }

    /// <summary>İndirme türü (eski kuyruk dosyalarında <see cref="MediaKind.File"/>).</summary>
    public MediaKind Media { get; init; }

    /// <summary>HLS/DASH yükseklik sınırı; null = en yüksek.</summary>
    public int? MaxHeight { get; init; }

    /// <summary>Yalnız <see cref="MediaKind.YouTube"/>: yt-dlp biçim seçicisi; diğer türlerde null.</summary>
    public string? FormatSelector { get; init; }

    /// <summary>
    /// Yalnız YouTube: hazırlık dizininden hedefe taşıma BAŞLAMADAN önce kalıcı yazılan hedef yol ("taşınıyor" işareti). Taşıma ile
    /// <see cref="DownloadState.Completed"/> kaydı arasında kesinti olursa devamda hazırlıkta çıktı yoksa ve bu dosya varsa yeniden indirilmez.
    /// </summary>
    public string? PendingFinalPath { get; init; }

    /// <summary>
    /// Yalnız dosya indirmesi: tamamlanınca yerine geçilecek mevcut dosya ("üzerine yaz"); bitince/işlem sonunda null olur.
    /// Bu dosya indirme bitene kadar değiştirilmez.
    /// </summary>
    public string? ReplaceTarget { get; init; }

    /// <summary>Onay anında hedefin boyutu / son yazma zamanı (bkz. <see cref="AddDownloadRequest.ReplaceTargetSize"/>).</summary>
    public long? ReplaceTargetSize { get; init; }

    public long? ReplaceTargetWriteTicks { get; init; }

    /// <summary>
    /// "Değiştirmeye hazır" kaydı: motor indirmeyi (ve istenen hash doğrulamasını) bitirdikten sonra, taşımadan ÖNCE kuyruk dosyasına eşzamanlı yazılır.
    /// Kaynak (numaralı) dosyanın yolu, boyutu ve son yazma zamanı. Yalnız bu kayıtla ve birebir eşleşen dosyayla kurtarma taşıma yapar.
    /// </summary>
    public string? ReplaceSourcePath { get; init; }

    /// <summary>
    /// Bu öğenin dosyası sonradan başka bir indirmeyle "üzerine yaz" ile değiştirildi: dosya artık bu öğeye ait değildir.
    /// "Dosyayla birlikte sil" dosyayı silmez (yalnız satırı kaldırır); göster/aç çalışmaya devam eder.
    /// </summary>
    public bool FileReplaced { get; init; }

    public long? ReplaceSourceSize { get; init; }

    public long? ReplaceSourceTicks { get; init; }

    /// <summary>Kasıtlı ikinci indirme: ilk hedef seçiminde aynı adresin bitmemiş dosyasına bağlanmaz.</summary>
    public bool AvoidSameUrlPartials { get; init; }

    /// <summary>Tamamlanan indirmenin üzerine yazma denemesi başarısız olduysa kullanıcıya açıklama (dosya numaralı adla kaldı); aksi halde null.</summary>
    public string? ReplaceNote { get; init; }

    /// <summary>
    /// Faz 28.6: önceki oturumdan kalan tamamlanmış indirme; arayüzde ana liste yerine "Geçmiş"te gösterilir. Açılışta bir kez
    /// işaretlenir (yalnız <see cref="DownloadState.Completed"/>); yinelenen denetimi (Faz 25) bu kayıtları yine görür.
    /// </summary>
    public bool Archived { get; init; }

    public bool IsActive => State is DownloadState.Starting or DownloadState.Downloading or DownloadState.Pausing;
}

/// <summary><see cref="DownloadManager.RemoveWithResultAsync"/> sonucu.</summary>
/// <param name="Removed">Öğe listeden kaldırıldı (öğe yoksa false).</param>
/// <param name="FailedPaths">Silinmesi istenen ama silinemeyen dosyalar (kilitli, izin yok vb.).</param>
/// <param name="SkippedPaths">Silinmesi istendi ama başka bir indirmeye ait olabileceği için bilerek silinmeyen, diskte var olan dosyalar.</param>
/// <param name="SkippedReason">Atlama nedeni (kısa Türkçe metin); <paramref name="SkippedPaths"/> boşsa null.</param>
public sealed record RemoveResult(bool Removed, IReadOnlyList<string> FailedPaths, IReadOnlyList<string>? SkippedPaths = null, string? SkippedReason = null)
{
    public IReadOnlyList<string> SkippedPaths { get; init; } = SkippedPaths ?? [];
}

/// <summary><see cref="DownloadManager.ItemProgress"/> verisi.</summary>
public sealed record ItemProgressEventArgs(Guid Id, DownloadProgress Progress);

/// <summary>Yöneticinin bağımlılıkları ve ayarları (testler hepsini geçersiz kılar).</summary>
/// <summary><see cref="DownloadItem.RestartedFromScratch"/> nedeni (yalnız bellekte).</summary>
public enum RestartReason
{
    None,

    /// <summary>Sunucu devamdaki probe'da Range desteğini bildirmedi.</summary>
    RangeLost,

    /// <summary>Kullanıcı "Baştan indir" eylemini seçti.</summary>
    UserRequested,
}

public sealed class DownloadManagerOptions
{
    /// <summary>Kuyruk dosyası; null → <c>%LOCALAPPDATA%\BoltFetch\queue.json</c>.</summary>
    public string? QueueFilePath { get; init; }

    /// <summary>
    /// Motor ayarlarını üretir; verilen küresel kova <see cref="Engine.DownloadEngineOptions.SharedBucket"/> olarak ayarlanmalıdır
    /// (null → varsayılan ayarlar + küresel kova). Motora yöneticinin <see cref="TimeProvider"/> değeri verilmemelidir.
    /// </summary>
    public Func<Throttling.SharedTokenBucket, Engine.DownloadEngineOptions>? EngineOptionsFactory { get; init; }

    /// <summary>Yöneticinin kendi zamanı (kuyruk zaman damgaları, ilerleme yazım debounce'u, .bad adı). Motora VERİLMEZ.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Sırları koruyan sağlayıcı. null → <see cref="SecretProtector.CreateDefault"/>; o da yoksa sırlar kaydedilmez.</summary>
    public ISecretProtector? SecretProtector { get; init; }

    /// <summary>true ise <see cref="SecretProtector"/> null olsa bile varsayılan seçilmez (korumasız mod testi).</summary>
    public bool DisableDefaultSecretProtector { get; init; }

    public int MaxConcurrentDownloads { get; init; } = 3;

    /// <summary>Aynı host'a (IdnHost + port) giden aktif indirmelerin toplam bağlantı bütçesi.</summary>
    public int HostConnectionBudget { get; init; } = 8;

    /// <summary>Küresel hız sınırı başlangıç değeri (bayt/sn); null = sınırsız.</summary>
    public long? GlobalMaxBytesPerSecond { get; init; }

    /// <summary>İlerleme baytlarının kuyruk dosyasına en sık yazılma aralığı.</summary>
    public TimeSpan ProgressPersistInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>ffmpeg süreci çalıştırıcısı (ses+görüntü birleştirme); null → gerçek süreç. Testler sahtesini verir.</summary>
    public Media.Tools.IProcessRunner? ProcessRunner { get; init; }

    /// <summary>ffmpeg.exe bulucu (ayar yolu → bulunan yol); null → <see cref="Media.Tools.FfmpegLocator.Find"/>. Testler kendi bulucusunu verir.</summary>
    public Func<string?, string?>? FindFfmpeg { get; init; }

    /// <summary>yt-dlp süreci çalıştırıcısı (YouTube öğeleri); null → gerçek süreç. Testler sahtesini verir.</summary>
    public Media.YtDlp.IStreamingProcessRunner? YtDlpRunner { get; init; }

    /// <summary>yt-dlp.exe bulucu (ayar yolu → bulunan yol); null → <see cref="Media.YtDlp.YtDlpLocator.Find"/>. Testler kendi bulucusunu verir.</summary>
    public Func<string?, string?>? FindYtDlp { get; init; }
}
