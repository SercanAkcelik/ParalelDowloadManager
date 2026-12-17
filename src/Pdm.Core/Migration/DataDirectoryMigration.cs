using System.Diagnostics;

namespace Pdm.Migration;

public enum DataMigrationStatus
{
    /// <summary>Yapılacak bir şey yok (<c>PDM</c> zaten var ya da eski klasör yok).</summary>
    NotNeeded,

    /// <summary>Eski klasör <c>PDM</c>'ye kopyalandı.</summary>
    Migrated,

    /// <summary>Kopyalama başarısız; <c>PDM</c> oluşturulmadı (bir sonraki açılışta yeniden denenir).</summary>
    Failed,
}

public readonly record struct DataMigrationResult(DataMigrationStatus Status, string? Error);

/// <summary>
/// Tek seferlik veri klasörü geçişi: <c>%LOCALAPPDATA%\BoltFetch</c> → <c>%LOCALAPPDATA%\PDM</c>.
/// Eski klasöre dokunulmaz (silme/yeniden adlandırma yok). Kopya önce geçici klasöre yapılır, tamamlanınca yeniden adlandırılır;
/// yarım kalan kopya asla <c>PDM</c> olarak görünmez. Birden çok süreç aynı anda çalıştırabilir.
/// </summary>
public static class DataDirectoryMigration
{
    public const string CurrentDirectoryName = "PDM";

    /// <summary>Geçici kopya klasörü adı: <c>PDM.migrating-&lt;guid&gt;</c>.</summary>
    public const string TempPrefix = CurrentDirectoryName + ".migrating-";

    /// <summary>Etkin kopya geçici klasörün içindeki bu kilit dosyasını açık tutar; süpürme kilitli klasörlere dokunmaz.</summary>
    public const string LockFileName = ".migrating.lock";

    /// <summary>Yalnız bu süreden eski (ve kilitsiz) geçici klasörler silinir; kilit alma ile Move arasındaki kısa pencereyi korur.</summary>
    public static readonly TimeSpan StaleTempAge = TimeSpan.FromMinutes(10);

    /// <summary>Tam olarak <c>PDM.migrating-&lt;32 hex&gt;</c> (Guid "N"); kullanıcının benzer adlı klasörlerine dokunulmaz.</summary>
    internal static bool IsTempName(string name) =>
        name.Length == TempPrefix.Length + 32
        && name.StartsWith(TempPrefix, StringComparison.Ordinal)
        && name.AsSpan(TempPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;

    public static string DefaultLocalAppData() =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Gerçek <c>%LOCALAPPDATA%</c> üzerinde çalıştırır. Hata fırlatmaz.</summary>
    public static DataMigrationResult Run() => Run(DefaultLocalAppData());

    /// <summary>Verilen <c>LOCALAPPDATA</c> kökü üzerinde çalıştırır (testler geçici kök verir). Hata fırlatmaz.</summary>
    public static DataMigrationResult Run(string localAppDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppDataRoot);
        try
        {
            SweepStaleTemps(localAppDataRoot);

            var target = Path.Combine(localAppDataRoot, CurrentDirectoryName);
            var legacy = Path.Combine(localAppDataRoot, LegacyNames.DataDirectory);
            if (Directory.Exists(target) || !Directory.Exists(legacy))
            {
                return new DataMigrationResult(DataMigrationStatus.NotNeeded, null);
            }

            var temp = Path.Combine(localAppDataRoot, TempPrefix + Guid.NewGuid().ToString("N"));
            FileStream? lockHandle = null;
            try
            {
                Directory.CreateDirectory(temp);
                lockHandle = new FileStream(Path.Combine(temp, LockFileName), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                CopyDirectory(new DirectoryInfo(legacy), temp, 0);
                lockHandle.Dispose();
                lockHandle = null;
                File.Delete(Path.Combine(temp, LockFileName));
                try
                {
                    Directory.Move(temp, target);
                }
                catch (IOException) when (Directory.Exists(target))
                {
                    // Başka bir süreç (ör. ikinci örnek) geçişi bizden önce bitirdi.
                    TryDelete(temp);
                    return new DataMigrationResult(DataMigrationStatus.NotNeeded, null);
                }

                return new DataMigrationResult(DataMigrationStatus.Migrated, null);
            }
            catch
            {
                lockHandle?.Dispose();
                TryDelete(temp);
                throw;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceWarning("Veri klasörü taşınamadı: {0}", ex);
            return new DataMigrationResult(DataMigrationStatus.Failed, ex.Message);
        }
    }

    private const int MaxDepth = 32;

    private static void CopyDirectory(DirectoryInfo source, string destination, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new IOException("Klasör bağlantısı döngüsü ya da aşırı derin yapı: " + source.FullName);
        }

        Directory.CreateDirectory(destination);
        foreach (var entry in source.EnumerateFileSystemInfos())
        {
            var destinationPath = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo directory)
            {
                // Bağlantı (junction/symlink) ise hedefinin içeriği kopyalanır; çözülemezse geçiş başarısız olur (sessiz atlama yok).
                var real = directory.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    ? directory.ResolveLinkTarget(returnFinalTarget: true) as DirectoryInfo
                        ?? throw new IOException("Klasör bağlantısı çözülemedi: " + directory.FullName)
                    : directory;
                CopyDirectory(real, destinationPath, depth + 1);
            }
            else
            {
                // File.Copy dosya sembolik bağlantısında hedefin içeriğini kopyalar; hedef yoksa/okunamazsa IOException fırlar.
                File.Copy(entry.FullName, destinationPath, overwrite: false);
            }
        }
    }

    private static void SweepStaleTemps(string root)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(root, TempPrefix + "*"))
        {
            try
            {
                if (!IsTempName(Path.GetFileName(directory))
                    || DateTime.UtcNow - Directory.GetCreationTimeUtc(directory) <= StaleTempAge)
                {
                    continue;
                }

                // Etkin kopya kilit dosyasını açık tutar; açılamıyorsa dokunulmaz.
                var lockPath = Path.Combine(directory, LockFileName);
                if (File.Exists(lockPath))
                {
                    using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                }

                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Başkasının kullandığı ya da silinemeyen artık: bir sonraki açılışta yeniden denenir.
            }
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Artık, bir sonraki açılışta süpürülür (SweepStaleTemps).
        }
    }
}
