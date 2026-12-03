using Microsoft.Win32.SafeHandles;

namespace BoltFetch.Storage;

/// <summary>Pozisyonel yazım hedefi; testte disk-full simülasyonu için sahte uygulanır.</summary>
public interface IRandomAccessSink : IDisposable
{
    void SetLength(long length);

    ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    void Flush();
}

/// <summary><see cref="SafeFileHandle"/> üzerinde <see cref="RandomAccess"/> ile çalışan gerçek hedef.</summary>
public sealed class FileHandleSink(SafeFileHandle handle) : IRandomAccessSink
{
    public void SetLength(long length) => RandomAccess.SetLength(handle, length);

    public ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken cancellationToken) =>
        RandomAccess.WriteAsync(handle, data, fileOffset, cancellationToken);

    public void Flush() => RandomAccess.FlushToDisk(handle);

    public void Dispose() => handle.Dispose();
}
