namespace Pdm;

/// <summary>Hata sonrası kullanıcıya önerilen eylem (arayüz bunu bir komuta bağlar).</summary>
public enum SuggestedAction
{
    /// <summary>Yapılabilecek bir şey yok; yalnız bilgi.</summary>
    None = 0,

    /// <summary>Aynı ayarlarla yeniden dene.</summary>
    Retry,

    /// <summary>Daha az bağlantıyla devam et.</summary>
    RetryWithFewerConnections,

    /// <summary>Kısmi dosyayı atıp baştan indir (motor bu kodlarda zaten baştan başlar).</summary>
    RestartFromScratch,

    /// <summary>Daha sonra devam et (sunucu/ağ sorunu).</summary>
    ResumeLater,

    /// <summary>Diskte yer aç, sonra devam et.</summary>
    FreeDiskSpace,

    /// <summary>Başka bir klasör/dosya adı seç.</summary>
    ChooseOtherFolder,

    /// <summary>Ayarları (proxy, HTTP sürümü) kontrol et.</summary>
    CheckSettings,

    /// <summary>Adresi kontrol et (silip yeniden ekle).</summary>
    CheckUrl,

    /// <summary>Kimlik bilgisini yeniden gir.</summary>
    ReenterCredentials,

    /// <summary>ffmpeg'i (kullanıcı onayıyla) kur ya da yolunu ayarla.</summary>
    InstallTool,

    /// <summary>yt-dlp'yi (kullanıcı onayıyla) kur.</summary>
    InstallYtDlp,
}

/// <summary>Bir hata koduna karşılık gelen kullanıcı dostu açıklama.</summary>
/// <param name="Message">Kısa Türkçe mesaj.</param>
/// <param name="Detail">İsteğe bağlı ek açıklama (ör. HTTP durum koduna göre).</param>
/// <param name="Action">Önerilen eylem.</param>
/// <param name="ActionLabel">Eylem düğmesinin metni; eylem <see cref="SuggestedAction.None"/> ise boş.</param>
public sealed record ErrorInfo(string Message, string? Detail, SuggestedAction Action, string ActionLabel);

#pragma warning disable CS8524 // Bilerek '_' dalı yok: yeni enum değeri CS8509 ile derlemeyi durdurur (tanımsız sayısal değerler için fırlatma kabul edilir).

/// <summary><see cref="PdmErrorCode"/> → Türkçe mesaj + önerilen eylem eşlemesi (saf tablo; yeni kod eklenince derleme uyarır).</summary>
public static class ErrorCatalog
{
    public static ErrorInfo Get(PdmErrorCode code) => Get(code, null);

    /// <param name="code">Hata kodu.</param>
    /// <param name="httpStatus">Varsa HTTP durum kodu (yalnız <see cref="PdmErrorCode.HttpStatus"/> için ek metin üretir).</param>
    public static ErrorInfo Get(PdmErrorCode code, int? httpStatus)
    {
        if (!Enum.IsDefined(code))
        {
            code = PdmErrorCode.Unknown; // tanımsız sayısal değer (bozuk kuyruk dosyası vb.)
        }

        var (message, detail, action) = Lookup(code, httpStatus);
        return new ErrorInfo(message, detail, action, LabelOf(action));
    }

    /// <summary>Eylem düğmesinin Türkçe metni.</summary>
    public static string LabelOf(SuggestedAction action) => action switch
    {
        SuggestedAction.None => string.Empty,
        SuggestedAction.Retry => "Yeniden dene",
        SuggestedAction.RetryWithFewerConnections => "Daha az bağlantıyla devam et",
        SuggestedAction.RestartFromScratch => "Baştan indir",
        SuggestedAction.ResumeLater => "Daha sonra devam et",
        SuggestedAction.FreeDiskSpace => "Yer açtım, devam et",
        SuggestedAction.ChooseOtherFolder => "Başka klasör seç",
        SuggestedAction.CheckSettings => "Ayarları aç",
        SuggestedAction.CheckUrl => "Adresi kontrol et",
        SuggestedAction.ReenterCredentials => "Kimlik bilgisini gir",
        SuggestedAction.InstallTool => "ffmpeg'i kur",
        SuggestedAction.InstallYtDlp => "yt-dlp'yi kur",
    };

    private static (string Message, string? Detail, SuggestedAction Action) Lookup(PdmErrorCode code, int? status) => code switch
    {
        PdmErrorCode.Unknown => ("Beklenmeyen bir hata oluştu.", "Yeniden deneyin; sürerse adresi ve ağ bağlantısını kontrol edin.", SuggestedAction.Retry),
        PdmErrorCode.Http3NotSupported => ("HTTP/3 bu bilgisayarda kullanılamıyor.", "Ayarlardan HTTP sürümünü HTTP/2'ye çevirin.", SuggestedAction.CheckSettings),
        PdmErrorCode.HttpStatus => HttpStatusInfo(status),
        PdmErrorCode.TooManyRedirects => ("Sunucu çok fazla yönlendirme yaptı.", "Adres döngüye girmiş olabilir.", SuggestedAction.CheckUrl),
        PdmErrorCode.InvalidRedirect => ("Sunucunun yönlendirmesi geçersiz.", "Yönlendirme adresi eksik ya da desteklenmeyen bir türde.", SuggestedAction.CheckUrl),
        PdmErrorCode.UnsafePath => ("Dosya adı güvenli değil.", "Ad, hedef klasörün dışına çıkmaya çalışıyor.", SuggestedAction.ChooseOtherFolder),
        PdmErrorCode.RangeNotHonored => ("Sunucu parçalı indirmeyi desteklemiyor.", "Sunucu istenen bayt aralığına uygun yanıt vermedi. Daha az bağlantıyla denenebilir.", SuggestedAction.RetryWithFewerConnections),
        PdmErrorCode.ContentEncodingNotIdentity => ("Sunucu içeriği sıkıştırarak gönderiyor.", "Bu durumda parçalı indirme güvenilir değil.", SuggestedAction.None),
        PdmErrorCode.RemoteFileChanged => ("Sunucudaki dosya indirme sırasında değişti.", "Kısmi veri geçersiz; dosya baştan indirilmeli.", SuggestedAction.RestartFromScratch),
        PdmErrorCode.InsufficientDiskSpace => ("Hedef sürücüde yeterli boş alan yok.", "Yer açın ya da başka bir klasör seçin.", SuggestedAction.FreeDiskSpace),
        PdmErrorCode.FileTooLargeForFileSystem => ("Dosya, hedef dosya sisteminin sınırından büyük.", "Örneğin FAT32 tek dosyada 4 GB'ı aşamaz. NTFS bir sürücü seçin.", SuggestedAction.ChooseOtherFolder),
        PdmErrorCode.DiskFull => ("Yazma sırasında disk doldu.", "Yer açıp devam edebilirsiniz; indirilen kısım korunur.", SuggestedAction.FreeDiskSpace),
        PdmErrorCode.RetriesExhausted => ("Bağlantı sorunları nedeniyle indirme tamamlanamadı.", "Ağ bağlantısı kesintili olabilir. Daha sonra devam edebilirsiniz.", SuggestedAction.ResumeLater),
        PdmErrorCode.DiskWriteFailed => ("Dosya diske yazılamadı.", "Klasörün yazma izni ve diskin durumu kontrol edilmeli.", SuggestedAction.ChooseOtherFolder),
        PdmErrorCode.ProbeTimeout => ("Sunucuya ulaşılamadı.", "Sunucu yoğun ya da erişilemez olabilir. İndirilen bir bölüm varsa korunur; daha sonra Devam'a basarak sürdürebilirsiniz.", SuggestedAction.ResumeLater),
        PdmErrorCode.DownloadInProgress => ("Bu dosya zaten başka bir indirmede kullanılıyor.", "Aynı hedefe giden başka bir indirme çalışıyor.", SuggestedAction.None),
        PdmErrorCode.ResumeNotSafe => ("Sunucu, kaldığı yerden devam etmeyi güvenle doğrulayamıyor.", "Dosyanın değişmediği doğrulanamıyor; baştan indirmek en güvenlisi.", SuggestedAction.RestartFromScratch),
        PdmErrorCode.HashMismatch => ("İndirilen dosyanın özeti beklenenle uyuşmuyor.", "Dosya bozuk ya da farklı olabilir; baştan indirilir.", SuggestedAction.RestartFromScratch),
        PdmErrorCode.InvalidHash => ("Beklenen özet (hash) değeri geçersiz.", "Geçerli bir SHA-256 değeri girin (64 onaltılık karakter).", SuggestedAction.None),
        PdmErrorCode.NothingToResume => ("Devam edilecek kısmi indirme bulunamadı.", "Kısmi dosya silinmiş olabilir; yeniden deneyin.", SuggestedAction.Retry),
        PdmErrorCode.CorruptJournal => ("Devam bilgisi bozuk.", "Kısmi veri kullanılamıyor; dosya baştan indirilir.", SuggestedAction.RestartFromScratch),
        PdmErrorCode.RateLimited => ("Sunucu istek sınırına ulaştı (429).", "Çok fazla bağlantı kullanılmış olabilir.", SuggestedAction.RetryWithFewerConnections),
        PdmErrorCode.AllStalled => ("Sunucu yanıt vermeyi kesti.", "İndirilen kısım korunur; daha sonra devam edebilirsiniz.", SuggestedAction.ResumeLater),
        PdmErrorCode.MediaLiveStreamNotSupported => ("Canlı yayın indirilemez.", "Yalnız bitmiş (kayıttan oynatılan) akışlar indirilebilir; liste hâlâ güncelleniyor.", SuggestedAction.None),
        PdmErrorCode.MediaEncrypted => ("Akış şifreli ya da şifresi çözülemedi.", "Yalnız standart AES-128 desteklenir; DRM korumalı akışlar indirilemez.", SuggestedAction.None),
        PdmErrorCode.MediaSeparateAudio => ("Ses ayrı bir akışta.", "Bu akışta ses ve görüntü ayrı; birleştirmek için ffmpeg gerekir.", SuggestedAction.InstallTool),
        PdmErrorCode.MediaMalformed => ("Akış listesi geçersiz ya da desteklenmiyor.", "Adres bir HLS (.m3u8) listesi olmayabilir ya da liste beklenmeyen bir yapıda.", SuggestedAction.CheckUrl),
        PdmErrorCode.MediaMuxerRequired => ("Ses ve görüntüyü birleştirmek için ffmpeg gerekli.", "Bu akışta ses ve görüntü ayrı; ffmpeg bulunamadı. Kurun ya da Ayarlar'dan yolunu verin.", SuggestedAction.InstallTool),
        PdmErrorCode.MediaMuxFailed => ("Ses ve görüntü birleştirilemedi.", "ffmpeg hata verdi; yeniden deneyin. İndirilen parçalar korunur.", SuggestedAction.Retry),
        PdmErrorCode.YtDlpNotFound => ("YouTube indirmek için yt-dlp gerekli.", "yt-dlp bulunamadı. Onayınızla kurabilir ya da Ayarlar'dan yolunu verebilirsiniz.", SuggestedAction.InstallYtDlp),
        PdmErrorCode.YtDlpSignInRequired => ("Bu video oturum açmayı gerektiriyor.", "Yaş sınırlı, özel ya da doğrulama isteyen video; tarayıcı çerezi kullanımı desteklenmiyor.", SuggestedAction.None),
        PdmErrorCode.YtDlpUnavailable => ("Video kullanılamıyor.", "Video özel, kaldırılmış ya da bu bölgede kısıtlı olabilir; adresi kontrol edin.", SuggestedAction.CheckUrl),
        PdmErrorCode.YtDlpRateLimited => ("YouTube istek sınırına ulaştı (429).", "Biraz bekleyip devam edin; indirilen kısım korunur.", SuggestedAction.ResumeLater),
        PdmErrorCode.YtDlpFailed => ("yt-dlp indirmeyi tamamlayamadı.", "Yeniden deneyin; sürerse yt-dlp'yi güncelleyin (Ayarlar).", SuggestedAction.Retry),
    };

    private static (string Message, string? Detail, SuggestedAction Action) HttpStatusInfo(int? status) => status switch
    {
        401 => ("Sunucu kimlik doğrulaması istiyor (401).", "Oturum açma bilgisi gerekli ya da geçersiz.", SuggestedAction.ReenterCredentials),
        403 => ("Sunucu erişimi reddetti (403).", "Bağlantının süresi dolmuş ya da yetki gerekiyor olabilir.", SuggestedAction.CheckUrl),
        404 or 410 => ($"Dosya sunucuda bulunamadı ({status}).", "Adres yanlış ya da dosya kaldırılmış olabilir.", SuggestedAction.CheckUrl),
        429 => ("Sunucu istek sınırına ulaştı (429).", "Çok fazla bağlantı kullanılmış olabilir.", SuggestedAction.RetryWithFewerConnections),
        >= 500 and <= 599 => ($"Sunucu hatası ({status}).", "Sorun sunucuda; biraz sonra yeniden deneyin.", SuggestedAction.Retry),
        { } s => ($"Sunucu beklenmeyen bir yanıt verdi ({s}).", null, SuggestedAction.Retry),
        null => ("Sunucu isteği başarısız yanıtladı.", "Adresi kontrol edin ya da yeniden deneyin.", SuggestedAction.Retry),
    };
}

#pragma warning restore CS8524
