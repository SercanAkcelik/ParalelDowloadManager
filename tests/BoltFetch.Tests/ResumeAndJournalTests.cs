using System.Globalization;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Telemetry;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public sealed class ResumeAndJournalTests : IDisposable
{
    private const long Size = 6L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public ResumeAndJournalTests() => Directory.CreateDirectory(_dir);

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

    private string Out(string name = "out.bin") => Path.Combine(_dir, name);

    private string Meta(string name = "out.bin") => ResumeJournal.MetaPathFor(Out(name));

    private string Part(string name = "out.bin") => ResumeJournal.PartPathFor(Out(name));

    private static DownloadEngineOptions Opts() => new()
    {
        MinSplitBytes = 64 * 1024,
        ConnectionCostFactor = 0,
        RetryBaseDelay = TimeSpan.FromMilliseconds(10),
        ProgressInterval = TimeSpan.FromMilliseconds(50),
        SnapshotInterval = TimeSpan.FromMilliseconds(100),
    };

    private DownloadRequest Req(
        MockDownloadServer server, ResumeMode mode = ResumeMode.Auto, bool force = false, string? name = null, int connections = 4) =>
        new()
        {
            Uri = server.FileUri,
            Connections = connections,
            OutputPath = Out(name ?? "out.bin"),
            HttpVersion = HttpVersionPreference.Http11,
            ResumeMode = mode,
            ForceResume = force,
        };

    private static Task<MockDownloadServer> Start(MockServerOptions? options = null) =>
        MockDownloadServer.StartAsync(options ?? new MockServerOptions { Size = Size, BytesPerSecond = 1024 * 1024 });

    private sealed class CancelAtProgress(CancellationTokenSource cts, long threshold) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value)
        {
            if (value.PersistedBytes >= threshold && !cts.IsCancellationRequested)
            {
                ThreadPool.QueueUserWorkItem(_ => cts.Cancel());
            }
        }
    }

    /// <summary>İndirmeyi persisted >= eşik olunca iptal eder (olay tabanlı; sabit bekleme yok). Sunucu hız sınırı sonra kaldırılır.</summary>
    private async Task CancelMidwayAsync(MockDownloadServer server, DownloadRequest request, long threshold = 1536 * 1024)
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DownloadEngine(Opts()).DownloadAsync(request, new CancelAtProgress(cts, threshold), cts.Token));
        server.Options.BytesPerSecond = null;
    }

    private static string Sha256Hex(int seed, long size) => Convert.ToHexString(DeterministicContent.Sha256(seed, size)).ToLowerInvariant();

    private static async Task<string> HashFileAsync(string path)
    {
        await using var fs = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
    }

    private DownloadMetadata LoadMeta(string name = "out.bin")
    {
        var (status, meta) = ResumeJournal.TryLoad(Out(name));
        Assert.Equal(JournalLoadStatus.Ok, status);
        return meta!;
    }

    private void AssertNoLeftovers(string name = "out.bin")
    {
        Assert.False(File.Exists(Meta(name)));
        Assert.False(File.Exists(Meta(name) + ".tmp"));
        Assert.False(File.Exists(ResumeJournal.LockPathFor(Out(name))));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    private static List<(long From, long To)> RangedGets(MockDownloadServer server, int skip = 0)
    {
        var list = new List<(long, long)>();
        foreach (var r in server.Requests.Skip(skip))
        {
            if (r.Method == "GET" && r.GetHeader("Range") is { } range && range.StartsWith("bytes=", StringComparison.Ordinal))
            {
                var parts = range["bytes=".Length..].Split('-');
                var from = long.Parse(parts[0], CultureInfo.InvariantCulture);
                var to = parts[1].Length == 0 ? long.MaxValue : long.Parse(parts[1], CultureInfo.InvariantCulture);
                if (!(from == 0 && to == 0))
                {
                    list.Add((from, to));
                }
            }
        }

        return list;
    }

    /// <summary>Meta'daki her segmentin [Start, PersistedOffset) aralığı .part içinde DeterministicContent ile birebir aynı olmalı (K1).</summary>
    private void AssertPartMatchesMeta(int seed, string name = "out.bin")
    {
        var meta = LoadMeta(name);
        using var fs = new FileStream(Part(name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[64 * 1024];
        var expected = new byte[64 * 1024];
        foreach (var s in meta.Segments)
        {
            for (var pos = s.Start; pos < s.PersistedOffset; pos += buffer.Length)
            {
                var count = (int)Math.Min(buffer.Length, s.PersistedOffset - pos);
                fs.Position = pos;
                fs.ReadExactly(buffer, 0, count);
                DeterministicContent.Fill(seed, pos, expected.AsSpan(0, count));
                Assert.True(buffer.AsSpan(0, count).SequenceEqual(expected.AsSpan(0, count)), $"[{pos}, {pos + count}) beklenen içerikle uyuşmuyor");
            }
        }
    }

    [Fact]
    public async Task CancelMidway_JournalMatchesDisk_ThenResumeCompletes_WithoutRerequestingPersistedRanges()
    {
        await using var server = await Start();
        var seed = server.Options.Seed;

        await CancelMidwayAsync(server, Req(server));

        var meta = LoadMeta();
        var persisted = meta.Segments.Sum(s => s.PersistedOffset - s.Start);
        Assert.InRange(persisted, 1, Size - 1);
        Assert.Equal(Size, meta.TotalBytes);
        Assert.Equal(ResumeValidatorKind.StrongETag, meta.ValidatorKind);
        Assert.Equal(server.FileUri.AbsoluteUri, meta.Url);
        Assert.Equal("out.bin", meta.FileName);
        Assert.False(File.Exists(Out()));
        Assert.False(File.Exists(ResumeJournal.LockPathFor(Out()))); // kilit iptalde bırakılır
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        AssertPartMatchesMeta(seed);

        var before = server.Requests.Count;
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.True(result.Resumed);
        Assert.Equal(Out(), result.FilePath);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.False(File.Exists(Part()));
        AssertNoLeftovers();

        foreach (var (from, to) in RangedGets(server, before))
        {
            foreach (var s in meta.Segments.Where(s => s.PersistedOffset > s.Start))
            {
                Assert.False(from < s.PersistedOffset && to >= s.Start, $"[{from}-{to}] zaten yazılmış [{s.Start}, {s.PersistedOffset}) aralığını yeniden istedi");
            }
        }
    }

    [Fact]
    public async Task Meta_IsAlwaysReadableAndMonotonic_WhileDownloadRuns()
    {
        await using var server = await Start(new MockServerOptions { Size = 4L * 1024 * 1024, BytesPerSecond = 1024 * 1024 });
        var task = new DownloadEngine(Opts()).DownloadAsync(Req(server));

        long last = 0;
        var okReads = 0;
        while (!task.IsCompleted)
        {
            var (status, meta) = ResumeJournal.TryLoad(Out());
            Assert.NotEqual(JournalLoadStatus.Corrupt, status); // atomik değiştirme: yarım dosya görülmez
            if (status == JournalLoadStatus.Ok)
            {
                var sum = meta!.Segments.Sum(s => s.PersistedOffset - s.Start);
                Assert.True(sum >= last, "journal ilerlemesi geriledi");
                last = sum;
                okReads++;
            }

            await Task.Delay(5);
        }

        await task;
        Assert.True(okReads > 0);
        AssertNoLeftovers();
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("truncated")]
    [InlineData("version")]
    public async Task CorruptMeta_AutoSkipsToNextName_WithoutDeleting_RequiredRefuses(string variant)
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));

        var json = await File.ReadAllTextAsync(Meta());
        var broken = variant switch
        {
            "garbage" => "{ bu json degil",
            "truncated" => json[..(json.Length / 2)],
            _ => json.Replace("\"FormatVersion\": 1", "\"FormatVersion\": 99", StringComparison.Ordinal),
        };
        Assert.NotEqual(json, broken);
        await File.WriteAllTextAsync(Meta(), broken);

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Required)));
        Assert.Equal(BoltFetchErrorCode.CorruptJournal, ex.Code);
        Assert.True(File.Exists(Part())); // reddedildi ama veri silinmedi

        // Bozuk journal kimin olduğu bilinemeyen bir indirmeye ait olabilir: Auto onu "benim" saymaz, silmez, sonraki adaya geçer.
        var partBefore = await File.ReadAllBytesAsync(Part());
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));
        Assert.False(result.Resumed);
        Assert.Equal(Out("out (1).bin"), result.FilePath);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out("out (1).bin")));
        Assert.Equal(broken, await File.ReadAllTextAsync(Meta())); // bozuk meta ve .part dokunulmadan duruyor
        Assert.Equal(partBefore, await File.ReadAllBytesAsync(Part()));
        AssertNoLeftovers("out (1).bin");
    }

    [Fact]
    public async Task PartSizeMismatch_AutoRestartsFresh_RequiredRefuses()
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));
        await using (var fs = new FileStream(Part(), FileMode.Open, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(Size + 10);
        }

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Required)));
        Assert.Equal(BoltFetchErrorCode.CorruptJournal, ex.Code);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));
        Assert.False(result.Resumed);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task SecondConcurrentDownload_ToSameTarget_FailsWithDownloadInProgress()
    {
        await using var server = await Start();
        using var cts = new CancellationTokenSource();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new CallbackProgress(p =>
        {
            if (p.PersistedBytes > 0)
            {
                firstStarted.TrySetResult();
            }
        });
        var first = new DownloadEngine(Opts()).DownloadAsync(Req(server), progress, cts.Token);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(File.Exists(ResumeJournal.LockPathFor(Out())));
        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));
        Assert.Equal(BoltFetchErrorCode.DownloadInProgress, ex.Code);
        var ex2 = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Never)));
        Assert.Equal(BoltFetchErrorCode.DownloadInProgress, ex2.Code);

        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // Kilit bırakıldı; ilk indirmenin journal'ı ikinci denemeden zarar görmedi ve devam edilebilir.
        server.Options.BytesPerSecond = null;
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));
        Assert.True(result.Resumed);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
    }

    private sealed class CallbackProgress(Action<DownloadProgress> action) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => action(value);
    }

    [Fact]
    public void Acquire_Twice_ForSamePath_Throws_AndLockFileIsRemovedOnDispose()
    {
        var target = Out("x.bin");
        var journal = ResumeJournal.Acquire(target);
        Assert.True(File.Exists(ResumeJournal.LockPathFor(target)));
        var ex = Assert.Throws<BoltFetchException>(() => ResumeJournal.Acquire(target));
        Assert.Equal(BoltFetchErrorCode.DownloadInProgress, ex.Code);
        journal.Dispose();
        Assert.False(File.Exists(ResumeJournal.LockPathFor(target)));
        ResumeJournal.Acquire(target).Dispose();
    }

    [Fact]
    public async Task WeakETag_YoungLastModified_FirstRunWorks_ResumeIsRefused_ForceResumeCompletesWithWarning()
    {
        await using var server = await Start(new MockServerOptions
        {
            Size = Size,
            BytesPerSecond = 1024 * 1024,
            WeakETag = true,
            ETag = "\"weak-1\"",
            DateMinusLastModified = TimeSpan.FromSeconds(10),
        });

        await CancelMidwayAsync(server, Req(server));

        Assert.Equal(ResumeValidatorKind.None, LoadMeta().ValidatorKind);
        Assert.DoesNotContain(server.Requests, r => r.HasHeader("If-Range")); // doğrulayıcı yok: If-Range gönderilmez
        Assert.DoesNotContain(server.Requests, r => (r.GetHeader("If-Range") ?? string.Empty).Contains("weak-1", StringComparison.Ordinal));

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));
        Assert.Equal(BoltFetchErrorCode.ResumeNotSafe, ex.Code);
        Assert.Equal(JournalLoadStatus.Ok, ResumeJournal.TryLoad(Out()).Status); // journal korunur
        Assert.False(File.Exists(Out()));

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, force: true));
        Assert.True(result.Resumed);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task WeakETag_OldLastModified_SendsDateIfRange_AndResumeCompletes()
    {
        var lastModified = new DateTimeOffset(2025, 1, 1, 12, 30, 45, TimeSpan.Zero);
        await using var server = await Start(new MockServerOptions
        {
            Size = Size,
            BytesPerSecond = 1024 * 1024,
            WeakETag = true,
            ETag = "\"weak-2\"",
            LastModified = lastModified,
            DateMinusLastModified = TimeSpan.FromSeconds(120),
        });
        var expectedDate = lastModified.UtcDateTime.ToString("R", CultureInfo.InvariantCulture);

        await CancelMidwayAsync(server, Req(server));
        Assert.Equal(ResumeValidatorKind.LastModified, LoadMeta().ValidatorKind);

        var before = server.Requests.Count;
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.True(result.Resumed);
        Assert.Empty(result.Warnings);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        var ranged = server.Requests.Where(r => r.Method == "GET" && r.HasHeader("Range")).ToList();
        Assert.NotEmpty(ranged);
        Assert.All(ranged, r => Assert.Equal(expectedDate, r.GetHeader("If-Range")));
        Assert.NotEmpty(RangedGets(server, before));
        Assert.DoesNotContain(server.Requests, r => (r.GetHeader("If-Range") ?? string.Empty).Contains("W/", StringComparison.Ordinal));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task StrongETag_SendsIfRange_OnEverySegmentRequest_FirstDownloadToo()
    {
        await using var server = await Start(new MockServerOptions { Size = 3L * 1024 * 1024 });

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.False(result.Resumed);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        var ranged = server.Requests.Where(r => r.Method == "GET" && r.HasHeader("Range")).ToList();
        Assert.True(ranged.Count >= 2);
        Assert.All(ranged, r => Assert.Equal("\"mock-etag-v1\"", r.GetHeader("If-Range")));
        Assert.DoesNotContain(server.Requests, r => r.Method == "HEAD" && r.HasHeader("If-Range"));
    }

    [Fact]
    public async Task WeakETag_IsNeverSentAsIfRange()
    {
        await using var server = await Start(new MockServerOptions
        {
            Size = 2L * 1024 * 1024,
            WeakETag = true,
            DateMinusLastModified = TimeSpan.FromSeconds(5),
        });

        await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.NotEmpty(server.Requests);
        Assert.DoesNotContain(server.Requests, r => r.HasHeader("If-Range"));
    }

    [Fact]
    public async Task ContentChangedAfterCancel_ETagDiffers_ResumeFailsWithRemoteFileChanged_AndJournalIsInvalidated()
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));
        server.Options.ETag = "\"mock-etag-v2\"";
        server.Options.Seed = 43;

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));

        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, ex.Code);
        Assert.False(File.Exists(Out()));
        Assert.False(File.Exists(Meta()));
        Assert.False(File.Exists(ResumeJournal.LockPathFor(Out())));

        // Geçersiz kılınan journal bir daha kullanılamaz: Required reddeder, Auto yeni içeriği baştan indirir.
        var required = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Required)));
        Assert.Equal(BoltFetchErrorCode.NothingToResume, required.Code);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));
        Assert.False(result.Resumed);
        Assert.Equal(Sha256Hex(43, Size), await HashFileAsync(Out()));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task ContentChangedAfterCancel_SizeDiffers_ResumeFailsWithRemoteFileChanged()
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));
        server.Options.Size = Size + 4096;

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));

        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, ex.Code);
        Assert.False(File.Exists(Out()));
        Assert.False(File.Exists(Meta()));
    }

    [Fact]
    public async Task IfRangeMismatch_Returns200_WhileEtagAndSizeLookUnchanged_IsRemoteFileChanged_AndJournalIsInvalidated()
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));
        server.Options.IfRangeAlwaysMismatch = true; // probe aynı ETag/boyutu görür; segment GET'leri If-Range'e rağmen tam 200 alır

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() => new DownloadEngine(Opts()).DownloadAsync(Req(server)));

        Assert.Equal(BoltFetchErrorCode.RemoteFileChanged, ex.Code);
        Assert.False(File.Exists(Out()));
        Assert.False(File.Exists(Meta())); // K4: journal geçersiz
        Assert.False(File.Exists(ResumeJournal.LockPathFor(Out())));
    }

    [Fact]
    public async Task ResumeModeNever_StartsOver_AndDiscardsOldPart()
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));
        Assert.Contains(LoadMeta().Segments, s => s.PersistedOffset > s.Start);

        var before = server.Requests.Count;
        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Never));

        Assert.False(result.Resumed);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        Assert.Contains(RangedGets(server, before), g => g.From == 0); // baştan istendi
        AssertNoLeftovers();
    }

    [Fact]
    public async Task ResumeModeRequired_WithoutJournal_Fails()
    {
        await using var server = await Start(new MockServerOptions { Size = 1024 * 1024 });

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Required)));

        Assert.Equal(BoltFetchErrorCode.NothingToResume, ex.Code);
        Assert.False(File.Exists(Part()));
        Assert.False(File.Exists(Meta()));
        Assert.False(File.Exists(ResumeJournal.LockPathFor(Out())));
    }

    [Fact]
    public async Task ConflictingTargetName_ResumeKeepsJournalName_NoSuffixAdded()
    {
        await using var server = await Start();
        await File.WriteAllTextAsync(Out(), "eski");

        await CancelMidwayAsync(server, Req(server));
        Assert.True(File.Exists(Part("out (1).bin")));
        Assert.Equal("out (1).bin", LoadMeta("out (1).bin").FileName);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.True(result.Resumed);
        Assert.Equal(Out("out (1).bin"), result.FilePath);
        Assert.False(File.Exists(Out("out (2).bin")));
        Assert.Equal("eski", await File.ReadAllTextAsync(Out()));
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out("out (1).bin")));
        AssertNoLeftovers("out (1).bin");
    }

    [Fact]
    public async Task ConflictingTargetName_DifferentUrlJournal_IsNotHijacked()
    {
        await using var server = await Start();
        await using var other = await Start(new MockServerOptions { Size = 1024 * 1024 });
        await CancelMidwayAsync(server, Req(server)); // out.bin.part + journal (server URL'si)

        var otherRequest = Req(other);
        var result = await new DownloadEngine(Opts()).DownloadAsync(otherRequest);

        Assert.False(result.Resumed);
        Assert.Equal(Out("out (1).bin"), result.FilePath);
        Assert.Equal(JournalLoadStatus.Ok, ResumeJournal.TryLoad(Out()).Status); // ilk indirmenin journal'ı bozulmadı
        Assert.True(File.Exists(Part())); // .part'ı silinmedi
        Assert.Equal(server.FileUri.AbsoluteUri, LoadMeta().Url);
    }

    [Fact]
    public async Task ConflictingTargetName_LockedCandidateWithoutJournal_IsSkipped()
    {
        await using var server = await Start(new MockServerOptions { Size = 1024 * 1024 });
        using var foreign = ResumeJournal.Acquire(Out()); // başka bir indirme bu adı tutuyor (journal'ı henüz yok)

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.Equal(Out("out (1).bin"), result.FilePath);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out("out (1).bin")));
        Assert.True(File.Exists(ResumeJournal.LockPathFor(Out()))); // yabancı kilit bozulmadı
    }

    [Fact]
    public async Task ServerLosesRangeSupport_AutoRestartsFreshWithWarning_RequiredKeepsFilesAndFails()
    {
        await using var server = await Start();
        await CancelMidwayAsync(server, Req(server));
        Assert.True(File.Exists(Part()));
        server.Options.AcceptRanges = false; // sunucu Range desteğini kaybetti

        var ex = await Assert.ThrowsAsync<BoltFetchException>(() =>
            new DownloadEngine(Opts()).DownloadAsync(Req(server, ResumeMode.Required)));
        Assert.Equal(BoltFetchErrorCode.RangeNotHonored, ex.Code);
        Assert.True(File.Exists(Part()));
        Assert.Equal(JournalLoadStatus.Ok, ResumeJournal.TryLoad(Out()).Status);

        var result = await new DownloadEngine(Opts()).DownloadAsync(Req(server));

        Assert.False(result.Resumed);
        Assert.NotEmpty(result.Warnings);
        Assert.Equal(Out(), result.FilePath);
        Assert.Equal(server.ExpectedSha256Hex, await HashFileAsync(Out()));
        AssertNoLeftovers();
    }
}
