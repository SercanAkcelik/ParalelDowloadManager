using BoltFetch.Storage;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public sealed class StorageAndHashTests : IDisposable
{
    private const long GiB = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public StorageAndHashTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string P(string name = "f.part") => Path.Combine(_dir, name);

    private sealed class FakeDrive(long free, string format, bool sparse = false) : IDriveInfoProvider
    {
        public DriveDetails GetDriveDetails(string targetPath) => new(free, format, sparse);
    }

    private sealed class FakeSink(int diskFullAfterBytes) : IRandomAccessSink
    {
        public byte[] Data = new byte[1024];
        private int _written;

        public void SetLength(long length) => Data = new byte[length];

        public ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            lock (this)
            {
                if (_written + data.Length > diskFullAfterBytes)
                {
                    throw new IOException("Disk dolu", unchecked((int)0x80070070));
                }

                data.Span.CopyTo(Data.AsSpan((int)fileOffset));
                _written += data.Length;
            }

            return ValueTask.CompletedTask;
        }

        public void Flush()
        {
        }

        public void Dispose()
        {
        }
    }

    private static BoltFetchErrorCode CodeOf(Action a) => Assert.Throws<BoltFetchException>(a).Code;

    // ---- Preflight ----

    [Fact]
    public void Insufficient_space_is_reported_with_numbers()
    {
        var ex = Assert.Throws<BoltFetchException>(() => StoragePreflight.Check(P(), 1000, 0, new FakeDrive(999, "NTFS")));
        Assert.Equal(BoltFetchErrorCode.InsufficientDiskSpace, ex.Code);
        Assert.Contains("1000", ex.Message);
        Assert.Contains("999", ex.Message);
    }

    [Fact]
    public void Already_allocated_part_is_credited()
    {
        Assert.Equal(BoltFetchErrorCode.InsufficientDiskSpace,
            CodeOf(() => StoragePreflight.Check(P(), 1000, 0, new FakeDrive(400, "NTFS"))));
        StoragePreflight.Check(P(), 1000, 600, new FakeDrive(400, "NTFS"));
        Assert.Equal(BoltFetchErrorCode.InsufficientDiskSpace,
            CodeOf(() => StoragePreflight.Check(P(), 1000, 600, new FakeDrive(399, "NTFS"))));
    }

    [Fact]
    public void Fat32_rejects_over_limit_but_accepts_exact_limit()
    {
        var fat = new FakeDrive(long.MaxValue, "FAT32");
        Assert.Equal(BoltFetchErrorCode.FileTooLargeForFileSystem, CodeOf(() => StoragePreflight.Check(P(), 5 * GiB, 0, fat)));
        Assert.Equal(BoltFetchErrorCode.FileTooLargeForFileSystem, CodeOf(() => StoragePreflight.Check(P(), 4 * GiB, 0, fat)));
        StoragePreflight.Check(P(), 4 * GiB - 1, 0, fat);
    }

    [Fact]
    public void ExFat_allows_5GiB() => StoragePreflight.Check(P(), 5 * GiB, 0, new FakeDrive(long.MaxValue, "exFAT"));

    // ---- Writer ----

    [Theory]
    [InlineData("exFAT")]
    [InlineData("FAT32")]
    public async Task Sparse_not_applied_on_fat_family(string format)
    {
        await using var w = RandomAccessFileWriter.Open(P(), 1024, 0, new FakeDrive(long.MaxValue, format, sparse: false));
        Assert.False(w.SparseApplied);
        Assert.Equal(1024, new FileInfo(P()).Length);
    }

    [NtfsFact]
    public async Task Ntfs_sparse_applied_and_high_offset_write_is_correct()
    {
        const long total = GiB;
        const long offset = total - 4096;
        var data = DeterministicContent.Create(7, 4096);
        await using (var w = RandomAccessFileWriter.Open(P(), total))
        {
            Assert.True(w.SparseApplied);
            await w.WriteAsync(offset, data);
            await w.FlushAsync();
        }

        Assert.True((File.GetAttributes(P()) & FileAttributes.SparseFile) != 0);
        Assert.Equal(total, new FileInfo(P()).Length);
        await using var fs = new FileStream(P(), FileMode.Open, FileAccess.Read, FileShare.Read);
        fs.Position = offset;
        var read = new byte[4096];
        await fs.ReadExactlyAsync(read);
        Assert.Equal(data, read);
        fs.Position = 12345;
        var zero = new byte[16];
        await fs.ReadExactlyAsync(zero);
        Assert.All(zero, b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task Parallel_random_order_writes_produce_exact_content()
    {
        const int seed = 42;
        const int chunk = 64 * 1024;
        const int chunks = 64;
        const long total = (long)chunk * chunks;
        var order = Enumerable.Range(0, chunks).OrderBy(_ => Random.Shared.Next()).ToArray();

        await using (var w = RandomAccessFileWriter.Open(P(), total))
        {
            var tasks = Enumerable.Range(0, 16).Select(t => Task.Run(async () =>
            {
                for (var i = t; i < order.Length; i += 16)
                {
                    var buf = new byte[chunk];
                    var off = (long)order[i] * chunk;
                    DeterministicContent.Fill(seed, off, buf);
                    await w.WriteAsync(off, buf);
                }
            }));
            await Task.WhenAll(tasks);
            await w.FlushAsync();
        }

        Assert.Equal(DeterministicContent.Create(seed, total), await File.ReadAllBytesAsync(P()));
    }

    [Fact]
    public async Task Second_writer_on_same_file_fails()
    {
        await using var first = RandomAccessFileWriter.Open(P(), 4096);
        Assert.Throws<IOException>(() => RandomAccessFileWriter.Open(P(), 4096));
    }

    [Fact]
    public async Task Disk_full_throws_coded_exception_and_earlier_writes_persist()
    {
        var sink = new FakeSink(diskFullAfterBytes: 200);
        await using var w = new RandomAccessFileWriter(sink);
        sink.SetLength(1000);
        var a = DeterministicContent.Create(1, 100);
        var b = DeterministicContent.Create(2, 100);
        await w.WriteAsync(0, a);
        await w.WriteAsync(500, b);

        var ex = await Assert.ThrowsAsync<BoltFetchException>(async () => await w.WriteAsync(100, new byte[50]));
        Assert.Equal(BoltFetchErrorCode.DiskFull, ex.Code);
        var inner = Assert.IsType<IOException>(ex.InnerException);
        Assert.Equal(unchecked((int)0x80070070), inner.HResult);

        Assert.Equal(a, sink.Data[..100]);
        Assert.Equal(b, sink.Data[500..600]);
        Assert.All(sink.Data[100..500], x => Assert.Equal(0, x)); // başarısız yazım iz bırakmadı
    }

    [Fact]
    public async Task Other_io_exceptions_pass_through()
    {
        var sink = new ThrowingSink();
        await using var w = new RandomAccessFileWriter(sink);
        await Assert.ThrowsAsync<IOException>(async () => await w.WriteAsync(0, new byte[1]));
    }

    private sealed class ThrowingSink : IRandomAccessSink
    {
        public void SetLength(long length) { }

        public ValueTask WriteAsync(long fileOffset, ReadOnlyMemory<byte> data, CancellationToken ct) =>
            throw new IOException("başka", unchecked((int)0x80070005));

        public void Flush() { }

        public void Dispose() { }
    }

    // ---- Dosya adı önceliği ----

    [Fact]
    public void Filename_prefers_original_url_segment_over_signed_final_segment()
    {
        var orig = new Uri("https://example.com/files/data.iso");
        var final = new Uri("https://cdn.example.net/signed/tok1");
        Assert.Equal("data.iso", FilenameSanitizer.Resolve(null, final, orig));
        Assert.Equal("cd.bin", FilenameSanitizer.Resolve("attachment; filename=cd.bin", final, orig));
        Assert.Equal("tok1", FilenameSanitizer.Resolve(null, final, new Uri("https://example.com/")));
        Assert.Equal("download", FilenameSanitizer.Resolve(null, new Uri("https://a.example/"), new Uri("https://b.example/")));
    }
}

/// <summary>Windows + %TEMP% NTFS değilse atlanır.</summary>
public sealed class NtfsFactAttribute : FactAttribute
{
    public NtfsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()
            || !SystemDriveInfoProvider.Instance.GetDriveDetails(Path.GetTempPath()).DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
        {
            Skip = "Windows + NTFS %TEMP% gerekli.";
        }
    }
}
