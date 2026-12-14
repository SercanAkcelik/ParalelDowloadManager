using BoltFetch.Models;

namespace BoltFetch.Engine;

/// <summary>
/// İndirme öncesi ön izleme (probe sonucu + türetilmiş resume bilgisi). <see cref="DownloadEngine.ProbeAsync"/> ve
/// <see cref="TargetSelectedInfo"/> aynı kuralı kullanır: resume edilebilir = Range modu + G3'e göre geçerli doğrulayıcı.
/// </summary>
/// <param name="Probe">Ham probe sonucu.</param>
/// <param name="ValidatorKind">G3: güçlü ETag, yeterince eski Last-Modified ya da yok.</param>
/// <param name="CanResume">Sunucu Range destekliyor, boyut biliniyor, içerik kodlaması identity ve geçerli doğrulayıcı var.</param>
public sealed record DownloadPreview(ProbeResult Probe, ResumeValidatorKind ValidatorKind, bool CanResume)
{
    public string FileName => Probe.FileName;

    public long? TotalBytes => Probe.TotalBytes;

    public bool SupportsRanges => Probe.SupportsRanges;

    public Uri FinalUri => Probe.FinalUri;

    public static DownloadPreview From(ProbeResult info, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(info);
        var kind = ResumeValidator.Classify(info, time);
        return new DownloadPreview(info, kind, IsResumable(info, kind));
    }

    /// <summary>Tek kural: Range modu (Range + boyut) + doğrulayıcı var + kodlama identity.</summary>
    internal static bool IsResumable(ProbeResult info, ResumeValidatorKind kind) =>
        info.SupportsRanges
        && info.TotalBytes is > 0
        && kind != ResumeValidatorKind.None
        && (string.IsNullOrWhiteSpace(info.ContentEncoding)
            || string.Equals(info.ContentEncoding.Trim(), "identity", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// <see cref="DownloadControl.TargetSelected"/> bildirimi: kilit altında seçilen nihai yol + probe ön izlemesi.
/// </summary>
/// <param name="FinalPath">Seçilen hedef (<see cref="Models.DownloadResult.FilePath"/> ile aynıdır; yalnız son taşımada başka biri araya girerse farklı bir "(n)" adı çıkabilir).</param>
/// <param name="Preview">Probe bilgisi ve resume edilebilirlik.</param>
/// <param name="Resuming">Bu çalıştırma var olan bir .part/journal'dan devam ediyor.</param>
public sealed record TargetSelectedInfo(string FinalPath, DownloadPreview Preview, bool Resuming)
{
    public bool CanResume => Preview.CanResume;

    /// <summary>
    /// Geçerli bir journal/.part vardı ama sunucu artık bayt aralığı (Range) desteklemediğini bildirdiği için motor onları silip
    /// indirmeyi baştan başlattı (<see cref="ResumeMode.Auto"/>).
    /// </summary>
    public bool RestartedFromScratch { get; init; }
}

/// <summary>Probe yeniden deneme durumunun türü.</summary>
public enum ProbeStatusKind
{
    /// <summary>Bir sonraki denemeye geçildi: sunucuya bağlanılıyor.</summary>
    Connecting,

    /// <summary>Deneme başarısız; bekleniyor (sunucu meşgul/yanıt vermedi).</summary>
    Waiting,
}

/// <summary>İlk probe yeniden deneme durumu (<see cref="DownloadControl.ProbeStatus"/>).</summary>
/// <param name="Kind">Bağlanılıyor ya da bekleniyor.</param>
/// <param name="Attempt">Şu an çalışan (<see cref="ProbeStatusKind.Connecting"/>) ya da bekleme sonrası başlayacak (<see cref="ProbeStatusKind.Waiting"/>) deneme, 1 tabanlı.</param>
/// <param name="MaxAttempts">Toplam deneme hakkı.</param>
/// <param name="RetryIn">Bekleme süresi (yalnız <see cref="ProbeStatusKind.Waiting"/>).</param>
/// <param name="ServerBusy">Bekleme sunucunun 429/503 yanıtı yüzünden.</param>
public sealed record ProbeStatusInfo(ProbeStatusKind Kind, int Attempt, int MaxAttempts, TimeSpan RetryIn = default, bool ServerBusy = false)
{
    /// <summary>Kullanıcıya gösterilecek kısa durum metni.</summary>
    public string Text
    {
        get
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(RetryIn.TotalSeconds));
            return Kind switch
            {
                ProbeStatusKind.Connecting => $"Sunucuya bağlanılıyor (deneme {Attempt}/{MaxAttempts})…",
                _ when ServerBusy => $"Sunucu meşgul, {seconds} sn sonra yeniden denenecek (deneme {Attempt}/{MaxAttempts})",
                _ => $"Sunucuya ulaşılamadı, {seconds} sn sonra yeniden denenecek (deneme {Attempt}/{MaxAttempts})",
            };
        }
    }
}
