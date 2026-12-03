using System.Globalization;

namespace BoltFetch.Storage;

public static class StoragePreflight
{
    /// <summary>
    /// Ön kontroller (K5). <paramref name="alreadyAllocatedBytes"/> mevcut .part dosyasının zaten ayırdığı bayttır
    /// (resume'da tekrar alan istenmez).
    /// </summary>
    public static DriveDetails Check(string targetPath, long totalBytes, long alreadyAllocatedBytes = 0, IDriveInfoProvider? provider = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetPath);
        ArgumentOutOfRangeException.ThrowIfNegative(totalBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(alreadyAllocatedBytes);

        var details = (provider ?? SystemDriveInfoProvider.Instance).GetDriveDetails(targetPath);

        if (IsFat32(details.DriveFormat) && totalBytes > StorageConstants.Fat32MaxFileSize)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.FileTooLargeForFileSystem,
                $"Dosya ({Fmt(totalBytes)} bayt) FAT32 dosya sisteminin tek dosya sınırını ({Fmt(StorageConstants.Fat32MaxFileSize)} bayt) aşıyor. NTFS veya exFAT bir sürücü seçin.");
        }

        var needed = Math.Max(0, totalBytes - Math.Min(alreadyAllocatedBytes, totalBytes));
        if (details.AvailableFreeSpace < needed)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.InsufficientDiskSpace,
                $"Yetersiz disk alanı: gereken {Fmt(needed)} bayt, mevcut {Fmt(details.AvailableFreeSpace)} bayt.");
        }

        return details;
    }

    internal static bool IsFat32(string format) =>
        format.Equals("FAT32", StringComparison.OrdinalIgnoreCase) || format.Equals("vfat", StringComparison.OrdinalIgnoreCase);

    private static string Fmt(long v) => v.ToString(CultureInfo.InvariantCulture);
}
