namespace BoltFetch.Storage;

public static class PathHelper
{
    private const int LongPathThreshold = 260;

    /// <summary>
    /// Windows'ta 260+ karakterlik tam yolları <c>\\?\</c> (UNC için <c>\\?\UNC\</c>) önekine çevirir.
    /// Zaten önekliyse dokunmaz; Windows dışında ve kısa yollarda aynen döner.
    /// <paramref name="fullPath"/> tam (mutlak) yol olmalıdır; <c>\\?\</c> normalleştirmeyi kapattığı için '/' → '\' çevrilir.
    /// </summary>
    public static string ToLongPath(string fullPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);
        if (!OperatingSystem.IsWindows()
            || fullPath.Length < LongPathThreshold
            || fullPath.StartsWith(@"\\?\", StringComparison.Ordinal)
            || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return fullPath;
        }

        var path = fullPath.Replace('/', '\\');
        return path.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + path[2..]
            : @"\\?\" + path;
    }

    /// <summary>
    /// <paramref name="name"/>'i <paramref name="directory"/> ile birleştirir; sonuç dizinin ALTINDA değilse
    /// (traversal, mutlak yol, sürücü harfi) <see cref="BoltFetchException"/> fırlatır.
    /// </summary>
    public static string CombineSafe(string directory, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var root = Path.GetFullPath(directory);
        var rootWithSep = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var combined = Path.GetFullPath(Path.Combine(rootWithSep, name));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (combined.Length <= rootWithSep.Length || !combined.StartsWith(rootWithSep, comparison))
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.UnsafePath,
                $"'{name}' hedef dizinin dışına çıkıyor.");
        }

        return combined;
    }
}
