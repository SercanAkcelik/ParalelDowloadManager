using System.Collections.Immutable;
using BoltFetch.Settings;
using BoltFetch.Storage;

namespace BoltFetch.Queue;

/// <summary>Onay penceresinin çakışma denetimi için kuyruk sorguları (<see cref="DownloadManager"/> uygular; testler sahte verebilir).</summary>
public interface IDuplicateLookup
{
    /// <summary>Aynı adres + klasörde bitmemiş (tamamlanmamış/iptal edilmemiş) öğe; yoksa null. <see cref="DownloadManager.Add(AddDownloadRequest)"/> ile aynı kural.</summary>
    DownloadItem? FindUnfinished(Uri url, string targetFolder);

    /// <summary>Aynı adres + klasörde tamamlanmış ve dosyası diskte duran en son öğe; yoksa null.</summary>
    DownloadItem? FindCompletedWithFile(Uri url, string targetFolder);

    /// <summary>Başka bir bitmemiş öğe bu dosyayı zaten "üzerine yaz" hedefi olarak istiyor mu (true ise "üzerine yaz" sunulmaz).</summary>
    bool IsReplaceTargetClaimed(string path) => false;
}

/// <summary>Hedef dosya yolu hesabı (motorun kategori/ad kuralıyla aynı; disk üzerinde klasör oluşturmaz).</summary>
public static class DuplicateCheck
{
    /// <summary>
    /// <paramref name="fileName"/> (kullanıcı adı ya da probe adı) için motorun seçeceği ilk aday yol. Ad boşsa ya da yol geçersizse null.
    /// Kategori uygulanıyorsa klasör, adın uzantısına göre kategori alt klasörüdür.
    /// </summary>
    public static string? ResolveTargetPath(string targetFolder, string? fileName, bool applyCategory, ImmutableArray<DownloadCategory> categories)
    {
        if (string.IsNullOrWhiteSpace(targetFolder) || string.IsNullOrWhiteSpace(fileName) || !Path.IsPathFullyQualified(targetFolder.Trim()))
        {
            return null;
        }

        try
        {
            var trimmed = fileName.Trim();
            if (trimmed.AsSpan().IndexOfAny('/', '\\') >= 0 || trimmed.Trim('.').Length == 0)
            {
                return null;
            }

            var name = FilenameSanitizer.Sanitize(trimmed);
            var folder = Path.GetFullPath(targetFolder.Trim());
            if (applyCategory && !categories.IsDefaultOrEmpty)
            {
                var category = DownloadCategories.Match(name, categories);
                if (!DownloadCategories.IsValidName(category))
                {
                    return null;
                }

                folder = PathHelper.CombineSafe(folder, category);
            }

            return PathHelper.CombineSafe(folder, name);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or BoltFetchException)
        {
            return null;
        }
    }

    /// <summary>Yol var olan, üzerine yazılabilir normal bir dosya mı (klasör ya da reparse point değil).</summary>
    public static bool IsPlainExistingFile(string path)
    {
        try
        {
            var longPath = PathHelper.ToLongPath(path);
            return File.Exists(longPath) && !File.GetAttributes(longPath).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}
