using System.Text;
using System.Text.Json;
using BoltFetch.Engine;
using BoltFetch.Models;

namespace BoltFetch.Storage;

public enum JournalLoadStatus
{
    /// <summary>Meta dosyası yok.</summary>
    Missing,

    /// <summary>Okundu ve yapısal olarak tutarlı.</summary>
    Ok,

    /// <summary>Var ama okunamadı: bozuk/yarım JSON, desteklenmeyen sürüm ya da tutarsız segmentler.</summary>
    Corrupt,
}

/// <summary>
/// Resume journal'ı (<c>{final}.part.idm.meta</c>). <see cref="IDownloadStateSink"/> üzerinden yalnız PersistedOffset
/// içeren anlık görüntüleri alır (K1: motor değerleri göndermeden önce diske zorlamıştır).
/// <para>Yazım atomiktir: <c>.tmp</c> → fsync → <c>File.Move(overwrite)</c>. Meta dosyası her yazımda yeniden oluştuğundan
/// eşzamanlı başlatma kilidi ayrı bir <c>.part.lock</c> dosyasıdır (FileShare.None + DeleteOnClose, G4).</para>
/// </summary>
public sealed class ResumeJournal : IDownloadStateSink, IDisposable
{
    public const string MetaSuffix = ".part.idm.meta";
    public const string LockSuffix = ".part.lock";
    public const string PartSuffix = ".part";
    private const string TmpSuffix = ".tmp";
    private const int MoveAttempts = 8;
    private const int SharingViolationHResult = unchecked((int)0x80070020);
    private const int LockViolationHResult = unchecked((int)0x80070021);
    private const int LinuxWouldBlock = 11;
    private const int MacOsWouldBlock = 35;

    private readonly Lock _gate = new();
    private readonly string _finalPath;
    private readonly TimeProvider _time;
    private FileStream? _lock;
    private DownloadMetadata? _metadata;
    private SegmentRecord[]? _lastWritten;
    private bool _active;

    private ResumeJournal(string finalPath, FileStream lockStream, TimeProvider time)
    {
        _finalPath = finalPath;
        _lock = lockStream;
        _time = time;
    }

    public static string PartPathFor(string finalPath) => finalPath + PartSuffix;

    public static string MetaPathFor(string finalPath) => finalPath + MetaSuffix;

    public static string LockPathFor(string finalPath) => finalPath + LockSuffix;

    public string MetaPath => MetaPathFor(_finalPath);

    /// <summary>Journal anlık görüntüleri yazılıyor mu (Begin çağrıldı ve silinmedi).</summary>
    public bool IsActive
    {
        get { lock (_gate) { return _active; } }
    }

    /// <summary>
    /// Hedef için kilit dosyasını alır. Başka bir süreç/örnek tutuyorsa <see cref="BoltFetchErrorCode.DownloadInProgress"/>.
    /// Kilit, .part yazıcısından ÖNCE alınmalı; ondan SONRA bırakılmalıdır.
    /// </summary>
    public static ResumeJournal Acquire(string finalPath, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(finalPath);
        var lockPath = LockPathFor(finalPath);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var stream = new FileStream(
                    PathHelper.ToLongPath(lockPath), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1,
                    FileOptions.DeleteOnClose);
                return new ResumeJournal(finalPath, stream, time ?? TimeProvider.System);
            }
            catch (IOException ex) when (
                ex.HResult is SharingViolationHResult or LockViolationHResult
                || (OperatingSystem.IsLinux() && ex.HResult == LinuxWouldBlock)
                || (OperatingSystem.IsMacOS() && ex.HResult == MacOsWouldBlock))
            {
                // Dosyanın varlığı sorgulanana kadar kilit sahibi dosyayı kapatıp kaldırmış olabilir.
                // Unix'te FileStream, flock çakışmasının EWOULDBLOCK errno değerini doğrudan HResult olarak verir.
                throw new BoltFetchException(
                    BoltFetchErrorCode.DownloadInProgress,
                    $"'{finalPath}' için başka bir indirme zaten çalışıyor (kilit: {lockPath}).", inner: ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                // Windows: önceki sahibin DeleteOnClose kilit dosyası silinmeyi beklerken açma "erişim reddedildi" verir.
                // Kısa süre yeniden dene; sürüyorsa kilit dosyası hâlâ oradadır (başka indirme) → DownloadInProgress; yoksa gerçek yetki hatası.
                if (attempt < 5)
                {
                    Thread.Sleep(20 * attempt);
                    continue;
                }

                if (File.Exists(PathHelper.ToLongPath(lockPath)))
                {
                    throw new BoltFetchException(
                        BoltFetchErrorCode.DownloadInProgress,
                        $"'{finalPath}' için başka bir indirme zaten çalışıyor ya da kilit dosyası siliniyor (kilit: {lockPath}).", inner: ex);
                }

                throw;
            }
        }
    }

    /// <summary>Meta dosyasını okur (yazıcının atomik değiştirmesini engellememek için FileShare.Delete ile).</summary>
    public static (JournalLoadStatus Status, DownloadMetadata? Metadata) TryLoad(string finalPath)
    {
        var path = PathHelper.ToLongPath(MetaPathFor(finalPath));
        byte[] bytes;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bytes = new byte[fs.Length];
                fs.ReadExactly(bytes);
                break;
            }
            catch (FileNotFoundException)
            {
                return (JournalLoadStatus.Missing, null);
            }
            catch (DirectoryNotFoundException)
            {
                return (JournalLoadStatus.Missing, null);
            }
            catch (EndOfStreamException)
            {
                return (JournalLoadStatus.Corrupt, null);
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(20 * attempt); // yazıcının değiştirme penceresi; kalıcıysa IOException çağırana ulaşır (bozuk SAYILMAZ)
            }
        }

        try
        {
            ReadOnlySpan<byte> json = bytes;
            var bom = Encoding.UTF8.Preamble;
            var meta = JsonSerializer.Deserialize(
                json.StartsWith(bom) ? json[bom.Length..] : json, BoltFetchJsonContext.Default.DownloadMetadata);
            return meta is not null && IsConsistent(meta) ? (JournalLoadStatus.Ok, meta) : (JournalLoadStatus.Corrupt, null);
        }
        catch (JsonException)
        {
            return (JournalLoadStatus.Corrupt, null);
        }
    }

    private static bool IsConsistent(DownloadMetadata meta)
    {
        if (meta.FormatVersion != DownloadMetadata.CurrentFormatVersion || meta.TotalBytes <= 0 || meta.Segments is not { Count: > 0 })
        {
            return false;
        }

        long expectedStart = 0;
        foreach (var s in meta.Segments)
        {
            if (s is null || s.Start != expectedStart || s.End <= s.Start || s.PersistedOffset < s.Start || s.PersistedOffset > s.End)
            {
                return false;
            }

            expectedStart = s.End;
        }

        // Doğrulayıcı türü ile değeri tutarlı olmalı (G3): güçlü ETag türü + yok/zayıf ETag, LastModified türü + yok değer = bozuk.
        switch (meta.ValidatorKind)
        {
            case ResumeValidatorKind.StrongETag
                when string.IsNullOrEmpty(meta.ETag) || meta.ETag.StartsWith("W/", StringComparison.OrdinalIgnoreCase):
                return false;
            case ResumeValidatorKind.LastModified when meta.LastModified is null:
                return false;
        }

        return expectedStart == meta.TotalBytes;
    }

    /// <summary>Journal'ı etkinleştirir ve ilk meta dosyasını hemen yazar (.part zaten açılmış olmalı).</summary>
    public void Begin(DownloadMetadata metadata, IReadOnlyList<SegmentRecord> segments)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        lock (_gate)
        {
            _metadata = metadata;
            if (metadata.CreatedAt == default)
            {
                metadata.CreatedAt = _time.GetUtcNow();
            }

            _active = true;
            Write(segments);
        }
    }

    public ValueTask SnapshotAsync(
        IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_active)
            {
                return ValueTask.CompletedTask;
            }

            if (outcome == DownloadOutcome.Failed && errorCode == BoltFetchErrorCode.RemoteFileChanged)
            {
                DeleteLocked(); // K4: uzak dosya değişti; bu journal bir daha kullanılamaz.
                return ValueTask.CompletedTask;
            }

            // Periyodik görüntü değişmediyse diske dokunma; durum bildiren sonuçlar her zaman yazılır.
            if (outcome == DownloadOutcome.Periodic && IsSameAsLast(segments))
            {
                return ValueTask.CompletedTask;
            }

            Write(segments);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Meta (ve artık .tmp) dosyasını siler; sonraki anlık görüntüler yok sayılır. Kilit korunur.</summary>
    public void Delete()
    {
        lock (_gate)
        {
            DeleteLocked();
        }
    }

    /// <summary>Kilidi bırakır (DeleteOnClose kilit dosyasını siler). Meta'ya dokunmaz.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _active = false;
            _lock?.Dispose();
            _lock = null;
        }
    }

    /// <summary>
    /// Mevcut meta dosyasını TEK okumayla okuyup <paramref name="mutate"/> ile değiştirir ve atomik (.tmp → fsync → replace) yazar; segmentler
    /// olduğu gibi kalır. <paramref name="mutate"/> false dönerse (sahiplik/uyum reddi) hiçbir şey yazılmaz. Meta okunamıyor/bozuksa hiçbir şey
    /// yazılmaz ve durum <see cref="JournalLoadStatus"/> olarak döner. Çağıran <see cref="Acquire"/> kilidini tutmalıdır;
    /// yazım hatası (G/Ç) çağırana ulaşır, dosya bu durumda değişmemiştir.
    /// </summary>
    /// <returns><c>Written</c>: dosya gerçekten yeniden yazıldı (yalnız Status Ok iken ve mutate true döndüyse).</returns>
    public static (JournalLoadStatus Status, bool Written) Rewrite(string finalPath, Func<DownloadMetadata, bool> mutate, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        var (status, meta) = TryLoad(finalPath);
        if (status != JournalLoadStatus.Ok)
        {
            return (status, false);
        }

        if (!mutate(meta!))
        {
            return (JournalLoadStatus.Ok, false);
        }

        meta!.UpdatedAt = (time ?? TimeProvider.System).GetUtcNow();
        WriteMetaFile(MetaPathFor(finalPath), JsonSerializer.SerializeToUtf8Bytes(meta, BoltFetchJsonContext.Default.DownloadMetadata));
        return (JournalLoadStatus.Ok, true);
    }

    /// <summary>Bu hedefin meta/tmp (ve istenirse .part) dosyalarını siler. Çağıran kilidi tutmalıdır.</summary>
    public static void DiscardFiles(string finalPath, bool includePart)
    {
        TryDelete(MetaPathFor(finalPath) + TmpSuffix);
        TryDelete(MetaPathFor(finalPath));
        if (includePart)
        {
            TryDelete(PartPathFor(finalPath));
        }
    }

    private void DeleteLocked()
    {
        _active = false;
        _lastWritten = null;
        TryDelete(MetaPath + TmpSuffix);
        TryDelete(MetaPath);
    }

    /// <summary>
    /// <see cref="DiscardFiles"/>'ın katı sürümü: önce meta geçersiz kılınır; silinemezse (paylaşım ihlali vb.) <c>.part</c>'a DOKUNULMAZ
    /// ve hata fırlatılır (eski journal + yeni/boş .part eşleşmesi oluşmaz). Meta silindikten sonra .part silinemezse de hata verilir.
    /// </summary>
    public static void DiscardFilesStrict(string finalPath)
    {
        TryDelete(MetaPathFor(finalPath) + TmpSuffix);
        var meta = MetaPathFor(finalPath);
        try
        {
            File.Delete(PathHelper.ToLongPath(meta));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.DiskWriteFailed,
                $"Eski devam bilgisi silinemedi ({ex.Message}); kısmi indirmeye dokunulmadı. Dosyayı kullanan programı kapatıp yeniden deneyin.", inner: ex);
        }

        try
        {
            File.Delete(PathHelper.ToLongPath(PartPathFor(finalPath)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BoltFetchException(
                BoltFetchErrorCode.DiskWriteFailed, $"Kısmi indirme dosyası silinemedi: {ex.Message}", inner: ex);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(PathHelper.ToLongPath(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // En iyi çaba: meta kalırsa bir sonraki başlatmada tutarsızlık denetimi zaten yakalar.
        }
    }

    private bool IsSameAsLast(IReadOnlyList<SegmentRecord> segments)
    {
        if (_lastWritten is not { } last || last.Length != segments.Count)
        {
            return false;
        }

        for (var i = 0; i < last.Length; i++)
        {
            var s = segments[i];
            if (last[i].Start != s.Start || last[i].End != s.End || last[i].PersistedOffset != s.PersistedOffset)
            {
                return false;
            }
        }

        return true;
    }

    private void Write(IReadOnlyList<SegmentRecord> segments)
    {
        var meta = _metadata!;
        var copy = new SegmentRecord[segments.Count];
        for (var i = 0; i < copy.Length; i++)
        {
            var s = segments[i];
            copy[i] = new SegmentRecord { Start = s.Start, End = s.End, PersistedOffset = s.PersistedOffset };
        }

        meta.Segments = [.. copy];
        meta.UpdatedAt = _time.GetUtcNow();
        var json = JsonSerializer.SerializeToUtf8Bytes(meta, BoltFetchJsonContext.Default.DownloadMetadata);
        WriteMetaFile(MetaPath, json);
        _lastWritten = copy;
    }

    private static void WriteMetaFile(string metaFilePath, byte[] json)
    {
        var metaPath = PathHelper.ToLongPath(metaFilePath);
        var tmpPath = metaPath + TmpSuffix;
        using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(json);
            fs.Flush(flushToDisk: true);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(tmpPath, metaPath, overwrite: true); // aynı dizinde atomik değiştirme
                break;
            }
            catch (Exception ex) when (attempt < MoveAttempts && ex is IOException or UnauthorizedAccessException)
            {
                // Bir okuyucu/antivirüs hedefi anlık tutuyor olabilir.
                Thread.Sleep(10 * attempt);
            }
        }
    }
}
