namespace BoltFetch.Engine;

/// <summary>Probe sonucu.</summary>
/// <param name="FinalUri">Yönlendirmeler sonrası nihai URI.</param>
/// <param name="TotalBytes">Toplam boyut; bilinmiyorsa null.</param>
/// <param name="SupportsRanges">206 alındı veya Accept-Ranges: bytes.</param>
/// <param name="ETag">Yalnız GÜÇLÜ ETag (tırnaklı); zayıf ya da yoksa null.</param>
/// <param name="IsWeakETag">Sunucu zayıf (W/) ETag verdi.</param>
/// <param name="FileName">Sanitize edilmiş dosya adı.</param>
/// <param name="ContentEncoding">Content-Encoding değeri; yoksa null.</param>
/// <param name="HttpVersion">Probe yanıtının HTTP sürümü.</param>
/// <param name="ContentType">Yanıtın medya türü (parametresiz, ör. <c>application/vnd.apple.mpegurl</c>); yoksa null. Yalnız bilgi amaçlı.</param>
/// <param name="FinalHeadersKept">Yönlendirme zincirinin sonunda kullanıcı başlıkları/cookie hâlâ gönderiliyordu (G1).</param>
public sealed record ProbeResult(
    Uri FinalUri,
    long? TotalBytes,
    bool SupportsRanges,
    string? ETag,
    bool IsWeakETag,
    DateTimeOffset? LastModified,
    DateTimeOffset? Date,
    string FileName,
    string? ContentEncoding,
    Version HttpVersion,
    bool FinalHeadersKept = true,
    string? ContentType = null);
