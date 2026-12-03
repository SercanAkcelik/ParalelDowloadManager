using Microsoft.Win32.SafeHandles;

namespace BoltFetch.Storage;

/// <summary>
/// Hedef dosyaya pozisyonel (eşzamanlı, farklı ofsetlere güvenli) yazım. Dosya FileShare.None ile kilitlenir (G4).
/// </summary>
public sealed class RandomAccessFileWriter : IAsyncDisposable
{
    private const int ErrorDiskFull = unchecked((int)0x80070070);
    private const int ErrorHandleDiskFull = unchecked((int)0x80070027);
    private const int Enospc = 28;

    private readonly IRandomAccessSink _sink;
    private int _disposed;

    /// <summary>Sink üzerinden yazan writer (test/özel hedefler). Uzunluk ayarlanmaz; çağıran yapar.</summary>
    public RandomAccessFileWriter(IRandomAccessSink sink, bool sparseApplied = false)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        SparseApplied = sparseApplied;
    }

    /// <summary>NTFS'te FSCTL_SET_SPARSE başarıyla uygulandı (ya da dosya zaten sparse'tı).</summary>
    public bool SparseApplied { get; }

    /// <summary>
    /// Ön kontrolleri yapar, dosyayı açar (OpenOrCreate, FileShare.None), uygunsa sparse yapar ve
    /// uzunluğu <paramref name="totalBytes"/> yapar.
    /// </summary>
    public static RandomAccessFileWriter Open(
        string path, long totalBytes, long alreadyAllocatedBytes = 0, IDriveInfoProvider? driveInfo = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var fullPath = Path.GetFullPath(path);
        var details = StoragePreflight.Check(fullPath, totalBytes, alreadyAllocatedBytes, driveInfo);

        // FSCTL_SET_SPARSE, overlapped (FileOptions.Asynchronous) bir handle üzerinde lpOverlapped=NULL ile
        // çağrılırsa tanımsız davranıştır; bu yüzden sparse önce ayrı bir SENKRON handle ile uygulanır.
        var sparse = false;
        if (details.SupportsSparse && OperatingSystem.IsWindows())
        {
            sparse = TryApplySparse(fullPath);
        }

        var handle = File.OpenHandle(
            PathHelper.ToLongPath(fullPath), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous);
        try
        {
            var sink = new FileHandleSink(handle);
            var writer = new RandomAccessFileWriter(sink, sparse);
            try
            {
                if (RandomAccess.GetLength(handle) != totalBytes)
                {
                    writer.Translate(() => sink.SetLength(totalBytes));
                }
            }
            catch
            {
                sink.Dispose();
                throw;
            }

            return writer;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static bool TryApplySparse(string fullPath)
    {
        using var syncHandle = File.OpenHandle(
            PathHelper.ToLongPath(fullPath), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, FileOptions.None);
        return (File.GetAttributes(fullPath) & FileAttributes.SparseFile) != 0
            || NativeMethods.TrySetSparse(syncHandle);
    }

    /// <summary>Verilen ofsete yazar. Disk dolarsa <see cref="BoltFetchErrorCode.DiskFull"/> fırlatır.</summary>
    public async ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fileOffset);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        try
        {
            await _sink.WriteAsync(fileOffset, data, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex) when (IsDiskFull(ex))
        {
            throw DiskFullException(ex);
        }
    }

    /// <summary>Dosya uzunluğunu ayarlar (ör. bilinmeyen boyutlu indirmede kısa gövde sonrası kırpma).</summary>
    public void SetLength(long length)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        Translate(() => _sink.SetLength(length));
    }

    /// <summary>Yazılanları diske zorlar (FlushFileBuffers / fsync).</summary>
    public ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new ValueTask(Task.Run(() => Translate(_sink.Flush), cancellationToken));
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _sink.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    internal static bool IsDiskFull(IOException ex) =>
        ex.HResult == ErrorDiskFull
        || ex.HResult == ErrorHandleDiskFull
        || (!OperatingSystem.IsWindows() && ex.HResult == Enospc);

    private static BoltFetchException DiskFullException(IOException inner) =>
        new(BoltFetchErrorCode.DiskFull, "Disk doldu; yazma tamamlanamadı. Yer açıp indirmeye devam edebilirsiniz.", inner: inner);

    private void Translate(Action action)
    {
        try
        {
            action();
        }
        catch (IOException ex) when (IsDiskFull(ex))
        {
            throw DiskFullException(ex);
        }
    }
}
