using System.Globalization;
using System.Net;

namespace BoltFetch.Engine;

public enum RangeValidationResult
{
    Ok,

    /// <summary>Durum kodu 206 değil (ör. Range yok sayılıp 200 döndü).</summary>
    NotPartial,

    /// <summary>Content-Encoding boş/identity değil.</summary>
    EncodingNotIdentity,

    /// <summary>Content-Range bozuk ya da istenen aralıkla uyumsuz.</summary>
    RangeMismatch,

    /// <summary>Content-Range'deki toplam boyut probe edilenden farklı: uzak dosya değişti.</summary>
    TotalChanged,
}

/// <summary>K4: bir Range yanıtının tek bayt yazılmadan önce katı doğrulaması. Saf ve durumsuz.</summary>
public static class RangeResponseValidator
{
    /// <summary>
    /// <paramref name="start"/> dahil, <paramref name="endExclusive"/> hariç aralık istenmiştir (Range: bytes=start-(endExclusive-1)).
    /// Content-Range'in son baytı dahildir; karşılaştırma buna göre yapılır.
    /// Sunucu istenenden KISA aralık döndürürse (b &lt; endExclusive-1) de <see cref="RangeValidationResult.RangeMismatch"/>
    /// sayılır (basitlik); çağıran worker isterse kalan kısmı yeniden isteyebilir.
    /// Önce toplam boyut, sonra aralık karşılaştırılır; böylece değişen dosya "dosya değişti" olarak raporlanır.
    /// </summary>
    public static RangeValidationResult Validate(
        HttpResponseMessage response, long start, long endExclusive, long? expectedTotal)
    {
        ArgumentNullException.ThrowIfNull(response);
        string? contentRange = null;
        if (response.Content.Headers.NonValidated.TryGetValues("Content-Range", out var cr))
        {
            contentRange = cr.ToString();
        }

        return Validate(
            (int)response.StatusCode,
            string.Join(", ", response.Content.Headers.ContentEncoding),
            contentRange,
            start,
            endExclusive,
            expectedTotal);
    }

    public static RangeValidationResult Validate(
        int statusCode, string? contentEncoding, string? contentRange,
        long start, long endExclusive, long? expectedTotal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(endExclusive, start);

        if (statusCode != (int)HttpStatusCode.PartialContent)
        {
            return RangeValidationResult.NotPartial;
        }

        if (!string.IsNullOrWhiteSpace(contentEncoding)
            && !string.Equals(contentEncoding.Trim(), "identity", StringComparison.OrdinalIgnoreCase))
        {
            return RangeValidationResult.EncodingNotIdentity;
        }

        if (!TryParseContentRange(contentRange, out var first, out var last, out var total))
        {
            return RangeValidationResult.RangeMismatch;
        }

        if (total is null)
        {
            // Toplam bilinmiyor: doğrulayamayız; beklenen toplam varsa uyumsuz say.
            if (expectedTotal is not null)
            {
                return RangeValidationResult.RangeMismatch;
            }
        }
        else if (expectedTotal is { } expected && total.Value != expected)
        {
            return RangeValidationResult.TotalChanged;
        }

        // Content-Range son bayt dahil; bizim aralık yarı-açık.
        if (first != start || last != endExclusive - 1)
        {
            return RangeValidationResult.RangeMismatch;
        }

        return RangeValidationResult.Ok;
    }

    /// <summary><c>bytes a-b/total</c> veya <c>bytes a-b/*</c> (total null). Ayrıca 416 için <c>bytes */total</c> burada ayrıştırılmaz.</summary>
    internal static bool TryParseContentRange(string? value, out long first, out long last, out long? total)
    {
        first = last = 0;
        total = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var span = value.AsSpan().Trim();
        const string unit = "bytes";
        if (!span.StartsWith(unit, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        span = span[unit.Length..];
        if (span.IsEmpty || !char.IsWhiteSpace(span[0]))
        {
            return false;
        }

        span = span.Trim();
        var dash = span.IndexOf('-');
        var slash = span.IndexOf('/');
        if (dash <= 0 || slash <= dash + 1 || slash == span.Length - 1)
        {
            return false;
        }

        if (!long.TryParse(span[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out first)
            || !long.TryParse(span[(dash + 1)..slash], NumberStyles.None, CultureInfo.InvariantCulture, out last)
            || last < first)
        {
            return false;
        }

        var totalSpan = span[(slash + 1)..];
        if (totalSpan is "*")
        {
            return true;
        }

        if (!long.TryParse(totalSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var t) || last >= t)
        {
            return false;
        }

        total = t;
        return true;
    }
}
