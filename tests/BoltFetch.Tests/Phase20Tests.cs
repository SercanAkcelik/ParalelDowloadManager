using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using BoltFetch.Integration;
using BoltFetch.Ipc;
using BoltFetch.NativeMessaging;

namespace BoltFetch.Tests;

public sealed class Phase20Tests
{
    private const string ChromeKey = @"Software\Google\Chrome\NativeMessagingHosts\com.boltfetch.host";
    private const string EdgeKey = @"Software\Microsoft\Edge\NativeMessagingHosts\com.boltfetch.host";
    private const string FirefoxKey = @"Software\Mozilla\NativeMessagingHosts\com.boltfetch.host";

    [Fact]
    public void Register_WritesFirefoxManifest_AndUnregisterRemovesIt()
    {
        using var setup = new RegistrationSetup();
        var registration = setup.Registration;

        Assert.Null(registration.Register());
        Assert.Equal(BrowserRegistrationState.Registered, registration.GetState());
        Assert.Equal(3, setup.Store.Keys.Count);
        var firefoxPath = Path.Combine(setup.ManifestDirectory, "com.boltfetch.host.firefox.json");
        Assert.Equal(firefoxPath, setup.Store.Keys[FirefoxKey]);

        using var manifest = JsonDocument.Parse(File.ReadAllBytes(firefoxPath));
        var root = manifest.RootElement;
        Assert.Equal(BrowserExtension.FirefoxId, Assert.Single(root.GetProperty("allowed_extensions").EnumerateArray()).GetString());
        Assert.False(root.TryGetProperty("allowed_origins", out _));
        Assert.Equal("stdio", root.GetProperty("type").GetString());
        Assert.Equal(BrowserExtension.HostName, root.GetProperty("name").GetString());
        Assert.Equal(setup.HostPath, root.GetProperty("path").GetString());

        Assert.Null(registration.Unregister());
        Assert.Empty(setup.Store.Keys);
        Assert.False(File.Exists(firefoxPath));
        Assert.Equal(BrowserRegistrationState.NotRegistered, registration.GetState());
        Assert.Null(registration.Unregister());
    }

    [Fact]
    public void GetState_ChromiumRegistrationNeedsRepair()
    {
        using var setup = new RegistrationSetup();
        var registration = setup.Registration;
        Directory.CreateDirectory(setup.ManifestDirectory);
        File.WriteAllBytes(registration.ManifestPath, BrowserRegistration.BuildManifest(setup.HostPath));
        setup.Store.SetDefaultValue(ChromeKey, registration.ManifestPath);
        Assert.Equal(BrowserRegistrationState.NeedsRepair, registration.GetState());
        setup.Store.SetDefaultValue(EdgeKey, registration.ManifestPath);
        Assert.Equal(BrowserRegistrationState.NeedsRepair, registration.GetState());

        Assert.Null(registration.Register());
        Assert.Equal(BrowserRegistrationState.Registered, registration.GetState());
        File.Delete(registration.FirefoxManifestPath);
        Assert.Equal(BrowserRegistrationState.NeedsRepair, registration.GetState());
    }

    [Fact]
    public void IsAllowedCaller_RequiresKnownOriginOrFirefoxManifestPathAndId()
    {
        var path = Path.Combine(Path.GetTempPath(), "BoltFetch native host", "com.boltfetch.host.firefox.json");

        Assert.True(BrowserExtension.IsAllowedCaller([BrowserExtension.Origin]));
        Assert.True(BrowserExtension.IsAllowedCaller([path, BrowserExtension.FirefoxId]));
        Assert.False(BrowserExtension.IsAllowedCaller([path, "another@example.com"]));
        Assert.False(BrowserExtension.IsAllowedCaller([path]));
        Assert.False(BrowserExtension.IsAllowedCaller(["manifest.json", BrowserExtension.FirefoxId]));
        Assert.False(BrowserExtension.IsAllowedCaller(["chrome-extension://other/", BrowserExtension.FirefoxId]));
        Assert.False(BrowserExtension.IsAllowedCaller([]));
        Assert.False(BrowserExtension.IsAllowedCaller(["chrome-extension://other/"]));
    }

    [Fact]
    public async Task Session_FirefoxCaller_AcceptsCaptureFrame()
    {
        var backend = new CapturingBackend();
        var session = new NativeHostSession(backend);
        var path = Path.Combine(Path.GetTempPath(), BrowserRegistration.FirefoxManifestFileName);
        var body = Encoding.UTF8.GetBytes("""
            {"v":1,"url":"https://example.com/archive.zip","start":true,"fileName":"archive.zip","referer":"https://example.com/downloads"}
            """);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        using var input = new MemoryStream(frame);
        using var output = new MemoryStream();

        Assert.Equal(0, await session.RunAsync([path, BrowserExtension.FirefoxId], input, output));
        var request = Assert.Single(backend.Requests);
        Assert.Equal(CommandKind.Add, request.Kind);
        Assert.Equal(new Uri("https://example.com/archive.zip"), request.Url);
        Assert.True(request.Start);
        Assert.Equal("archive.zip", request.Capture!.FileName);
        Assert.Equal(new Uri("https://example.com/downloads"), request.Capture!.Referer);

        output.Position = 0;
        var response = await NativeMessageProtocol.ReadFrameAsync(output);
        Assert.NotNull(response);
        using var json = JsonDocument.Parse(response);
        Assert.True(json.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void FirefoxExtensionManifest_MatchesSharedChromeFields()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BoltFetch.sln")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);

        var extension = Path.Combine(directory.FullName, "extension");
        using var chrome = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(extension, "manifest.json")));
        using var firefox = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(extension, "manifest.firefox.json")));
        var root = firefox.RootElement;
        foreach (var field in new[] { "manifest_version", "name", "description", "version", "icons", "permissions", "optional_permissions", "optional_host_permissions", "action" })
        {
            Assert.True(JsonElement.DeepEquals(chrome.RootElement.GetProperty(field), root.GetProperty(field)), field);
        }

        Assert.False(root.TryGetProperty("key", out _));
        Assert.False(root.TryGetProperty("minimum_chrome_version", out _));
        var background = root.GetProperty("background");
        Assert.Equal("background.js", Assert.Single(background.GetProperty("scripts").EnumerateArray()).GetString());
        Assert.False(background.TryGetProperty("service_worker", out _));
        var gecko = root.GetProperty("browser_specific_settings").GetProperty("gecko");
        Assert.Equal(BrowserExtension.FirefoxId, gecko.GetProperty("id").GetString());
        Assert.Equal("128.0", gecko.GetProperty("strict_min_version").GetString());
        Assert.Equal("none", Assert.Single(gecko.GetProperty("data_collection_permissions").GetProperty("required").EnumerateArray()).GetString());
    }

    private sealed class RegistrationSetup : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("BoltFetch.Tests.firefox.").FullName;

        public RegistrationSetup()
        {
            HostPath = Path.Combine(_directory, "BoltFetch.NativeHost.exe");
            ManifestDirectory = Path.Combine(_directory, "native-host");
            File.WriteAllText(HostPath, "test");
            Registration = new BrowserRegistration(Store, ManifestDirectory, HostPath);
        }

        public FakeRegistry Store { get; } = new();
        public string HostPath { get; }
        public string ManifestDirectory { get; }
        public BrowserRegistration Registration { get; }

        public void Dispose() => Directory.Delete(_directory, recursive: true);
    }

    private sealed class FakeRegistry : IBrowserRegistryStore
    {
        public Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetDefaultValue(string subKeyPath) => Keys.GetValueOrDefault(subKeyPath);
        public void SetDefaultValue(string subKeyPath, string value) => Keys[subKeyPath] = value;
        public void DeleteSubKeyTree(string subKeyPath) => Keys.Remove(subKeyPath);
    }

    private sealed class CapturingBackend : INativeHostBackend
    {
        public List<CommandLineRequest> Requests { get; } = [];

        public Task<PipeSendResult> SendAsync(CommandLineRequest request, TimeSpan connectTimeout, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(PipeSendResult.Accepted);
        }

        public bool TryLaunchApp() => throw new InvalidOperationException("The test host already accepts requests.");
    }
}
