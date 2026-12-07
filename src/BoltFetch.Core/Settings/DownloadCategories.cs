using System.Collections.Immutable;
using BoltFetch.Storage;

namespace BoltFetch.Settings;

public readonly record struct DownloadCategory(string Name, ImmutableArray<string> Extensions);

public static class DownloadCategories
{
    /// <summary>Son kategori, uzantısı eşleşmeyen dosyalar için de kullanılır.</summary>
    public static ImmutableArray<DownloadCategory> Defaults { get; } =
    [
        new("Compressed", ["zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "iso", "cab"]),
        new("Documents", ["pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp", "txt", "rtf", "csv", "epub", "md"]),
        new("Music", ["mp3", "flac", "wav", "m4a", "aac", "ogg", "opus", "wma"]),
        new("Programs", ["exe", "msi", "msix", "msixbundle", "appx", "apk", "bat", "cmd", "ps1", "jar"]),
        new("Video", ["mp4", "mkv", "avi", "mov", "webm", "wmv", "flv", "m4v", "ts"]),
        new("General", []),
    ];

    public static string Match(string fileName, ImmutableArray<DownloadCategory> categories)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Length > 1)
        {
            var suffix = extension[1..];
            foreach (var category in categories)
            {
                if (!category.Extensions.IsDefaultOrEmpty && category.Extensions.Contains(suffix, StringComparer.OrdinalIgnoreCase))
                {
                    return category.Name;
                }
            }
        }

        return categories[^1].Name;
    }

    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains("..", StringComparison.Ordinal)
            || !string.Equals(name, FilenameSanitizer.Sanitize(name), StringComparison.Ordinal))
        {
            return false;
        }

        var dot = name.IndexOf('.');
        var stem = (dot < 0 ? name : name[..dot]).TrimEnd().ToUpperInvariant();
        return stem is not ("CONIN$" or "CONOUT$" or "COM¹" or "COM²" or "COM³" or "LPT¹" or "LPT²" or "LPT³");
    }

    internal static string ResolveFolder(string root, string name)
    {
        if (!IsValidName(name))
        {
            throw new BoltFetchException(BoltFetchErrorCode.UnsafePath, $"Geçersiz kategori klasörü: '{name}'.");
        }

        var folder = PathHelper.CombineSafe(root, name);
        var longPath = PathHelper.ToLongPath(folder);
        if (Directory.CreateDirectory(longPath).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new BoltFetchException(BoltFetchErrorCode.UnsafePath, $"Kategori klasörü bir bağlantı veya bağlama noktası: '{folder}'.");
        }

        return folder;
    }
}
