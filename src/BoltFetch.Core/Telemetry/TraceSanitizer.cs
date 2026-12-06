namespace BoltFetch.Telemetry;

/// <summary>Trace kaydına yazılacak URL'lerden gizli bilgiyi (sorgu, parça, kullanıcı bilgisi) ayıklar.</summary>
public static class TraceSanitizer
{
    /// <summary>Yalnız şema + host(+port) + yol; sorgu, parça ve kullanıcı bilgisi atılır.</summary>
    public static string Url(Uri? uri)
    {
        if (uri is null)
        {
            return string.Empty;
        }

        if (!uri.IsAbsoluteUri)
        {
            return "(göreli)";
        }

        return uri.GetLeftPart(UriPartial.Authority).Replace(uri.UserInfo + "@", string.Empty, StringComparison.Ordinal) + uri.AbsolutePath;
    }
}
