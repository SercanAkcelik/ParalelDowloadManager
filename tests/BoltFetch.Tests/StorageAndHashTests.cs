using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Security;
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

    // ---- Hash doğrulama ----

    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private DownloadRequest HashReq(MockDownloadServer server, string? sha256 = null, string? hash = null, bool compute = false) =>
        new()
        {
            Uri = server.FileUri,
            Connections = 4,
            OutputPath = P("out.bin"),
            HttpVersion = HttpVersionPreference.Http11,
            ExpectedSha256 = sha256,
            ExpectedHash = hash,
            ComputeHash = compute,
        };

    private static DownloadEngine HashEngine() => new(new DownloadEngineOptions
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        ProgressInterval = TimeSpan.FromMilliseconds(50),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
    });

    private void AssertNoHashLeftovers()
    {
        Assert.False(File.Exists(P("out.bin.part")));
        Assert.False(File.Exists(ResumeJournal.MetaPathFor(P("out.bin"))));
        Assert.False(File.Exists(ResumeJournal.LockPathFor(P("out.bin"))));
    }

    [Fact]
    public async Task Hash_CorrectSha256_FileIsMoved_AndHashReported()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 2_500_000 });

        var result = await HashEngine().DownloadAsync(HashReq(server, sha256: server.ExpectedSha256Hex));

        Assert.Equal(P("out.bin"), result.FilePath);
        Assert.True(File.Exists(P("out.bin")));
        Assert.Equal(server.ExpectedSha256Hex, result.Sha256Hex);
        Assert.Equal("sha256", result.HashAlgorithm);
        AssertNoHashLeftovers();
    }

    [Fact]
    public async Task Hash_WrongSha256_FailsWithHashMismatch_NoFinalFile_PartAndMetaDeleted()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1_000_000 });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            HashEngine().DownloadAsync(HashReq(server, sha256: new string('0', 64))));

        Assert.Equal(BoltFetchErrorCode.HashMismatch, ex.Code);
        Assert.False(File.Exists(P("out.bin")));
        AssertNoHashLeftovers();
    }

    [Theory]
    [InlineData("upper")]
    [InlineData("prefix")]
    [InlineData("prefix-upper")]
    public async Task Hash_UppercaseHexAndPrefix_AreAccepted(string style)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 300_000 });
        var hex = server.ExpectedSha256Hex;
        var value = style switch
        {
            "upper" => hex.ToUpperInvariant(),
            "prefix" => "sha256:" + hex,
            _ => "SHA256:" + hex.ToUpperInvariant(),
        };

        var result = await HashEngine().DownloadAsync(HashReq(server, hash: value));

        Assert.True(File.Exists(P("out.bin")));
        Assert.Equal(hex, result.Hash);
    }

    [Fact]
    public async Task Hash_Sha512_CorrectAndWrong()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 700_000 });
        var sha512 = Convert.ToHexString(SHA512.HashData(DeterministicContent.Create(server.Options.Seed, server.Options.Size))).ToLowerInvariant();

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => HashEngine().DownloadAsync(HashReq(server, hash: new string('a', 128))));
        Assert.Equal(BoltFetchErrorCode.HashMismatch, ex.Code);
        Assert.False(File.Exists(P("out.bin")));
        AssertNoHashLeftovers();

        var result = await HashEngine().DownloadAsync(HashReq(server, hash: "sha512:" + sha512));
        Assert.Equal("sha512", result.HashAlgorithm);
        Assert.Equal(sha512, result.Hash);
        Assert.Null(result.Sha256Hex);
        Assert.True(File.Exists(P("out.bin")));
    }

    [Fact]
    public async Task Hash_EmptyFile_MatchesWellKnownDigest()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 0 });

        var result = await HashEngine().DownloadAsync(HashReq(server, sha256: EmptySha256));

        Assert.Equal(0, new FileInfo(P("out.bin")).Length);
        Assert.Equal(EmptySha256, result.Hash);
    }

    [Fact]
    public async Task Hash_ComputeHashFlag_ComputesWithoutExpectation_DefaultDoesNot()
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 200_000 });

        var plain = await HashEngine().DownloadAsync(HashReq(server));
        Assert.Null(plain.Hash);
        Assert.Null(plain.Sha256Hex);
        File.Delete(P("out.bin"));

        var computed = await HashEngine().DownloadAsync(HashReq(server, compute: true));
        Assert.Equal(server.ExpectedSha256Hex, computed.Sha256Hex);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("zz")]
    [InlineData("md5:d41d8cd98f00b204e9800998ecf8427e")]
    public async Task Hash_InvalidExpectedValue_FailsBeforeAnyRequest(string value)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { Size = 1000 });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => HashEngine().DownloadAsync(HashReq(server, hash: value)));

        Assert.Equal(BoltFetchErrorCode.InvalidHash, ex.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public void HashVerifier_TryParse_Rules()
    {
        var hex = new string('A', 64);
        Assert.True(HashVerifier.TryParse(hex, null, out var e) && e.Kind == HashKind.Sha256 && e.Hex == new string('a', 64));
        Assert.True(HashVerifier.TryParse("sha256:" + hex, null, out _));
        Assert.True(HashVerifier.TryParse(new string('b', 128), null, out e) && e.Kind == HashKind.Sha512);
        Assert.True(HashVerifier.TryParse(hex, HashKind.Sha256, out _));
        Assert.False(HashVerifier.TryParse(hex, HashKind.Sha512, out _));
        Assert.False(HashVerifier.TryParse("sha512:" + hex, null, out _)); // uzunluk algoritmayla uyuşmuyor
        Assert.False(HashVerifier.TryParse("sha256:" + hex, HashKind.Sha512, out _));
        Assert.False(HashVerifier.TryParse(new string('g', 64), null, out _));
        Assert.False(HashVerifier.TryParse("", null, out _));
        Assert.False(HashVerifier.TryParse(null, null, out _));
    }

    [Fact]
    public async Task HashVerifier_StreamsLargeFile_ReportsProgress_AndHonorsCancellation()
    {
        var path = P("big.bin");
        var data = DeterministicContent.Create(7, 3_500_000); // 1 MiB tamponun katı değil
        await File.WriteAllBytesAsync(path, data);
        var progress = new List<long>();

        var sha256 = await HashVerifier.ComputeHexAsync(path, HashKind.Sha256, new ListProgress(progress));
        var sha512 = await HashVerifier.ComputeHexAsync(path, HashKind.Sha512);

        Assert.Equal(Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), sha256);
        Assert.Equal(Convert.ToHexString(SHA512.HashData(data)).ToLowerInvariant(), sha512);
        Assert.Equal(data.Length, progress[^1]);
        Assert.True(progress.Count >= 3);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => HashVerifier.ComputeHexAsync(path, HashKind.Sha256, null, cts.Token));
    }

    [Fact]
    public async Task HashVerifier_EmptyFile()
    {
        var path = P("empty.bin");
        await File.WriteAllBytesAsync(path, []);
        Assert.Equal(EmptySha256, await HashVerifier.ComputeHexAsync(path, HashKind.Sha256));
        var (matches, actual) = await HashVerifier.VerifyAsync(path, HashVerifier.Parse(EmptySha256.ToUpperInvariant()));
        Assert.True(matches);
        Assert.Equal(EmptySha256, actual);
    }

    private sealed class ListProgress(List<long> list) : IProgress<long>
    {
        public void Report(long value) => list.Add(value);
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
