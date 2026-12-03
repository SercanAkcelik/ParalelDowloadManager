using System.Globalization;
using BoltFetch.Models;

namespace BoltFetch.Engine;

/// <summary>G3: resume/If-Range için hangi doğrulayıcıya güvenilebileceğini belirler.</summary>
internal static class ResumeValidator
{
    /// <summary>Last-Modified, Date'ten en az bu kadar eskiyse güçlü sayılır (RFC 9110 §8.8.2.2).</summary>
    public static readonly TimeSpan MinLastModifiedAge = TimeSpan.FromSeconds(60);

    public static ResumeValidatorKind Classify(ProbeResult info, TimeProvider time)
    {
        if (info.ETag is not null && !info.IsWeakETag)
        {
            return ResumeValidatorKind.StrongETag; // zayıf ETag zaten ProbeResult.ETag'e girmez
        }

        if (info.LastModified is { } lm && ((info.Date ?? time.GetUtcNow()) - lm) >= MinLastModifiedAge)
        {
            return ResumeValidatorKind.LastModified;
        }

        return ResumeValidatorKind.None;
    }

    /// <summary>If-Range başlık değeri; doğrulayıcı yoksa null (başlık gönderilmez).</summary>
    public static string? IfRangeValue(ResumeValidatorKind kind, string? etag, DateTimeOffset? lastModified) => kind switch
    {
        ResumeValidatorKind.StrongETag => etag,
        ResumeValidatorKind.LastModified when lastModified is { } lm => lm.UtcDateTime.ToString("R", CultureInfo.InvariantCulture),
        _ => null,
    };
}
