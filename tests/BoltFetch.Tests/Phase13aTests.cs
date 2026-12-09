using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BoltFetch.Integration;
using BoltFetch.Ipc;
using BoltFetch.NativeMessaging;

namespace BoltFetch.Tests;

/// <summary>Faz 13a: native messaging çerçeveleme/doğrulama, host oturumu, pipe eki, tarayıcı kaydı, uzantı kimliği.</summary>
public sealed class Phase13aTests
{
    private const string SecretCookie = "sid=TOPSECRETVALUE123";

    private static byte[] Frame(string json) => Frame(Encoding.UTF8.GetBytes(json));

    private static byte[] Frame(byte[] body)
    {
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        return frame;
    }

    private static string Request(string url = "https://example.com/a.zip", string? extra = null, bool start = true) =>
        "{\"v\":1,\"url\":" + JsonSerializer.Serialize(url) + ",\"start\":" + (start ? "true" : "false") + (extra is null ? "" : "," + extra) + "}";

    // ---- Çerçeveleme ----

    [Fact]
    public async Task Frame_RoundTrip_AndCleanEof()
    {
        var ms = new MemoryStream(Frame("{\"a\":1}"));
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString((await NativeMessageProtocol.ReadFrameAsync(ms))!));
        Assert.Null(await NativeMessageProtocol.ReadFrameAsync(ms)); // EOF → null (temiz çıkış)
        Assert.Null(await NativeMessageProtocol.ReadFrameAsync(new MemoryStream()));
    }

    [Fact]
    public async Task Frame_TruncatedPrefixOrBody_Throws()
    {
        await Assert.ThrowsAsync<NativeMessageException>(() => NativeMessageProtocol.ReadFrameAsync(new MemoryStream([5, 0])));
        var frame = Frame("{\"a\":1}");
        await Assert.ThrowsAsync<NativeMessageException>(() => NativeMessageProtocol.ReadFrameAsync(new MemoryStream(frame[..^2])));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(NativeMessageProtocol.MaxIncomingBytes + 1)]
    [InlineData(int.MaxValue)]
    public async Task Frame_BadLength_Throws_WithoutReadingBody(int length)
    {
        var bytes = new byte[4 + 16];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, length);
        var ms = new MemoryStream(bytes);
        await Assert.ThrowsAsync<NativeMessageException>(() => NativeMessageProtocol.ReadFrameAsync(ms));
        Assert.Equal(4, ms.Position);
    }

    [Fact]
    public async Task Frame_AcceptsExactlyMax()
    {
        var body = new byte[NativeMessageProtocol.MaxIncomingBytes];
        Array.Fill(body, (byte)' ');
        var read = await NativeMessageProtocol.ReadFrameAsync(new MemoryStream(Frame(body)));
        Assert.Equal(NativeMessageProtocol.MaxIncomingBytes, read!.Length);
    }

    [Fact]
    public async Task Response_Format()
    {
        var ok = new MemoryStream();
        await NativeMessageProtocol.WriteResponseAsync(ok, true);
        Assert.Equal("{\"ok\":true}", ReadResponse(ok));

        var bad = new MemoryStream();
        await NativeMessageProtocol.WriteResponseAsync(bad, false, "neden");
        using var doc = JsonDocument.Parse(ReadResponse(bad));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("neden", doc.RootElement.GetProperty("error").GetString());
    }

    private static string ReadResponse(MemoryStream stream)
    {
        var bytes = stream.ToArray();
        var length = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        Assert.Equal(bytes.Length - 4, length); // tek çerçeve, başka bayt yok
        return Encoding.UTF8.GetString(bytes, 4, length);
    }

    // ---- Doğrulama ----

    [Fact]
    public void Parse_ValidFull()
    {
        var r = NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes(Request(
            "https://example.com/a.zip", "\"referer\":\"https://example.com/page#frag\",\"cookie\":\"" + SecretCookie + "\",\"fileName\":\"a.zip\"")));
        Assert.Equal("https://example.com/a.zip", r.Url.AbsoluteUri);
        Assert.True(r.Start);
        Assert.Equal("https://example.com/page", r.Capture!.Referer!.AbsoluteUri); // fragment atılır
        Assert.Equal(SecretCookie, r.Capture.Cookie);
        Assert.Equal("a.zip", r.Capture.FileName);
    }

    [Fact]
    public void Parse_Minimal_HasOnlyBrowserMarker()
    {
        var r = NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes("{\"v\":1,\"url\":\"http://example.com/x\"}"));
        Assert.False(r.Start);
        Assert.Equal(new CaptureOptions { FromBrowser = true }, r.Capture); // yalnız kaynak işareti; başka meta veri yok
    }

    public static TheoryData<string> BadBodies => new()
    {
        "not json",
        "[]",
        "\"x\"",
        "{\"v\":2,\"url\":\"https://e.com/a\"}",
        "{\"url\":\"https://e.com/a\"}",
        "{\"v\":\"1\",\"url\":\"https://e.com/a\"}",
        "{\"v\":1}",
        "{\"v\":1,\"url\":5}",
        "{\"v\":1,\"url\":\"ftp://e.com/a\"}",
        "{\"v\":1,\"url\":\"javascript:alert(1)\"}",
        "{\"v\":1,\"url\":\"file:///c:/x\"}",
        "{\"v\":1,\"url\":\"https://u:p@e.com/a\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"start\":\"yes\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"cookie\":\"a=b\\r\\nX-Evil: 1\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"cookie\":\"a=b\\nc\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"cookie\":\"a=\\u0000\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"cookie\":7}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"referer\":\"ftp://e.com/\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"referer\":\"/relative\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"fileName\":\"..\\\\evil.exe\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"fileName\":\"a/b\"}",
        "{\"v\":1,\"url\":\"https://e.com/a\",\"fileName\":\"..\"}",
    };

    [Theory]
    [MemberData(nameof(BadBodies))]
    public void Parse_Invalid_ThrowsWithoutLeakingValues(string body)
    {
        var ex = Assert.Throws<NativeMessageException>(() => NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes(body)));
        Assert.DoesNotContain("X-Evil", ex.Message);
        Assert.DoesNotContain("e.com", ex.Message);
    }

    [Fact]
    public void Parse_TooLongFields()
    {
        var cookie = new string('a', CaptureValidator.MaxCookieLength + 1);
        Assert.Throws<NativeMessageException>(() => NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes(Request(extra: "\"cookie\":\"" + cookie + "\""))));
        var referer = "https://e.com/" + new string('a', CaptureValidator.MaxRefererLength);
        Assert.Throws<NativeMessageException>(() => NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes(Request(extra: "\"referer\":\"" + referer + "\""))));
        var longUrl = "https://e.com/" + new string('a', UrlValidator.MaxUrlLength);
        Assert.Throws<NativeMessageException>(() => NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes(Request(longUrl))));
        // sınırdaki cookie kabul edilir
        var ok = new string('a', CaptureValidator.MaxCookieLength);
        Assert.Equal(ok, NativeMessageProtocol.ParseRequest(Encoding.UTF8.GetBytes(Request(extra: "\"cookie\":\"" + ok + "\""))).Capture!.Cookie);
    }

    [Fact]
    public void CaptureOptions_ToString_HidesValues()
    {
        var options = new CaptureOptions { Cookie = SecretCookie, Referer = new Uri("https://e.com/ref") };
        Assert.DoesNotContain("TOPSECRET", options.ToString());
        Assert.DoesNotContain("e.com", options.ToString());
        var request = new CommandLineRequest(CommandKind.Add, new Uri("https://e.com/a"), true, Capture: options);
        Assert.DoesNotContain("TOPSECRET", request.ToString());
    }

    // ---- Host oturumu ----

    private sealed class FakeBackend(params PipeSendResult[] results) : INativeHostBackend
    {
        private readonly Queue<PipeSendResult> _results = new(results);

        public List<CommandLineRequest> Sent { get; } = [];

        public int Launches { get; private set; }

        public bool LaunchSucceeds { get; init; } = true;

        public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            Sent.Add(request);
            return Task.FromResult(_results.Count > 1 ? _results.Dequeue() : _results.Peek());
        }

        public bool TryLaunchApp()
        {
            Launches++;
            return LaunchSucceeds;
        }
    }

    private static NativeHostSession Session(FakeBackend backend) => new(backend)
    {
        ConnectTimeout = TimeSpan.FromMilliseconds(10),
        LaunchRetryWindow = TimeSpan.FromMilliseconds(150),
        RetryInterval = TimeSpan.FromMilliseconds(10),
    };

    private static async Task<(int Code, string Response, MemoryStream Out)> Run(NativeHostSession session, string[] args, byte[] input)
    {
        var output = new MemoryStream();
        var code = await session.RunAsync(args, new MemoryStream(input), output);
        return (code, output.Length == 0 ? "" : ReadResponse(output), output);
    }

    private static readonly string[] GoodArgs = [BrowserExtension.Origin, "--parent-window=0"];

    [Fact]
    public async Task Session_Accepted_PassesCapture_AndWritesOkOnly()
    {
        var backend = new FakeBackend(PipeSendResult.Accepted);
        var (code, response, _) = await Run(Session(backend), GoodArgs, Frame(Request(extra: "\"cookie\":\"" + SecretCookie + "\",\"referer\":\"https://example.com/p\"")));
        Assert.Equal(0, code);
        Assert.Equal("{\"ok\":true}", response);
        Assert.Equal(0, backend.Launches);
        var sent = Assert.Single(backend.Sent);
        Assert.Equal(CommandKind.Add, sent.Kind);
        Assert.True(sent.Start);
        Assert.Equal(SecretCookie, sent.Capture!.Cookie);
    }

    [Theory]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop/")]
    [InlineData("chrome-extension://ifbafkhbhlfifffhpiihnnfaocgadlfc")] // sondaki / yok
    [InlineData("CHROME-EXTENSION://ifbafkhbhlfifffhpiihnnfaocgadlfc/")]
    [InlineData("")]
    public async Task Session_WrongOrigin_ErrorAndExit_NothingSent(string origin)
    {
        var backend = new FakeBackend(PipeSendResult.Accepted);
        var (code, response, _) = await Run(Session(backend), [origin, "--parent-window=0"], Frame(Request()));
        Assert.Equal(1, code);
        Assert.Contains("\"ok\":false", response);
        Assert.Empty(backend.Sent);

        var none = await Run(Session(backend), [], Frame(Request()));
        Assert.Equal(1, none.Code);
        Assert.Empty(backend.Sent);
    }

    [Fact]
    public async Task Session_InvalidMessages_ErrorResponse_NothingSent()
    {
        foreach (var input in new[]
        {
            Frame(Request("ftp://example.com/a")),
            Frame(Request(extra: "\"cookie\":\"a=b\\r\\nX: 1\"")),
            Frame("not json"),
            new byte[] { 0, 0, 0, 0 },
            BitConverter.GetBytes(NativeMessageProtocol.MaxIncomingBytes + 1),
            new byte[] { 9, 0, 0, 0, (byte)'{' },
        })
        {
            var backend = new FakeBackend(PipeSendResult.Accepted);
            var (code, response, _) = await Run(Session(backend), GoodArgs, input);
            Assert.Equal(1, code);
            Assert.Contains("\"ok\":false", response);
            Assert.DoesNotContain("example.com", response);
            Assert.Empty(backend.Sent);
        }
    }

    [Fact]
    public async Task Session_EofOnStdin_CleanExit_NoOutput()
    {
        var backend = new FakeBackend(PipeSendResult.Accepted);
        var (code, _, output) = await Run(Session(backend), GoodArgs, []);
        Assert.Equal(0, code);
        Assert.Equal(0, output.Length);
        Assert.Empty(backend.Sent);
    }

    [Fact]
    public async Task Session_Rejected_And_Error_DoNotLaunch()
    {
        foreach (var result in new[] { PipeSendResult.Rejected, PipeSendResult.Error })
        {
            var backend = new FakeBackend(result);
            var (code, response, _) = await Run(Session(backend), GoodArgs, Frame(Request(extra: "\"cookie\":\"" + SecretCookie + "\"")));
            Assert.Equal(1, code);
            Assert.Contains("\"ok\":false", response);
            Assert.DoesNotContain("TOPSECRET", response);
            Assert.Equal(0, backend.Launches);
        }
    }

    [Fact]
    public async Task Session_NotListening_Launches_ThenRetriesUntilAccepted()
    {
        var backend = new FakeBackend(PipeSendResult.NotListening, PipeSendResult.NotListening, PipeSendResult.Error, PipeSendResult.Accepted);
        var (code, response, _) = await Run(Session(backend), GoodArgs, Frame(Request()));
        Assert.Equal(0, code);
        Assert.Equal("{\"ok\":true}", response);
        Assert.Equal(1, backend.Launches);
        Assert.Equal(4, backend.Sent.Count);
    }

    [Fact]
    public async Task Session_NotListening_NeverUp_TimesOut_BoundedRetries()
    {
        var backend = new FakeBackend(PipeSendResult.NotListening);
        var (code, response, _) = await Run(Session(backend), GoodArgs, Frame(Request()));
        Assert.Equal(1, code);
        Assert.Contains("\"ok\":false", response);
        Assert.Equal(1, backend.Launches);
        Assert.InRange(backend.Sent.Count, 2, 40);
    }

    [Fact]
    public async Task Session_LaunchFails_ErrorResponse()
    {
        var backend = new FakeBackend(PipeSendResult.NotListening) { LaunchSucceeds = false };
        var (code, response, _) = await Run(Session(backend), GoodArgs, Frame(Request()));
        Assert.Equal(1, code);
        Assert.Contains("\"ok\":false", response);
        Assert.Single(backend.Sent);
    }

    private sealed class RealWriteBackend : INativeHostBackend
    {
        public async Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            await IpcProtocol.WriteMessageAsync(new MemoryStream(), request, cancellationToken);
            return PipeSendResult.Accepted;
        }

        public bool TryLaunchApp() => true;
    }

    [Fact]
    public async Task Session_PipeSizeOverflow_StillSingleErrorResponse()
    {
        // 20 K '+' native mesajda 20 KiB, pipe JSON'unda + ile ~120 KiB: yazma IpcProtocolException fırlatır.
        var cookie = new string('+', 20 * 1024);
        var session = new NativeHostSession(new RealWriteBackend());
        var (code, response, output) = await Run(session, GoodArgs, Frame(Request(extra: "\"cookie\":\"" + cookie + "\"")));
        Assert.Equal(1, code);
        using var doc = JsonDocument.Parse(response);
        Assert.Equal("Mesaj çok büyük.", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(4 + response.Length, output.Length); // tek çerçeve
    }

    [Fact]
    public async Task Session_UnexpectedBackendException_StillErrorResponse()
    {
        var session = new NativeHostSession(new ThrowingBackend());
        var (code, response, _) = await Run(session, GoodArgs, Frame(Request(extra: "\"cookie\":\"" + SecretCookie + "\"")));
        Assert.Equal(1, code);
        Assert.Contains("\"ok\":false", response);
        Assert.DoesNotContain("TOPSECRET", response);
    }

    private sealed class ThrowingBackend : INativeHostBackend
    {
        public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(request.Capture!.Cookie);

        public bool TryLaunchApp() => true;
    }

    [Theory]
    [InlineData("https://example.com/a", "https://example.com/b?x=1", true)]
    [InlineData("https://EXAMPLE.com/a", "https://example.com/b", true)]
    [InlineData("https://example.com/a", "https://other.com/b", false)]
    [InlineData("https://example.com/a", "http://example.com/b", false)]
    [InlineData("https://example.com/a", "https://example.com:8443/b", false)]
    [InlineData("http://example.com:8080/a", "http://example.com:8080/b", true)]
    [InlineData("https://example.com/a", "https://sub.example.com/b", false)]
    public void IsSameOrigin(string a, string b, bool expected) =>
        Assert.Equal(expected, CaptureOptions.IsSameOrigin(new Uri(a), new Uri(b)));

    [Theory]
    [InlineData("a=é")]
    [InlineData("a=b")]
    [InlineData("a=b	c")]
    public void Cookie_OnlyVisibleAscii(string cookie) =>
        Assert.False(CaptureValidator.TryValidate(null, cookie, null, out _, out _));

    [Theory]
    [InlineData("a:b.zip")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a|b")]
    [InlineData("a?b")]
    [InlineData("a*b")]
    [InlineData("a\"b")]
    public void FileName_ForbiddenChars(string name) =>
        Assert.False(CaptureValidator.TryValidate(null, null, name, out _, out _));

    [Fact]
    public void Cookie_Printable_Accepted() =>
        Assert.True(CaptureValidator.TryValidate(null, "a=b; c=d~!\"#", null, out var o, out _) && o!.Cookie == "a=b; c=d~!\"#");

    // ---- Pipe protokolü eki ----

    private static async Task<CommandLineRequest> PipeRead(string json) =>
        await IpcProtocol.ReadMessageAsync(new MemoryStream(Frame(json)));

    [Fact]
    public async Task Pipe_NewFields_RoundTrip()
    {
        var capture = new CaptureOptions { Referer = new Uri("https://example.com/p"), Cookie = SecretCookie, FileName = "a.zip" };
        var ms = new MemoryStream();
        await IpcProtocol.WriteMessageAsync(ms, new CommandLineRequest(CommandKind.Add, new Uri("https://example.com/a.zip"), true, Capture: capture));
        ms.Position = 0;
        var read = await IpcProtocol.ReadMessageAsync(ms);
        Assert.Equal(capture, read.Capture);
        Assert.True(read.Start);
    }

    [Fact]
    public async Task Pipe_OldMessages_StillWork_WithoutCapture()
    {
        var read = await PipeRead("{\"v\":1,\"kind\":\"add\",\"url\":\"https://example.com/a\",\"start\":true}");
        Assert.Null(read.Capture);
        Assert.Equal(CommandKind.Show, (await PipeRead("{\"v\":1,\"kind\":\"show\"}")).Kind);
    }

    [Fact]
    public async Task Pipe_BadCapture_Rejected()
    {
        await Assert.ThrowsAsync<IpcProtocolException>(() => PipeRead("{\"v\":1,\"kind\":\"add\",\"url\":\"https://e.com/a\",\"cookie\":\"a\\r\\nb\"}"));
        await Assert.ThrowsAsync<IpcProtocolException>(() => PipeRead("{\"v\":1,\"kind\":\"add\",\"url\":\"https://e.com/a\",\"referer\":\"ftp://e.com\"}"));
        await Assert.ThrowsAsync<IpcProtocolException>(() => PipeRead("{\"v\":1,\"kind\":\"add\",\"url\":\"https://e.com/a\",\"fileName\":\"..\\\\x\"}"));
    }

    [Fact]
    public async Task Pipe_Limit_Is64KiB()
    {
        Assert.Equal(64 * 1024, IpcProtocol.MaxMessageBytes);
        var big = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(big, IpcProtocol.MaxMessageBytes + 1);
        await Assert.ThrowsAsync<IpcProtocolException>(() => IpcProtocol.ReadMessageAsync(new MemoryStream(big)));

        // 20 KiB cookie (8 KiB'den büyük) artık kabul edilir
        var cookie = new string('c', 20 * 1024);
        var read = await PipeRead("{\"v\":1,\"kind\":\"add\",\"url\":\"https://e.com/a\",\"cookie\":\"" + cookie + "\"}");
        Assert.Equal(cookie, read.Capture!.Cookie);

        // Çok büyük cookie yazma tarafında da sınırı aşmaz
        var huge = new CaptureOptions { Cookie = new string('+', CaptureValidator.MaxCookieLength) }; // '+' JSON'da \u002B (6x)
        await Assert.ThrowsAsync<IpcProtocolException>(() =>
            IpcProtocol.WriteMessageAsync(new MemoryStream(), new CommandLineRequest(CommandKind.Add, new Uri("https://e.com/a"), false, Capture: huge)));
    }

    [Fact]
    public void CommandLine_CanNeverSetCapture()
    {
        foreach (var args in new[]
        {
            new[] { "--add", "https://example.com/a", "--start" },
            ["--add", "https://example.com/a"],
            ["--cookie", "sid=1", "--add", "https://example.com/a"],
            ["--referer", "https://example.com/", "--add", "https://example.com/a"],
            ["--add", "https://example.com/a", "--cookie=sid=1"],
            ["--minimized"],
            [],
        })
        {
            var parsed = CommandLineRequest.Parse(args);
            Assert.Null(parsed.Capture);
        }

        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--cookie", "sid=1", "--add", "https://example.com/a"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--add", "https://example.com/a", "--referer=https://x/"]).Kind);
    }

    // ---- Uzantı kimliği ----

    [Fact]
    public void ExtensionId_MatchesKey()
    {
        Assert.Equal(BrowserExtension.Id, BrowserExtension.ComputeIdFromPublicKey());
        Assert.Matches("^[a-p]{32}$", BrowserExtension.Id);
        Assert.Equal($"chrome-extension://{BrowserExtension.Id}/", BrowserExtension.Origin);
    }

    [Fact]
    public void ExtensionKey_IsValid_Rsa2048_PublicOnly()
    {
        var der = Convert.FromBase64String(BrowserExtension.PublicKeyBase64);
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(der, out _);
        Assert.Equal(2048, rsa.KeySize);
        Assert.Throws<CryptographicException>(() => rsa.ExportRSAPrivateKey());
    }

    [Fact]
    public void ComputeId_Algorithm_MatchesIndependentComputation()
    {
        // SHA-256("") ilk bayt 0xE3 → 'o','d'; her yarım bayt 0–15 → 'a'–'p'
        Assert.StartsWith("od", BrowserExtension.ComputeId([]));
        Assert.Equal(ExpectedIdOfEmpty(), BrowserExtension.ComputeId([]));
        Assert.Equal(32, BrowserExtension.ComputeId([1, 2, 3]).Length);
    }

    private static string ExpectedIdOfEmpty()
    {
        var hash = SHA256.HashData([]);
        return string.Concat(hash.Take(16).Select(b => $"{(char)('a' + (b >> 4))}{(char)('a' + (b & 15))}"));
    }

    // ---- Kayıt ----

    private sealed class FakeRegistry : IBrowserRegistryStore
    {
        public Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetDefaultValue(string subKeyPath) => Keys.GetValueOrDefault(subKeyPath);

        public void SetDefaultValue(string subKeyPath, string value) => Keys[subKeyPath] = value;

        public void DeleteSubKeyTree(string subKeyPath) => Keys.Remove(subKeyPath);
    }

    private static (BrowserRegistration Registration, FakeRegistry Store, string Dir, string Host) NewRegistration()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BoltFetch.Tests.native-host." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var host = Path.Combine(dir, "BoltFetch.NativeHost.exe");
        File.WriteAllText(host, "x");
        var store = new FakeRegistry();
        return (new BrowserRegistration(store, Path.Combine(dir, "native-host"), host), store, dir, host);
    }

    [Fact]
    public void Register_WritesChromiumManifest_AndKeys()
    {
        var (reg, store, dir, host) = NewRegistration();
        try
        {
            Assert.Equal(BrowserRegistrationState.NotRegistered, reg.GetState());
            Assert.Null(reg.Register());
            Assert.Equal(BrowserRegistrationState.Registered, reg.GetState());

            Assert.Equal(reg.ManifestPath, store.Keys[@"Software\Google\Chrome\NativeMessagingHosts\com.boltfetch.host"]);
            Assert.Equal(reg.ManifestPath, store.Keys[@"Software\Microsoft\Edge\NativeMessagingHosts\com.boltfetch.host"]);
            Assert.EndsWith(Path.Combine("native-host", "com.boltfetch.host.json"), reg.ManifestPath);

            var bytes = File.ReadAllBytes(reg.ManifestPath);
            Assert.NotEqual(0xEF, bytes[0]); // BOM yok
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            Assert.Equal("com.boltfetch.host", root.GetProperty("name").GetString());
            Assert.Equal(host, root.GetProperty("path").GetString());
            Assert.True(Path.IsPathFullyQualified(root.GetProperty("path").GetString()!));
            Assert.Equal("stdio", root.GetProperty("type").GetString());
            var origins = root.GetProperty("allowed_origins").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Equal(BrowserExtension.Origin, Assert.Single(origins));

            Assert.Null(reg.Register()); // idempotent
            Assert.Equal(BrowserRegistrationState.Registered, reg.GetState());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Unregister_RemovesEverything_AndIsIdempotent()
    {
        var (reg, store, dir, _) = NewRegistration();
        try
        {
            Assert.Null(reg.Unregister()); // hiç kayıt yokken de hatasız
            Assert.Null(reg.Register());
            Assert.Null(reg.Unregister());
            Assert.Empty(store.Keys);
            Assert.False(File.Exists(reg.ManifestPath));
            Assert.Equal(BrowserRegistrationState.NotRegistered, reg.GetState());
            Assert.Null(reg.Unregister());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Register_MissingHost_ReturnsError_WritesNothing()
    {
        var (reg, store, dir, host) = NewRegistration();
        try
        {
            File.Delete(host);
            Assert.NotNull(reg.Register());
            Assert.Empty(store.Keys);
            Assert.False(File.Exists(reg.ManifestPath));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void State_PartialOrStale_NeedsRepair()
    {
        var (reg, store, dir, _) = NewRegistration();
        try
        {
            reg.Register();
            store.Keys.Remove(BrowserRegistration.RegistryKeyPaths[1]);
            Assert.Equal(BrowserRegistrationState.NeedsRepair, reg.GetState());
            reg.Register();
            store.Keys[BrowserRegistration.RegistryKeyPaths[0]] = @"C:\old\manifest.json";
            Assert.Equal(BrowserRegistrationState.NeedsRepair, reg.GetState());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("--register-browser", true, true, false)]
    [InlineData("--unregister-browser", true, false, false)]
    [InlineData("--register-browser --silent", true, true, true)]
    [InlineData("--unregister-browser --silent", true, false, true)]
    [InlineData("--silent", false, false, false)]
    [InlineData("--register-browser --add", false, false, false)]
    [InlineData("--register-browser --unregister-browser", false, false, false)]
    [InlineData("--add https://e.com/a", false, false, false)]
    [InlineData("", false, false, false)]
    public void TryParseCommand(string args, bool expected, bool register, bool silent)
    {
        var parts = args.Length == 0 ? [] : args.Split(' ');
        Assert.Equal(expected, BrowserRegistration.TryParseCommand(parts, out var r, out var s));
        Assert.Equal(register, r);
        Assert.Equal(silent, s);
        // --register-browser asla CommandLineRequest ayrıştırıcısını etkilemez (bilinmeyen bayrak)
        if (expected)
        {
            Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(parts).Kind);
        }
    }

    [Fact]
    public void Manifest_RejectsRelativeHostPath() =>
        Assert.Throws<ArgumentException>(() => BrowserRegistration.BuildManifest("BoltFetch.NativeHost.exe"));
}
