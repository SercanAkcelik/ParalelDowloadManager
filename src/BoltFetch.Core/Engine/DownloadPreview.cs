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
}
