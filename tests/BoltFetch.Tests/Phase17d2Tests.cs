using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using BoltFetch.Ipc;
using BoltFetch.NativeMessaging;

namespace BoltFetch.Tests;

/// <summary>Faz 17d2: NativeHost pipe yokken beklemeden başlatır, pipe çıkınca hızlı bağlanır.</summary>
[SupportedOSPlatform("windows")]
public sealed class Phase17d2Tests
{
    private sealed class LaunchBackend(Func<bool> pipeExists, PipeSendResult sendResult = PipeSendResult.Accepted) : INativeHostBackend
    {
        public int Sends { get; private set; }

        public int Launches { get; private set; }

        public long FirstSendTicks { get; private set; }

        public long LaunchTicks { get; private set; }

        public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            if (Sends++ == 0)
            {
                FirstSendTicks = Stopwatch.GetTimestamp();
            }

            return Task.FromResult(sendResult);
        }

        public bool TryLaunchApp()
        {
            Launches++;
            LaunchTicks = Stopwatch.GetTimestamp();
            return true;
        }

        public bool PipeExists() => pipeExists();
    }

    private static byte[] Frame()
    {
        var body = Encoding.UTF8.GetBytes("{\"v\":1,\"url\":\"https://example.com/a\",\"start\":true}");
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    private static Task<int> Run(NativeHostSession session) =>
        session.RunAsync([BrowserExtension.Origin], new MemoryStream(Frame()), new MemoryStream());

    [Fact]
    public async Task PipeMissing_LaunchesWithoutFirstSend_AndConnectsQuicklyWhenPipeAppears()
    {
        // Zamanlama testi: tam paralel yükte tek bir ölçüm kırpılabilir; 3 denemeden en az biri sınırda olmalı
        // (eski 250 ms yoklama hiçbir denemede 75 ms'yi geçemez).
        var best = double.MaxValue;
        for (var attempt = 0; attempt < 3 && best > 75; attempt++)
        {
            var appearAt = long.MaxValue;
            var backend = new LaunchBackend(() => Stopwatch.GetTimestamp() >= appearAt);
            var session = new NativeHostSession(backend) { ConnectTimeout = TimeSpan.FromSeconds(30) }; // eski yol olsaydı 30 sn beklerdi
            var code = await Task.Run(async () =>
            {
                var task = Run(session);
                while (backend.Launches == 0)
                {
                    await Task.Delay(1);
                }

                appearAt = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20; // başlatmadan 50 ms sonra pipe belirir
                return await task;
            });

            Assert.Equal(0, code);
            Assert.Equal(1, backend.Launches);
            Assert.Equal(1, backend.Sends);
            Assert.True(backend.FirstSendTicks > backend.LaunchTicks); // ilk gönderim başlatmadan sonra
            best = Math.Min(best, (backend.FirstSendTicks - appearAt) * 1000.0 / Stopwatch.Frequency);
        }

        Assert.InRange(best, 0, 75); // pipe'ın görünmesinden ilk gönderime: 20 ms yoklama + zamanlayıcı kırpıntısı
    }

    [Fact]
    public async Task LaunchWindow_IsHardBound_PipeExistsButNeverAnswers()
    {
        var backend = new HangingBackend();
        var session = new NativeHostSession(backend) { LaunchRetryWindow = TimeSpan.FromMilliseconds(200), ConnectTimeout = TimeSpan.FromSeconds(30) };
        var sw = Stopwatch.StartNew();
        Assert.Equal(1, await Run(session));
        Assert.InRange(sw.ElapsedMilliseconds, 150, 1500); // gönderim kalan süreyle iptal edilir (30 sn beklenmez)
    }

    private sealed class HangingBackend : INativeHostBackend
    {
        private int _sends;

        public async Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _sends) == 1)
            {
                return PipeSendResult.NotListening;
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return PipeSendResult.Error; // gerçek istemci de iptali Error'a çevirir
            }

            return PipeSendResult.Accepted;
        }

        public bool TryLaunchApp() => true;
    }

    [Fact]
    public async Task PipeMissing_NeverAppears_TimesOutWithoutSending()
    {
        var backend = new LaunchBackend(() => false);
        var session = new NativeHostSession(backend) { LaunchRetryWindow = TimeSpan.FromMilliseconds(100) };
        Assert.Equal(1, await Run(session));
        Assert.Equal(1, backend.Launches);
        Assert.Equal(0, backend.Sends);
    }

    [Fact]
    public async Task PipePresent_SendsFirst_NoLaunch()
    {
        var backend = new LaunchBackend(() => true);
        Assert.Equal(0, await Run(new NativeHostSession(backend)));
        Assert.Equal(0, backend.Launches);
        Assert.Equal(1, backend.Sends);
    }

    [Fact]
    public async Task PipePresentButNotListening_KeepsOldPath_ThenLaunches()
    {
        var results = new Queue<PipeSendResult>([PipeSendResult.NotListening, PipeSendResult.Accepted]);
        var backend = new SequenceBackend(results);
        Assert.Equal(0, await Run(new NativeHostSession(backend) { RetryInterval = TimeSpan.FromMilliseconds(5) }));
        Assert.Equal(1, backend.Launches);
        Assert.Equal(2, backend.Sends);
    }

    private sealed class SequenceBackend(Queue<PipeSendResult> results) : INativeHostBackend
    {
        public int Sends { get; private set; }

        public int Launches { get; private set; }

        public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            Sends++;
            return Task.FromResult(results.Dequeue());
        }

        public bool TryLaunchApp()
        {
            Launches++;
            return true;
        }
    }

    [Fact]
    public async Task TwoHostsRacing_BothLaunch_BothDelivered()
    {
        // Pipe, iki host da başlatmayı yaptıktan sonra görünür: iki başlatma kesin (yarış).
        var up = 0;
        var launches = 0;
        var sent = 0;
        void OnLaunch()
        {
            if (Interlocked.Increment(ref launches) == 2)
            {
                Volatile.Write(ref up, 1);
            }
        }

        var a = new RacingBackend(() => Volatile.Read(ref up) == 1, OnLaunch, () => Interlocked.Increment(ref sent));
        var b = new RacingBackend(() => Volatile.Read(ref up) == 1, OnLaunch, () => Interlocked.Increment(ref sent));
        var codes = await Task.WhenAll(Run(new NativeHostSession(a)), Run(new NativeHostSession(b)));
        Assert.All(codes, c => Assert.Equal(0, c));
        Assert.Equal(2, launches);
        Assert.Equal(2, sent);
    }

    private sealed class RacingBackend(Func<bool> exists, Action onLaunch, Action onSend) : INativeHostBackend
    {
        public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            onSend();
            return Task.FromResult(PipeSendResult.Accepted);
        }

        public bool TryLaunchApp()
        {
            onLaunch();
            return true;
        }

        public bool PipeExists() => exists();
    }

    [Fact]
    public async Task RealPipeExists_FalseThenTrue_AndBusyCountsAsExisting()
    {
        var name = "BoltFetchTest17d2." + Guid.NewGuid().ToString("N");
        Assert.False(SingleInstancePipeClient.PipeExists(name));

        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Assert.True(SingleInstancePipeClient.PipeExists(name));

        var wait = server.WaitForConnectionAsync();
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(2000);
        await wait;
        Assert.True(SingleInstancePipeClient.PipeExists(name)); // tek örnek dolu (meşgul): hâlâ "var"
    }
}
