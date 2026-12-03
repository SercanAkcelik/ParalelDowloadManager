namespace BoltFetch.Storage;

public static class StorageConstants
{
    /// <summary>Worker'ların diske yazarken biriktirdiği tampon boyutu (256 KiB).</summary>
    public const int WriteBufferSize = 256 * 1024;

    /// <summary>FAT32 tek dosya üst sınırı: 2^32 - 1 bayt.</summary>
    public const long Fat32MaxFileSize = 4L * 1024 * 1024 * 1024 - 1;
}
