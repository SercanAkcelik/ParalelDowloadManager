using BoltFetch.Media;
using BoltFetch.Models;
using BoltFetch.Storage;

namespace BoltFetch.Queue;

public sealed partial class DownloadManager
{
    /// <inheritdoc />
    public DownloadItem? FindUnfinished(Uri url, string targetFolder)
    {
        var folder = SafeFullPath(targetFolder);
        lock (_lock)
        {
            return _entries.FirstOrDefault(other => !other.Removing && other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled)
                && string.Equals(other.Item.Url.AbsoluteUri, url.AbsoluteUri, StringComparison.Ordinal)
                && string.Equals(other.Item.TargetFolder, folder, StringComparison.OrdinalIgnoreCase))?.Item;
        }
    }

    /// <inheritdoc />
    public DownloadItem? FindCompletedWithFile(Uri url, string targetFolder)
    {
        var folder = SafeFullPath(targetFolder);
        List<DownloadItem> candidates;
        lock (_lock)
        {
            candidates = [.. _entries.Where(other => !other.Removing && other.Item.State == DownloadState.Completed && other.Item.FinalPath is not null
                && string.Equals(other.Item.Url.AbsoluteUri, url.AbsoluteUri, StringComparison.Ordinal)
                && string.Equals(other.Item.TargetFolder, folder, StringComparison.OrdinalIgnoreCase)).Select(static other => other.Item)];
        }

        return candidates.LastOrDefault(item => File.Exists(PathHelper.ToLongPath(item.FinalPath!)));
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>Üzerine yazma hedefi: tam yol, kuyruk klasörünün içinde, geçerli bir dosya adı. Disk durumuna bakmaz.</summary>
    internal static bool IsValidReplaceTarget(string? target, string folderFull)
    {
        if (string.IsNullOrWhiteSpace(target) || !Path.IsPathFullyQualified(target))
        {
            return false;
        }

        try
        {
            var name = Path.GetFileName(target);
            return name.Length > 0 && name.Trim('.').Length > 0 && IsInsideFolder(target, folderFull)
                && string.Equals(FilenameSanitizer.Sanitize(name), name, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool IsValidReplaceSource(string? source, string folderFull) =>
        source is not null && Path.IsPathFullyQualified(source) && IsInsideFolder(source, folderFull);

    /// <summary>Dosyanın (boyut, son yazma zamanı UTC ticks) damgası; dosya yoksa (null, null).</summary>
    internal static (long? Size, long? Ticks) StampOf(string path)
    {
        try
        {
            var info = new FileInfo(PathHelper.ToLongPath(path));
            return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// <paramref name="directory"/> fiziksel olarak <paramref name="root"/> içinde mi (üst dizinlerdeki junction/symlink çözülür).
    /// Çözülemezse false (güvenilmez → reddedilir).
    /// </summary>
    internal static bool IsPhysicallyInside(string directory, string root)
    {
        var physicalDirectory = NativeMethods.TryGetPhysicalDirectory(directory);
        var physicalRoot = NativeMethods.TryGetPhysicalDirectory(root);
        if (physicalDirectory is null || physicalRoot is null)
        {
            return false;
        }

        var prefix = Path.EndsInDirectorySeparator(physicalRoot) ? physicalRoot : physicalRoot + Path.DirectorySeparatorChar;
        return string.Equals(physicalDirectory, physicalRoot, StringComparison.OrdinalIgnoreCase)
            || physicalDirectory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool SamePhysicalDirectory(string a, string b)
    {
        var physicalA = NativeMethods.TryGetPhysicalDirectory(a);
        var physicalB = NativeMethods.TryGetPhysicalDirectory(b);
        return physicalA is not null && string.Equals(physicalA, physicalB, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Başka bir bitmemiş öğe bu dosyayı zaten "üzerine yaz" hedefi olarak istiyor mu (onay penceresi seçeneği kapatır).</summary>
    public bool IsReplaceTargetClaimed(string path)
    {
        lock (_lock)
        {
            return _entries.Any(other => !other.Removing && other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled)
                && SamePath(other.Item.ReplaceTarget, path));
        }
    }

    private List<string> ReservedPathsFor(Entry e)
    {
        var list = new List<string>();
        foreach (var other in _entries)
        {
            if (!ReferenceEquals(other, e) && !other.Removing && other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled)
                && other.Item.FinalPath is { } path)
            {
                list.Add(path);
            }
        }

        return list;
    }

    /// <summary>Hedef bir klasör ya da reparse point (sembolik bağ/junction) ise üzerine yazılmaz.</summary>
    private static string? ReplaceTargetProblem(string target)
    {
        try
        {
            var path = PathHelper.ToLongPath(target);
            if (Directory.Exists(path))
            {
                return "Hedef bir klasör olduğu için üzerine yazılmadı.";
            }

            if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                return "Hedef bir sembolik bağ (reparse point) olduğu için üzerine yazılmadı.";
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return "Hedef dosya denetlenemedi: " + ex.Message;
        }
    }

    /// <summary>
    /// Dosya indirmesi başarıyla bitti (hash doğrulaması motorda yapıldı); öğe <see cref="DownloadItem.ReplaceTarget"/> taşıyorsa tamamlanan
    /// (numaralı adlı) dosya asıl hedefin yerine taşınır. İlke: şüphede numaralı dosya kalır, eski dosyaya dokunulmaz. Sıra: ad/dizin/hedef denetimleri →
    /// yönetici kilidi altında çakışma denetimi + "taşıma sürüyor" → "değiştirmeye hazır" kaydı EŞZAMANLI ve başarıyla yazılır → hedef damgası yeniden
    /// okunur → taşıma. Herhangi biri başarısızsa numaralı dosya kalır, öğe Completed olur ve <see cref="DownloadItem.ReplaceNote"/> açıklar.
    /// </summary>
    private DownloadResult ApplyReplaceTarget(Entry e, Run run, DownloadResult result)
    {
        DownloadItem snapshot;
        lock (_lock)
        {
            snapshot = e.Item;
        }

        if (snapshot.Media != MediaKind.File || snapshot.ReplaceTarget is not { } target || SamePath(target, result.FilePath))
        {
            return result; // üzerine yazma istenmedi ya da motor zaten asıl adı kullandı
        }

        var problem = ReplaceNameProblem(target, result.FilePath) ?? ReplaceLocationProblem(snapshot, target, result.FilePath) ?? ReplaceTargetProblem(target);
        var moving = false;
        try
        {
            if (problem is null)
            {
                lock (_lock)
                {
                    problem = ReplaceClaimProblemLocked(e, target);
                    if (problem is null)
                    {
                        e.ReplaceMoving = moving = true; // aynı kilit altında: ikinci bir taşıma bu hedefe giremez
                    }
                }
            }

            var recovered = snapshot.ReplaceSourcePath is not null && SamePath(snapshot.ReplaceSourcePath, result.FilePath);
            if (problem is null && recovered)
            {
                // Kurtarma: hazır kaydındaki ÖZGÜN damga korunur (yeniden damgalanmaz); kaynak o kayıtla birebir değilse taşıma yok.
                if (StampOf(result.FilePath) != (snapshot.ReplaceSourceSize, snapshot.ReplaceSourceTicks))
                {
                    problem = "Önceki oturumda doğrulanan dosya değişmiş görünüyor; mevcut dosya değiştirilmedi.";
                }
            }
            else if (problem is null)
            {
                var (sourceSize, sourceTicks) = StampOf(result.FilePath); // yeni damga yalnız normal tamamlanmada (motor doğruladıktan sonra)
                if (!TryPersistReplaceReady(e, run, result.FilePath, sourceSize, sourceTicks))
                {
                    problem = "Değiştirme kaydı kuyruk dosyasına yazılamadığı için güvenle yapılamadı.";
                }
            }

            if (problem is null)
            {
                var (size, ticks) = StampOf(target);
                if (size != snapshot.ReplaceTargetSize || ticks != snapshot.ReplaceTargetWriteTicks)
                {
                    problem = "Dosya siz onayladıktan sonra değişti; üzerine yazılmadı.";
                }
            }

            if (problem is null)
            {
                try
                {
                    File.Move(PathHelper.ToLongPath(result.FilePath), PathHelper.ToLongPath(target), overwrite: true);
                    return result with { FilePath = target };
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    problem = $"Mevcut dosya değiştirilemedi (açık/kilitli olabilir): {ex.Message}";
                }
            }

            var note = $"{problem} Yeni dosya '{Path.GetFileName(result.FilePath)}' adıyla kaydedildi; mevcut dosya olduğu gibi duruyor.";
            ClearReplaceState(e, run, note);
            return result;
        }
        finally
        {
            if (moving)
            {
                lock (_lock)
                {
                    e.ReplaceMoving = false;
                }
            }
        }
    }

    /// <summary>"Değiştirmeye hazır" kaydını yazar ve kuyruk dosyasına eşzamanlı yazımın başarılı olduğunu doğrular; başarısızsa kaydı geri alır.</summary>
    private bool TryPersistReplaceReady(Entry e, Run run, string sourcePath, long? size, long? ticks)
    {
        if (size is null || ticks is null)
        {
            return false;
        }

        DownloadItem previous;
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run))
            {
                return false;
            }

            previous = e.Item;
            SetItem(e, previous with { ReplaceSourcePath = sourcePath, ReplaceSourceSize = size, ReplaceSourceTicks = ticks }, new Pending());
        }

        try
        {
            WriteQueueFile();
            DrainEvents();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Volatile.Write(ref _lastPersistError, ex);
            lock (_lock)
            {
                SetItem(e, e.Item with { ReplaceSourcePath = previous.ReplaceSourcePath, ReplaceSourceSize = previous.ReplaceSourceSize, ReplaceSourceTicks = previous.ReplaceSourceTicks }, new Pending());
            }

            DrainEvents();
            return false;
        }
    }

    private void ClearReplaceState(Entry e, Run run, string note)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(e.Run, run))
            {
                return;
            }

            SetItem(e, e.Item with { ReplaceSourcePath = null, ReplaceSourceSize = null, ReplaceSourceTicks = null, ReplaceNote = note }, new Pending());
        }

        DrainEvents();
    }

    /// <summary>Tamamlanan dosya hedefin kendisi ya da "ad (N).uzantı" kardeşi değilse (ör. ad sunucudan farklı seçildi) başka bir dosyanın yerine geçilmez.</summary>
    private static string? ReplaceNameProblem(string target, string completedPath)
    {
        var stem = Path.GetFileNameWithoutExtension(target);
        var extension = Path.GetExtension(target);
        var name = Path.GetFileName(completedPath);
        var ok = name.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) && name.EndsWith(")" + extension, StringComparison.OrdinalIgnoreCase)
            && name.Length > stem.Length + extension.Length + 3
            && name[(stem.Length + 2)..^(1 + extension.Length)].All(char.IsAsciiDigit);
        return ok ? null : "Dosya farklı bir adla indirildiği için mevcut dosya değiştirilmedi.";
    }

    /// <summary>Kaynak ve hedef aynı FİZİKSEL klasörde ve kayıt klasörünün fiziksel içinde olmalı (üst dizinde junction/symlink olmasın).</summary>
    private static string? ReplaceLocationProblem(DownloadItem item, string target, string completedPath)
    {
        var targetDirectory = Path.GetDirectoryName(Path.GetFullPath(target));
        var sourceDirectory = Path.GetDirectoryName(Path.GetFullPath(completedPath));
        if (targetDirectory is null || sourceDirectory is null
            || !string.Equals(targetDirectory, sourceDirectory, StringComparison.OrdinalIgnoreCase)
            || !SamePhysicalDirectory(targetDirectory, sourceDirectory)
            || !IsPhysicallyInside(targetDirectory, item.TargetFolder))
        {
            return "Klasör doğrulanamadı (başka klasör ya da bağlantı/junction) olduğu için mevcut dosya değiştirilmedi.";
        }

        return null;
    }

    /// <summary>Yönetici kilidi altında: hedef başka bir öğenin hedefi/taşıması ya da hazır kaydı ise engel.</summary>
    private string? ReplaceClaimProblemLocked(Entry e, string target)
    {
        foreach (var other in _entries)
        {
            if (ReferenceEquals(other, e) || other.Removing)
            {
                continue;
            }

            var unfinished = other.Item.State is not (DownloadState.Completed or DownloadState.Cancelled or DownloadState.Failed);
            if (SamePath(other.Item.FinalPath, target) && (other.Run is not null || unfinished)
                || SamePath(other.Item.PendingFinalPath, target)
                || unfinished && SamePath(other.Item.ReplaceTarget, target)
                || other.ReplaceMoving && SamePath(other.Item.ReplaceTarget, target)
                || other.Item.ReplaceSourcePath is not null && SamePath(other.Item.ReplaceTarget, target))
            {
                return "Hedef dosya şu anda başka bir indirmenin hedefi ya da değiştirilmesi sürdüğü için değiştirilmedi.";
            }
        }

        return null;
    }

    /// <summary>
    /// Çökme sonrası devam: yalnız kalıcı "değiştirmeye hazır" kaydı varsa karar verir. Kaynak dosya kayıtla birebir (yol, boyut, son yazma zamanı)
    /// eşleşiyorsa değiştirme tekrar denenir; kaynak yoksa ve hedef kaydedilen kaynağın damgasını taşıyorsa taşıma zaten yapılmıştır. Başka her durum
    /// (kayıt yok → normal akış; eşleşmeyen dosya → hata) hiçbir dosyaya dokunmaz.
    /// </summary>
    private static DownloadResult? TryRecoverReplacement(DownloadItem item)
    {
        if (item.Media != MediaKind.File || item.ReplaceTarget is not { } target || item.ReplaceSourcePath is not { } source
            || item.ReplaceSourceSize is not { } size || item.ReplaceSourceTicks is not { } ticks)
        {
            return null;
        }

        if (File.Exists(PathHelper.ToLongPath(source)))
        {
            if (StampOf(source) == ((long?)size, (long?)ticks))
            {
                return new DownloadResult(source, size, TimeSpan.Zero, item.Hash, Resumed: true);
            }
        }
        else if (StampOf(target) == ((long?)size, (long?)ticks))
        {
            // Taşıma yapılmış, "Completed" yazılamadan kesilmiş. Dosyaya dokunulmaz ama karar için aynı güvenlik denetimleri uygulanır.
            var targetDirectory = Path.GetDirectoryName(Path.GetFullPath(target));
            if (ReplaceTargetProblem(target) is null && targetDirectory is not null && IsPhysicallyInside(targetDirectory, item.TargetFolder))
            {
                return new DownloadResult(target, size, TimeSpan.Zero, item.Hash, Resumed: true);
            }
        }

        throw new BoltFetchException(BoltFetchErrorCode.UnsafePath,
            "Önceki oturumda tamamlanan dosya doğrulanamadı (değişmiş ya da kayıp); mevcut dosyaya dokunulmadı. İndirmeyi yeniden deneyebilirsiniz.");
    }
}
