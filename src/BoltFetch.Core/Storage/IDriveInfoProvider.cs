namespace BoltFetch.Storage;

/// <summary>Hedef yolun bulunduğu sürücünün bilgisi.</summary>
/// <param name="AvailableFreeSpace">Kullanıcı için boş bayt.</param>
/// <param name="DriveFormat">NTFS, FAT32, exFAT, ReFS, ... (bilinmiyorsa "unknown").</param>
/// <param name="SupportsSparse">Dosya sistemi sparse dosyayı destekliyor ve biz uygulayabiliyoruz (Windows NTFS/ReFS).</param>
public readonly record struct DriveDetails(long AvailableFreeSpace, string DriveFormat, bool SupportsSparse);

/// <summary>Disk bilgisi soyutlaması; testte sahte uygulama enjekte edilir.</summary>
public interface IDriveInfoProvider
{
    DriveDetails GetDriveDetails(string targetPath);
}

public sealed class SystemDriveInfoProvider : IDriveInfoProvider
{
    public static SystemDriveInfoProvider Instance { get; } = new();

    public DriveDetails GetDriveDetails(string targetPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetPath);
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(targetPath));
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                var format = drive.DriveFormat;
                var sparse = OperatingSystem.IsWindows()
                    && (format.Equals("NTFS", StringComparison.OrdinalIgnoreCase)
                        || format.Equals("ReFS", StringComparison.OrdinalIgnoreCase));
                return new DriveDetails(drive.AvailableFreeSpace, format, sparse);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // UNC/ağ yolu vb.: bilgi alınamadı, engelleme.
        }

        return new DriveDetails(long.MaxValue, "unknown", false);
    }
}
