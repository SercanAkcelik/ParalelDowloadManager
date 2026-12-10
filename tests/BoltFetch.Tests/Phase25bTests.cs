using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;
using BoltFetch.Storage;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

public sealed class Phase25bTests : IDisposable
{
    private const int Repetitions = 20;
    private const int Size = 64 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase25b-tests", Guid.NewGuid().ToString("N"));

    public Phase25bTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string CreateTarget(int iteration)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, iteration.ToString()));
        return Path.Combine(folder.FullName, "data.bin");
    }

    private static DownloadRequest Request(MockDownloadServer server, string target) => new()
    {
        Uri = server.FileUri,
        OutputPath = target,
        Connections = 1,
        HttpVersion = HttpVersionPreference.Http11,
        ExpectedSha256 = server.ExpectedSha256Hex,
    };

    private static async Task<string> HashAsync(string path)
    {
        await using var file = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(file)).ToLowerInvariant();
    }

    [Fact]
    public async Task Concurrent_different_urls_use_distinct_names_and_keep_each_payload()
    {
        for (var i = 0; i < Repetitions; i++)
        {
            var target = CreateTarget(i);
            var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var headersGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var firstServer = await MockDownloadServer.StartAsync(new MockServerOptions
            {
                Size = Size, Seed = 42, ContentGetHeadersGate = headersGate.Task,
            });
            await using var secondServer = await MockDownloadServer.StartAsync(new MockServerOptions
            {
                Size = Size, Seed = 43, ContentGetHeadersGate = headersGate.Task,
            });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var firstSelected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondSelected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<DownloadResult> DownloadAsync(MockDownloadServer server, TaskCompletionSource selected)
            {
                var control = new DownloadControl();
                control.TargetSelected += _ => selected.TrySetResult();
                await startGate.Task;
                return await new DownloadEngine().DownloadAsync(Request(server, target), cancellationToken: timeout.Token, control: control);
            }

            var first = DownloadAsync(firstServer, firstSelected);
            var second = DownloadAsync(secondServer, secondSelected);
            startGate.SetResult();

            // İlk seçilen hedefin kilidi, ikinci indirme hedefini seçene kadar tutulur.
            await Task.WhenAny(Task.WhenAll(firstSelected.Task, secondSelected.Task), first, second);
            headersGate.SetResult();
            var results = await Task.WhenAll(first, second);

            Assert.Equal(new[] { "data (1).bin", "data.bin" }, results.Select(r => Path.GetFileName(r.FilePath)).Order(StringComparer.Ordinal));
            Assert.Equal(firstServer.ExpectedSha256Hex, await HashAsync(results[0].FilePath));
            Assert.Equal(secondServer.ExpectedSha256Hex, await HashAsync(results[1].FilePath));
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(target)!).Length);
        }
    }

    [Fact]
    public async Task Second_call_for_same_url_leaves_the_active_partial_untouched()
    {
        for (var i = 0; i < Repetitions; i++)
        {
            var target = CreateTarget(i);
            var headersGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var server = await MockDownloadServer.StartAsync(new MockServerOptions
            {
                Size = Size, ContentGetHeadersGate = headersGate.Task,
            });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var request = Request(server, target);
            var first = new DownloadEngine().DownloadAsync(request, cancellationToken: timeout.Token);
            try
            {
                // İçerik isteği gönderildiğinde ilk motor .part'ı açmış ve journal'ı yayımlamıştır.
                while (!server.Requests.Any(r => r.Method == "GET" && r.GetHeader("Range") != "bytes=0-0"))
                {
                    if (first.IsCompleted)
                    {
                        await first;
                    }

                    await Task.Delay(10, timeout.Token);
                }

                var part = new FileInfo(ResumeJournal.PartPathFor(target));
                var meta = ResumeJournal.MetaPathFor(target);
                var partLength = part.Length;
                var metaBefore = await File.ReadAllBytesAsync(meta, timeout.Token);
                var second = new DownloadEngine(new DownloadEngineOptions
                {
                    WriterFactory = (_, _, _, _) => throw new InvalidOperationException("İkinci indirme .part yazıcısına ulaştı."),
                });
                var error = await Assert.ThrowsAsync<BoltFetchException>(() => second.DownloadAsync(request, cancellationToken: timeout.Token));
                Assert.Equal(BoltFetchErrorCode.DownloadInProgress, error.Code);
                part.Refresh();
                Assert.Equal(partLength, part.Length);
                Assert.Equal(metaBefore, await File.ReadAllBytesAsync(meta, timeout.Token));
            }
            finally
            {
                headersGate.TrySetResult();
                await first;
            }

            Assert.Equal(server.ExpectedSha256Hex, await HashAsync(target));
            Assert.Equal([target], Directory.GetFiles(Path.GetDirectoryName(target)!));
        }
    }
}
