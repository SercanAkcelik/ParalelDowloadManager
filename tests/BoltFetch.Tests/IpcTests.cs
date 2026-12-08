using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Runtime.Versioning;
using BoltFetch.Ipc;

namespace BoltFetch.Tests;

/// <summary>Faz 11a: komut satırı ayrıştırma, URL doğrulama, IPC çerçevesi ve (Windows) pipe sunucu/istemci.</summary>
public sealed class IpcTests
{
    // ---- Argüman ayrıştırma ----

    [Fact]
    public void Parse_NoArgs_IsShow() => Assert.Equal(CommandKind.Show, CommandLineRequest.Parse([]).Kind);

    [Fact]
    public void Parse_Add_And_Start()
    {
        var r = CommandLineRequest.Parse(["--add", "https://example.com/a.zip"]);
        Assert.Equal(CommandKind.Add, r.Kind);
        Assert.Equal("https://example.com/a.zip", r.Url!.AbsoluteUri);
        Assert.False(r.Start);

        var s = CommandLineRequest.Parse(["--start", "--add", "http://example.com/b"]);
        Assert.Equal(CommandKind.Add, s.Kind);
        Assert.True(s.Start);
    }

    [Theory]
    [InlineData("--add")]
    [InlineData("--bogus")]
    [InlineData("https://example.com/a")]
    [InlineData("--start")]
    public void Parse_Invalid_Single(string arg) => Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse([arg]).Kind);

    [Fact]
    public void Parse_Invalid_Combinations()
    {
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--add", "http://a/x", "http://b/y"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--add", "--add", "http://a/x"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--add", "http://a/x", "--foo"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--start", "http://a/x"]).Kind);
    }

    [Theory]
    [InlineData("ftp://example.com/a")]
    [InlineData("file:///C:/x.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pw@example.com/a")]
    [InlineData("https://user@example.com/a")]
    [InlineData("/relative/path")]
    [InlineData("not a url")]
    [InlineData("")]
    public void Parse_Add_RejectsBadUrl(string url) => Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--add", url]).Kind);

    [Fact]
    public void UrlValidator_LengthLimit()
    {
        var ok = "http://example.com/" + new string('a', UrlValidator.MaxUrlLength - 19);
        Assert.Equal(UrlValidator.MaxUrlLength, ok.Length);
        Assert.True(UrlValidator.TryValidate(ok, out _, out _));
        Assert.False(UrlValidator.TryValidate(ok + "a", out _, out _));
    }

    // ---- Çerçeve / mesaj ----

    private static byte[] Frame(byte[] body)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    private static byte[] Frame(string json) => Frame(Encoding.UTF8.GetBytes(json));

    private static Task<CommandLineRequest> Read(byte[] bytes) => IpcProtocol.ReadMessageAsync(new MemoryStream(bytes));

    [Fact]
    public async Task Protocol_RoundTrip()
    {
        var ms = new MemoryStream();
        await IpcProtocol.WriteMessageAsync(ms, new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/a?b=c"), true));
        await IpcProtocol.WriteMessageAsync(ms, CommandLineRequest.Show);
        ms.Position = 0;
        var add = await IpcProtocol.ReadMessageAsync(ms);
        Assert.Equal(CommandKind.Add, add.Kind);
        Assert.Equal("https://example.com/a?b=c", add.Url!.AbsoluteUri);
        Assert.True(add.Start);
        Assert.Null(add.Capture);
        Assert.Equal(CommandKind.Show, (await IpcProtocol.ReadMessageAsync(ms)).Kind);
    }

    [Fact]
    public async Task Protocol_RoundTripsRefreshAndSize()
    {
        using var stream = new MemoryStream();
        var capture = new CaptureOptions { Refresh = true, TotalBytes = 5_000_000_001, Cookie = "secret=sentinel" };
        var request = new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/a"), false, Capture: capture);
        await IpcProtocol.WriteMessageAsync(stream, request);
        stream.Position = 0;

        Assert.Equal(capture, (await IpcProtocol.ReadMessageAsync(stream)).Capture);
        Assert.DoesNotContain("5000000001", capture.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel", capture.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"refresh\":true", true, null)]
    [InlineData("\"size\":123", false, 123L)]
    public async Task Protocol_CaptureFieldsWorkIndependently(string fields, bool refresh, long? size)
    {
        var request = await Read(Frame("{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.com/a\"," + fields + "}"));
        Assert.NotNull(request.Capture);
        Assert.False(request.Capture.IsEmpty);
        Assert.Equal(refresh, request.Capture.Refresh);
        Assert.Equal(size, request.Capture.TotalBytes);
    }

    [Theory]
    [InlineData("\"refresh\":\"sentinel\"")]
    [InlineData("\"refresh\":1")]
    [InlineData("\"size\":0")]
    [InlineData("\"size\":-1")]
    [InlineData("\"size\":1.5")]
    [InlineData("\"size\":9223372036854775808")]
    [InlineData("\"size\":\"sentinel\"")]
    public async Task Protocol_RejectsInvalidCaptureFieldsWithoutEchoingInput(string fields)
    {
        var frame = Frame("{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.com/a\"," + fields + "}");
        var error = await Assert.ThrowsAsync<IpcProtocolException>(() => Read(frame));
        Assert.DoesNotContain("sentinel", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"v\":1,\"url\":\"https://example.com/a\"}", false, null)]
    [InlineData("{\"refresh\":true,\"size\":5000000001}", true, 5_000_000_001L)]
    public void NativeCaptureMetadata_AcceptsOptionalFields(string body, bool refresh, long? size)
    {
        Assert.True(NativeCaptureMetadata.TryParse(Encoding.UTF8.GetBytes(body), out var metadata, out _));
        Assert.Equal(refresh, metadata.Refresh);
        Assert.Equal(size, metadata.TotalBytes);
    }

    [Theory]
    [InlineData("{\"refresh\":\"sentinel\"}")]
    [InlineData("{\"refresh\":null}")]
    [InlineData("{\"size\":0}")]
    [InlineData("{\"size\":1.5}")]
    [InlineData("{\"size\":9223372036854775808}")]
    public void NativeCaptureMetadata_RejectsInvalidFieldsWithoutEchoingInput(string body)
    {
        Assert.False(NativeCaptureMetadata.TryParse(Encoding.UTF8.GetBytes(body), out _, out var error));
        Assert.DoesNotContain("sentinel", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"v\":1}")]
    [InlineData("{\"v\":2,\"kind\":\"show\"}")]
    [InlineData("{\"v\":0,\"kind\":\"show\"}")]
    [InlineData("{\"kind\":\"show\"}")]
    [InlineData("{\"v\":1,\"kind\":\"delete\"}")]
    [InlineData("{\"v\":1,\"kind\":\"add\"}")]
    [InlineData("{\"v\":1,\"kind\":\"add\",\"url\":\"ftp://example.com/a\"}")]
    [InlineData("{\"v\":1,\"kind\":\"add\",\"url\":\"file:///C:/a\"}")]
    [InlineData("{\"v\":1,\"kind\":\"add\",\"url\":\"https://u:p@example.com/a\"}")]
    [InlineData("{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.com/a\"} trailing")]
    public async Task Protocol_RejectsBadMessages(string json) =>
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read(Frame(json)));

    [Fact]
    public async Task Protocol_RejectsInvalidUtf8() =>
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read(Frame([0x7B, 0xFF, 0xFE, 0x7D])));

    [Fact]
    public async Task Protocol_RejectsTruncatedPrefixAndBody()
    {
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read([1, 0]));
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read([]));
        var frame = Frame("{\"v\":1,\"kind\":\"show\"}");
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read(frame[..^3]));
    }

    [Fact]
    public async Task Protocol_RejectsOversizedAndBadLengths_WithoutReadingBody()
    {
        var big = new byte[4 + IpcProtocol.MaxMessageBytes + 1];
        BinaryPrimitives.WriteInt32LittleEndian(big, IpcProtocol.MaxMessageBytes + 1);
        var ms = new MemoryStream(big);
        await Assert.ThrowsAsync<IpcProtocolException>(() => IpcProtocol.ReadMessageAsync(ms));
        Assert.Equal(4, ms.Position); // gövde okunmadı

        var negative = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(negative, -1);
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read(negative));
        await Assert.ThrowsAsync<IpcProtocolException>(() => Read(new byte[4])); // uzunluk 0
    }

    [Fact]
    public async Task Protocol_AcceptsExactlyMaxSize()
    {
        // 64 KiB'lik JSON, ama URL 4096'dan kısa kalmalı: dolgu "show" mesajına ek alanla yapılır.
        var prefix = "{\"v\":1,\"kind\":\"show\",\"pad\":\"";
        var suffix = "\"}";
        var json = prefix + new string('x', IpcProtocol.MaxMessageBytes - prefix.Length - suffix.Length) + suffix;
        Assert.Equal(IpcProtocol.MaxMessageBytes, Encoding.UTF8.GetByteCount(json));
        Assert.Equal(CommandKind.Show, (await Read(Frame(json))).Kind);
    }
}

/// <summary>Faz 11a: Windows'a özel pipe sunucu/istemci testleri (Windows değilse atlanır).</summary>
[SupportedOSPlatform("windows")]
public sealed class IpcPipeTests
{

    private static byte[] Frame(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    private static string NewPipeName() => "BoltFetch.Tests." + Guid.NewGuid().ToString("N");

    private static async Task<PipeSendResult> Send(string name, CommandLineRequest request) =>
        await SingleInstancePipeClient.SendAsync(name, request, TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Pipe_RoundTrip()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var received = new List<CommandLineRequest>();
        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, r =>
        {
            lock (received)
            {
                received.Add(r);
            }

            return true;
        });
        server.Start();

        var serverPid = 0;
        var result = await SingleInstancePipeClient.SendAsync(
            name, new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/f.bin"), true), TimeSpan.FromSeconds(5), pid => serverPid = pid);
        Assert.Equal(PipeSendResult.Accepted, result);
        Assert.Equal(Environment.ProcessId, serverPid);
        Assert.Equal(PipeSendResult.Accepted, await Send(name, CommandLineRequest.Show));

        lock (received)
        {
            Assert.Equal(2, received.Count);
            Assert.Equal("https://example.com/f.bin", received[0].Url!.AbsoluteUri);
            Assert.True(received[0].Start);
            Assert.Equal(CommandKind.Show, received[1].Kind);
        }
    }

    [Fact]
    public async Task Pipe_HandlerCanReject()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, _ => false);
        server.Start();
        Assert.Equal(PipeSendResult.Rejected, await Send(name, CommandLineRequest.Show));
    }

    [Fact]
    public async Task Pipe_ThrowingHandler_IsRejected_ServerKeepsAccepting()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var calls = 0;
        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, _ =>
        {
            if (Interlocked.Increment(ref calls) <= 2)
            {
                throw new InvalidOperationException("işleyici hatası");
            }

            return true;
        });
        server.Start();

        Assert.Equal(PipeSendResult.Rejected, await Send(name, CommandLineRequest.Show));
        Assert.Equal(PipeSendResult.Rejected, await Send(name, CommandLineRequest.Show));
        Assert.Equal(PipeSendResult.Accepted, await Send(name, CommandLineRequest.Show));
        Assert.Equal(PipeSendResult.Accepted, await Send(name, new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/a.bin"))));
    }

    [Fact]
    public async Task Pipe_ClientDropsRightAfterConnect_ServerKeepsAccepting()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, _ => true);
        server.Start();

        for (var i = 0; i < 3; i++)
        {
            await using var dropped = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await dropped.ConnectAsync(5000);
        }

        Assert.Equal(PipeSendResult.Accepted, await Send(name, CommandLineRequest.Show));
    }

    [Fact]
    public async Task Pipe_NotListening_And_SecondServerCannotSquat()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = NewPipeName();
        Assert.Equal(PipeSendResult.NotListening, await SingleInstancePipeClient.SendAsync(name, CommandLineRequest.Show, TimeSpan.FromMilliseconds(300)));

        await using var first = new SingleInstancePipeServer(name, _ => true);
        first.Start();
        await using var second = new SingleInstancePipeServer(name, _ => true);
        Assert.ThrowsAny<Exception>(second.Start); // FirstPipeInstance: ad zaten alınmış
        Assert.Equal(PipeSendResult.Accepted, await Send(name, CommandLineRequest.Show));
    }

    [Fact]
    public async Task Pipe_SilentClient_DoesNotBlockNextMessage()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var accepted = 0;
        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, _ =>
        {
            Interlocked.Increment(ref accepted);
            return true;
        }, TimeSpan.FromMilliseconds(500));
        server.Start();

        await using var silent = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await silent.ConnectAsync(5000);
        // hiçbir şey yazmadan bekler; sunucu zaman aşımından sonra sıradakini kabul etmeli

        Assert.Equal(PipeSendResult.Accepted, await Send(name, CommandLineRequest.Show));
        Assert.Equal(1, accepted);
    }

    [Fact]
    public async Task Pipe_OversizedAndGarbage_ThenValidMessageAccepted()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var accepted = 0;
        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, _ =>
        {
            Interlocked.Increment(ref accepted);
            return true;
        }, TimeSpan.FromMilliseconds(500));
        server.Start();

        // 1) 128 KiB gövde bildiren ama 64 KiB sınırını aşan mesaj → red / bağlantı kopması
        await using (var big = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            await big.ConnectAsync(5000);
            var payload = new byte[4 + 128 * 1024];
            BinaryPrimitives.WriteInt32LittleEndian(payload, 128 * 1024);
            try
            {
                await big.WriteAsync(payload);
                var reply = new byte[1];
                var n = await big.ReadAsync(reply);
                Assert.True(n == 0 || reply[0] == IpcProtocol.Rejected);
            }
            catch (IOException)
            {
                // sunucu bağlantıyı kesti; kabul edilebilir
            }
        }

        // 2) geçersiz JSON → red
        await using (var bad = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            await bad.ConnectAsync(5000);
            await bad.WriteAsync(Frame("{nope"));
            var reply = new byte[1];
            Assert.Equal(1, await bad.ReadAsync(reply));
            Assert.Equal(IpcProtocol.Rejected, reply[0]);
        }

        // 3) kesik mesaj: önek var, gövde yok, istemci kapanır
        await using (var cut = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            await cut.ConnectAsync(5000);
            await cut.WriteAsync(new byte[] { 40, 0, 0, 0, (byte)'{' });
        }

        Assert.Equal(PipeSendResult.Accepted, await Send(name, new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/ok"), false)));
        Assert.Equal(1, accepted);
    }

    [Fact]
    public async Task Pipe_LiveDacl_AllowsOnlyCurrentUser()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = NewPipeName();
        await using var server = new SingleInstancePipeServer(name, _ => true);
        server.Start();
        var me = WindowsIdentity.GetCurrent().User!;

        var security = server.GetLiveSecurity();
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        var allows = rules.Where(r => r.AccessControlType == AccessControlType.Allow).ToList();
        Assert.NotEmpty(allows);
        Assert.Equal(me, security.GetOwner(typeof(SecurityIdentifier))); // istemcinin CurrentUserOnly sahip denetimi için
        Assert.All(allows, r => Assert.Equal(me, r.IdentityReference));
        Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny
            && r.IdentityReference.Equals(new SecurityIdentifier(WellKnownSidType.NetworkSid, null)));

        // Dinleyen sonraki örnek de aynı DACL'i taşımalı (bir bağlantıdan sonra).
        Assert.Equal(PipeSendResult.Accepted, await Send(name, CommandLineRequest.Show));
        var after = server.GetLiveSecurity().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>();
        Assert.All(after.Where(r => r.AccessControlType == AccessControlType.Allow), r => Assert.Equal(me, r.IdentityReference));
    }

    [Fact]
    public void Pipe_NameContainsSidAndSession()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var name = SingleInstancePipe.DefaultPipeName();
        Assert.StartsWith("BoltFetch.Desktop." + WindowsIdentity.GetCurrent().User!.Value + ".", name);
        Assert.Matches(@"\.\d+$", name);
    }
}
