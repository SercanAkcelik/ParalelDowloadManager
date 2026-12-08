namespace BoltFetch.Queue;

/// <summary><see cref="DownloadManager.ChangeUrlAsync"/> için uyum/uygulama modu.</summary>
public enum ChangeUrlMode
{
    /// <summary>Yalnız uyumluysa uygula (varsayılan). Uyumsuzsa hiçbir şey değişmez, sonuç nedeni bildirir.</summary>
    ResumeIfCompatible = 0,

    /// <summary>
    /// Boyut aynı + yeni URL devam edilebilir (CanResume) ama doğrulayıcı farklı/karşılaştırılamıyor (ayna sunucu):
    /// kullanıcı onayıyla journal doğrulayıcıları yeni probe'unkilerle değiştirilip devam edilir.
    /// </summary>
    ResumeIgnoringValidators = 1,

    /// <summary>.part + journal silinir, aynı FinalPath'e baştan indirilir.</summary>
    Restart = 2,
}

/// <summary><see cref="DownloadManager.ChangeUrlAsync"/> sonucu.</summary>
public enum ChangeUrlStatus
{
    /// <summary>URL değişti, kaldığı yerden devam edilecek (ya da devam edilecek ilerleme yoktu).</summary>
    Applied,

    /// <summary>URL değişti, ilerleme silindi (<see cref="ChangeUrlMode.Restart"/>).</summary>
    AppliedRestart,

    NotFound,

    /// <summary>Öğe Paused/Failed değil ya da çalışıyor; probe sırasında durum değiştiyse de bu döner.</summary>
    InvalidState,

    /// <summary>Adres http/https mutlak değil ya da kullanıcı bilgisi içeriyor.</summary>
    InvalidUrl,

    /// <summary>Yeni adres mevcut adresle aynı (<c>AbsoluteUri</c>).</summary>
    SameUrl,

    /// <summary>Aynı klasörde bu adresle tamamlanmamış/iptal edilmemiş başka bir öğe var (<see cref="DownloadManager.Add(AddDownloadRequest)"/> tekilleştirme kuralı).</summary>
    Conflict,

    /// <summary>Yeni adres sınanamadı; <see cref="ChangeUrlResult.Message"/> sır/URL içermeyen kısa bir neden verir.</summary>
    ProbeFailed,

    /// <summary>Yeni adresteki dosya boyutu farklı; yalnız <see cref="ChangeUrlMode.Restart"/> ile çözülür.</summary>
    SizeMismatch,

    /// <summary>Yeni adres Range/boyut/doğrulayıcı sunmuyor (<c>Preview.CanResume == false</c>); yalnız <see cref="ChangeUrlMode.Restart"/>.</summary>
    NotResumable,

    /// <summary>
    /// Boyut aynı, yeni adres devam edilebilir, ama doğrulayıcı farklı ya da ortak doğrulayıcı yok:
    /// <see cref="ChangeUrlMode.ResumeIgnoringValidators"/> ya da <see cref="ChangeUrlMode.Restart"/>.
    /// </summary>
    ValidatorMismatch,
}

/// <param name="Status">Sonuç.</param>
/// <param name="Preview">Yeni adresin probe sonucu (yapıldıysa).</param>
/// <param name="ExistingTotalBytes">Journal'daki toplam boyut (varsa).</param>
/// <param name="ExistingPersistedBytes">Korunacak (devam) ya da kaybolacak (<see cref="ChangeUrlMode.Restart"/>) ilerleme baytı.</param>
/// <param name="Message">Kısa Türkçe açıklama (URL, cookie ya da başlık değeri içermez).</param>
public sealed record ChangeUrlResult(
    ChangeUrlStatus Status,
    Engine.DownloadPreview? Preview = null,
    long? ExistingTotalBytes = null,
    long? ExistingPersistedBytes = null,
    string? Message = null);

/// <summary>
/// Tarayıcıdan yakalanan yeni cookie/referer. Cookie yalnız <paramref name="Source"/> verilmiş ve yeni adresle aynı kökteyse (şema+host+port)
/// uygulanır/gönderilir; aksi halde yok sayılır (cookie başka siteye sızmasın). Referer köken denetimsizdir (sayfa→CDN meşru) ama
/// http/https mutlak olmalıdır.
/// </summary>
/// <param name="Cookie">Verilirse (ve <paramref name="Source"/> kuralı sağlanırsa) öğenin cookie'sinin yerine geçer; null ise mevcut cookie kök kuralına göre korunur/silinir.</param>
/// <param name="Referer">Verilirse öğenin <c>Referer</c> başlığının yerine geçer; null ise mevcut başlık korunur.</param>
/// <param name="Source">Yakalanan indirmenin URL'si (cookie'nin geldiği adres); null ise cookie yok sayılır.</param>
public sealed record ChangeUrlCredentials(string? Cookie, Uri? Referer, Uri? Source = null);
