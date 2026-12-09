using System.Security.Cryptography;
using System.Text.Json;
using BoltFetch.Desktop.Services;
using BoltFetch.Desktop.ViewModels;
using BoltFetch.Engine;
using BoltFetch.Ipc;
using BoltFetch.Models;
using BoltFetch.Queue;
using BoltFetch.Settings;
using BoltFetch.Tests.TestServer;

namespace BoltFetch.Tests;

[Collection("Queue")]
public sealed class Phase18bTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "phase18b-tests", Guid.NewGuid().ToString("N"));

    private string QueuePath => Path.Combine(_dir, "queue.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Headers_accept_tokens_and_multiline_input()
    {
        Assert.True(HeaderInput.TryParse("Referer: https://example.test/a\r\n \t\r\nX-Key_1: value: part\nX-Empty:", out var headers, out var error));
        Assert.Null(error);
        Assert.Equal([new("Referer", "https://example.test/a"), new("X-Key_1", "value: part"), new("X-Empty", "")], headers);
        Assert.Equal("Basic dXNlcjpwOmFzcw==", HeaderInput.Basic("user", "p:ass"));
        Assert.Throws<ArgumentException>(() => HeaderInput.Basic("bad:user", "password"));
    }

    [Theory]
    [InlineData("X-Key: data\rHost: other", "satır sonu")]
    [InlineData("X-Key: data\r\n Host: other", "alan adı")]
    [InlineData("X-Key: data\r\nRange: bytes=1-", "yönetilir")]
    [InlineData("X-Key: data\0", "NUL")]
    [InlineData("Host: other", "yönetilir")]
    [InlineData("X-Key: first\nx-key: second", "birden fazla")]
    [InlineData("Authorization: Basic secret", "ayrı")]
    [InlineData("cookie: id=secret", "ayrı")]
    [InlineData("X Key: value", "alan adı")]
    public void Invalid_header_text_is_rejected(string text, string message)
    {
        Assert.False(HeaderInput.TryParse(text, out var headers, out var error));
        Assert.Empty(headers);
        Assert.Contains(message, error);
    }

    [Fact]
    public async Task Dpapi_protects_added_and_edited_credentials_and_preserves_proxy()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var protector = Assert.IsAssignableFrom<ISecretProtector>(SecretProtector.CreateDefault());
        await using var manager = NewManager(protector);
        var id = manager.Add(new AddDownloadRequest
        {
            Uri = new Uri("https://example.test/file"),
            TargetFolder = _dir,
            StartImmediately = false,
            Headers = [new("Authorization", HeaderInput.Basic("initial-user", "initial-password")), new("X-Api-Key", "initial-api-value")],
            Cookie = "session=initial-cookie",
            Proxy = ProxySettings.Manual(new Uri("http://localhost:9801"), "proxy-user", "proxy-password"),
        }).Id;
        await AssertProtectedAsync("initial-user", "initial-password", "session=initial-cookie", "initial-api-value");

        Assert.True(manager.UpdateCredentials(id, new CredentialUpdate
        {
            BasicUser = "changed-user",
            BasicPassword = "changed-password",
            Cookie = "session=changed-cookie",
            OtherHeaders = [new("X-Api-Key", "changed-api-value")],
        }));
        var json = await AssertProtectedAsync("changed-user", "changed-password", "session=changed-cookie", "changed-api-value");
        Assert.DoesNotContain("proxy-password", json, StringComparison.Ordinal);

        using var queue = JsonDocument.Parse(json);
        var item = Assert.Single(queue.RootElement.GetProperty("Items").EnumerateArray());
        Assert.Equal("http://localhost:9801/", item.GetProperty("ProxyAddress").GetString());
        var encrypted = Convert.FromBase64String(item.GetProperty("ProtectedSecrets").GetString()!);
        var plain = protector.Unprotect(encrypted);
        try
        {
            using var secrets = JsonDocument.Parse(plain);
            Assert.Equal("proxy-user", secrets.RootElement.GetProperty("ProxyUser").GetString());
            Assert.Equal("proxy-password", secrets.RootElement.GetProperty("ProxyPassword").GetString());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        async Task<string> AssertProtectedAsync(string user, string password, string cookie, string apiKey)
        {
            await manager.FlushAsync();
            var contents = await File.ReadAllTextAsync(QueuePath);
            Assert.Contains("ProtectedSecrets", contents, StringComparison.Ordinal);
            foreach (var secret in new[] { user, password, HeaderInput.Basic(user, password)[6..], cookie, apiKey })
            {
                Assert.DoesNotContain(secret, contents, StringComparison.Ordinal);
            }

            return contents;
        }
    }

    [Fact]
    public async Task Unauthorized_item_can_save_in_credentials_view_model_and_retry()
    {
        var authorization = HeaderInput.Basic("user", "password");
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RequiredAuthorization = authorization });
        await using var manager = NewManager();
        manager.Start();
        var id = manager.Add(Request(server)).Id;
        await WaitForAsync(() => manager.Get(id)?.State == DownloadState.Failed);
        var failed = manager.Get(id)!;
        Assert.Equal(401, failed.HttpStatus);
        Assert.Equal(SuggestedAction.ReenterCredentials, ErrorCatalog.Get(failed.ErrorCode!.Value, failed.HttpStatus).Action);
        Assert.True(MainViewModel.IsActionSupported(SuggestedAction.ReenterCredentials));

        var vm = new CredentialsViewModel("file", manager.GetCredentials(id)!, update => manager.UpdateCredentials(id, update));
        var saved = false;
        vm.Saved += () => saved = true;
        vm.BasicUser = "user";
        vm.BasicPassword = "password";
        vm.OtherHeaders = "Authorization: Basic invalid";
        vm.SaveCommand.Execute(null);
        Assert.False(saved);
        Assert.NotNull(vm.Error);

        vm.OtherHeaders = "X-Api-Key: key";
        vm.Cookie = "session=new";
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Error);
        Assert.True(saved);
        Assert.True(vm.ResumeImmediately);
        Assert.True(manager.Retry(id));
        await AssertCompletedAsync(manager, id, server);
        Assert.Contains(server.Requests, r => r.GetHeader("Authorization") == authorization
            && r.GetHeader("X-Api-Key") == "key" && r.GetHeader("Cookie") == "session=new");
    }

    [Fact]
    public async Task Partial_download_resumes_after_cookie_change()
    {
        var authorization = HeaderInput.Basic("user", "password");
        var options = new MockServerOptions { Size = 4 * 1024 * 1024, BytesPerSecond = 512 * 1024, RequiredAuthorization = authorization };
        await using var server = await MockDownloadServer.StartAsync(options);
        await using var manager = NewManager();
        manager.Start();
        var id = manager.Add(Request(server).WithSecrets([new("Authorization", authorization)], "session=old")).Id;
        await WaitForAsync(() => manager.Get(id) is { State: DownloadState.Downloading, PersistedBytes: >= 256 * 1024 });
        Assert.False(manager.UpdateCredentials(id, new CredentialUpdate { Cookie = "session=too-early" }));
        Assert.Equal(PauseResult.Paused, await manager.PauseAsync(id));
        var before = server.Requests.Count;

        options.BytesPerSecond = null;
        Assert.True(manager.UpdateCredentials(id, new CredentialUpdate { Cookie = "session=new" }));
        Assert.True(manager.Resume(id));
        await AssertCompletedAsync(manager, id, server);
        var resumed = server.Requests.Skip(before).Where(r => r.Method == "GET" && r.GetHeader("Range") != "bytes=0-0").ToArray();
        Assert.NotEmpty(resumed);
        Assert.All(resumed, r =>
        {
            var range = r.GetHeader("Range");
            Assert.NotNull(range);
            Assert.True(long.Parse(range[6..range.IndexOf('-')], System.Globalization.CultureInfo.InvariantCulture) > 0);
            Assert.Equal(authorization, r.GetHeader("Authorization"));
            Assert.Equal("session=new", r.GetHeader("Cookie"));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Updated_secrets_follow_redirect_origin_rules(bool crossHost)
    {
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RedirectStatusCode = 302, CrossHost = crossHost });
        await using var manager = NewManager();
        manager.Start();
        var id = manager.Add(Request(server, start: false)).Id;
        Assert.True(manager.UpdateCredentials(id, new CredentialUpdate
        {
            BasicUser = "user", BasicPassword = "password", Cookie = "session=redirect", OtherHeaders = [new("X-Api-Key", "key")],
        }));
        Assert.True(manager.Resume(id));
        await AssertCompletedAsync(manager, id, server);

        var source = server.Requests.Where(r => r.PathAndQuery == "/file").ToArray();
        var target = (crossHost ? server.SecondaryRequests : server.Requests)
            .Where(r => r.PathAndQuery.StartsWith("/signed/", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(source);
        Assert.NotEmpty(target);
        Assert.All(source, r => CheckHeaders(r, expected: true));
        Assert.All(target, r => CheckHeaders(r, expected: !crossHost));

        static void CheckHeaders(RecordedRequest request, bool expected)
        {
            Assert.Equal(expected ? HeaderInput.Basic("user", "password") : null, request.GetHeader("Authorization"));
            Assert.Equal(expected ? "session=redirect" : null, request.GetHeader("Cookie"));
            Assert.Equal(expected ? "key" : null, request.GetHeader("X-Api-Key"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Merge_preserves_unedited_fields_and_reuses_basic_password(bool legacyEncoding)
    {
        const string password = "saved-pässword";
        var encoding = legacyEncoding ? System.Text.Encoding.Latin1 : System.Text.Encoding.UTF8;
        string Authorization(string user) => "Basic " + Convert.ToBase64String(encoding.GetBytes($"{user}:{password}"));
        var original = Authorization("old-user");
        var renamed = Authorization("new-user");
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RequiredAuthorization = renamed });
        await using var manager = NewManager();
        manager.Start();
        var id = manager.Add(Request(server, start: false, headers: [new("authorization", original), new("X-Api-Key", "keep")])).Id;
        Assert.Null(manager.GetCredentials(Guid.Empty));

        Assert.True(manager.UpdateCredentials(id, new CredentialUpdate { Cookie = "session=updated" }));
        var summary = manager.GetCredentials(id)!;
        Assert.Equal("old-user", summary.BasicUser);
        Assert.True(summary.HasAuthorization);
        Assert.True(summary.HasCookie);
        Assert.Equal([new("X-Api-Key", "keep")], summary.OtherHeaders);
        Assert.DoesNotContain(password, summary.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(original, summary.ToString(), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => manager.UpdateCredentials(id, new CredentialUpdate { OtherHeaders = [new("X-Test", "ok\r\ninjected")] }));
        Assert.True(manager.UpdateCredentials(id, new CredentialUpdate { BasicUser = "new-user" }));
        Assert.True(manager.Resume(id));
        await AssertCompletedAsync(manager, id, server);
        Assert.All(server.Requests, r =>
        {
            Assert.Equal(renamed, r.GetHeader("Authorization"));
            Assert.Equal("session=updated", r.GetHeader("Cookie"));
            Assert.Equal("keep", r.GetHeader("X-Api-Key"));
        });

        Assert.True(manager.UpdateCredentials(id, new CredentialUpdate { ClearAuthorization = true, Cookie = "", OtherHeaders = [] }));
        summary = manager.GetCredentials(id)!;
        Assert.Null(summary.BasicUser);
        Assert.False(summary.HasAuthorization);
        Assert.False(summary.HasCookie);
        Assert.Empty(summary.OtherHeaders);
        Assert.Throws<ArgumentException>(() => manager.UpdateCredentials(id, new CredentialUpdate { BasicUser = "another" }));
    }

    [Fact]
    public async Task Lost_credentials_can_be_reentered_after_reload()
    {
        await using var server = await MockDownloadServer.StartAsync();
        Guid id;
        await using (var manager = NewManager())
        {
            id = manager.Add(Request(server, start: false, headers: [new("Authorization", "Bearer lost")])).Id;
        }

        await using var restored = NewManager();
        Assert.True(restored.Get(id)!.CredentialsRequired);
        var vm = new CredentialsViewModel("file", restored.GetCredentials(id)!, update => restored.UpdateCredentials(id, update));
        Assert.Empty(vm.BasicPassword);
        vm.BasicUser = "restored";
        vm.BasicPassword = "password";
        vm.ResumeImmediately = false;
        vm.SaveCommand.Execute(null);
        Assert.Null(vm.Error);
        Assert.False(restored.Get(id)!.CredentialsRequired);
        Assert.Equal(DownloadState.Paused, restored.Get(id)!.State);
    }

    [Fact]
    public async Task Add_view_model_uses_credentials_for_probe_and_request()
    {
        var authorization = HeaderInput.Basic("user", "password");
        await using var server = await MockDownloadServer.StartAsync(new MockServerOptions { RequiredAuthorization = authorization });
        var engine = new DownloadEngine();
        var capture = new CaptureOptions { Cookie = "session=browser", Referer = new Uri("https://example.test/from"), FileName = "captured.bin" };
        using var vm = new AddUrlViewModel(engine, new Dialogs(), new AppSettings { DefaultFolder = _dir, CategorizeDownloads = false },
            server.FileUri.AbsoluteUri, capture, server.FileUri)
        {
            BasicUser = "user",
            BasicPassword = "password",
            OtherHeaders = "Range: bytes=1-",
        };
        Assert.False(vm.AddCommand.CanExecute(null));
        Assert.NotNull(vm.CredentialError);

        vm.OtherHeaders = "X-Api-Key: key";
        Assert.True(vm.AddCommand.CanExecute(null));
        vm.AddCommand.Execute(null);
        var first = Assert.Single(vm.Result);
        Assert.Equal("session=browser", first.Cookie);
        Assert.Equal("captured.bin", first.FileName);
        Assert.Contains(new("Referer", "https://example.test/from"), first.Headers);

        vm.Cookie = "session=manual";
        await WaitForAsync(() => !vm.IsProbing);
        Assert.StartsWith("file", vm.PreviewText, StringComparison.Ordinal);
        Assert.Contains(server.Requests, r => r.Method == "HEAD" && r.GetHeader("Authorization") == authorization
            && r.GetHeader("Cookie") == "session=manual" && r.GetHeader("Referer") == "https://example.test/" /* probe: çapraz kökende yalnız köken */
            && r.GetHeader("X-Api-Key") == "key");
        vm.AddCommand.Execute(null);
        var manual = Assert.Single(vm.Result);
        Assert.Equal("session=manual", manual.Cookie);
        Assert.Contains(new("Authorization", authorization), manual.Headers);

        vm.Cookie = "";
        vm.UrlText = server.FileUri.AbsoluteUri + "\nhttps://other.test/file";
        vm.AddCommand.Execute(null);
        var other = Assert.Single(vm.Result, r => r.Uri.Host == "other.test");
        Assert.Null(other.Cookie);
        Assert.DoesNotContain(other.Headers, h => h.Key == "Referer");
    }

    private DownloadManager NewManager(ISecretProtector? protector = null) => new(new DownloadManagerOptions
    {
        QueueFilePath = QueuePath,
        SecretProtector = protector,
        DisableDefaultSecretProtector = protector is null,
        EngineOptionsFactory = bucket => new DownloadEngineOptions
        {
            SharedBucket = bucket,
            ProgressInterval = TimeSpan.FromMilliseconds(40),
            SnapshotInterval = TimeSpan.FromMilliseconds(100),
        },
    });

    private AddDownloadRequest Request(MockDownloadServer server, bool start = true, IReadOnlyList<KeyValuePair<string, string>>? headers = null) => new()
    {
        Uri = server.FileUri,
        TargetFolder = _dir,
        StartImmediately = start,
        Headers = headers ?? [],
        HttpVersion = HttpVersionPreference.Http11,
        Proxy = ProxySettings.None,
        Connections = 1,
    };

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private static async Task AssertCompletedAsync(DownloadManager manager, Guid id, MockDownloadServer server)
    {
        await WaitForAsync(() => manager.Get(id)?.State is DownloadState.Completed or DownloadState.Failed);
        var done = manager.Get(id)!;
        Assert.True(done.State == DownloadState.Completed, done.ErrorMessage);
        await using var file = File.OpenRead(done.FinalPath!);
        Assert.Equal(server.ExpectedSha256Hex, Convert.ToHexString(await SHA256.HashDataAsync(file)).ToLowerInvariant());
    }

    private sealed class Dialogs : IDialogService
    {
        public IReadOnlyList<AddDownloadRequest>? ShowAddUrl(string? initialUrl) => throw new NotSupportedException();
        public AppSettings? ShowSettings(AppSettings current) => throw new NotSupportedException();
        public bool Confirm(string title, string message) => throw new NotSupportedException();
        public void ShowMessage(string title, string message) => throw new NotSupportedException();
        public string? PickFolder(string? initial) => throw new NotSupportedException();
    }
}
