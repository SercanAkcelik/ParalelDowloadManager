using System.Security;
using BoltFetch.Integration;
using BoltFetch.Ipc;
using BoltFetch.Settings;

namespace BoltFetch.Tests;

/// <summary>Faz 11b: .url ayrıştırma, pano URL süzgeci, --minimized, Run komut satırı/eşitleme, yeni ayar alanları (gerçek kayıt defterine/panoya dokunmaz).</summary>
public sealed class Phase11bTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bolt11b-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ---- InternetShortcut ----

    [Theory]
    [InlineData("[InternetShortcut]\r\nURL=https://example.com/a.zip\r\n")]
    [InlineData("[InternetShortcut]\nURL=https://example.com/a.zip\n")]
    [InlineData("\uFEFF[InternetShortcut]\r\nURL=https://example.com/a.zip")]
    [InlineData("[internetshortcut]\r\nurl = https://example.com/a.zip \r\n")]
    [InlineData("[InternetShortcut]\r\nIconIndex=0\r\nURL=https://example.com/a.zip\r\nIconFile=x.ico\r\n")]
    [InlineData("[Other]\r\nURL=http://evil.example/x\r\n[InternetShortcut]\r\nURL=https://example.com/a.zip\r\n")]
    public void InternetShortcut_parses_valid_url(string content)
    {
        Assert.True(InternetShortcut.TryParse(content, out var url));
        Assert.Equal("https://example.com/a.zip", url.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[InternetShortcut]\r\nIconIndex=0\r\n")]
    [InlineData("URL=https://example.com/a.zip\r\n")]
    [InlineData("[Other]\r\nURL=https://example.com/a.zip\r\n")]
    [InlineData("[InternetShortcut]\r\nURL=ftp://example.com/a.zip\r\n")]
    [InlineData("[InternetShortcut]\r\nURL=https://user:pw@example.com/a.zip\r\n")]
    [InlineData("[InternetShortcut]\r\nURL=javascript:alert(1)\r\n")]
    [InlineData("[InternetShortcut]\r\nURL=file:///C:/Windows/system32/calc.exe\r\n")]
    [InlineData("[InternetShortcut]\r\nURL=\r\n")]
    public void InternetShortcut_rejects(string content) => Assert.False(InternetShortcut.TryParse(content, out _));

    [Fact]
    public void InternetShortcut_rejects_null_and_oversized_content()
    {
        Assert.False(InternetShortcut.TryParse(null, out _));
        var big = "[InternetShortcut]\r\nURL=https://example.com/a\r\n" + new string(';', InternetShortcut.MaxContentLength);
        Assert.False(InternetShortcut.TryParse(big, out _));
    }

    // ---- ClipboardUrlFilter / UrlTextExtractor ----

    [Theory]
    [InlineData("https://example.com/a.zip", "https://example.com/a.zip")]
    [InlineData("  http://example.com/b  \r\n", "http://example.com/b")]
    [InlineData("\thttps://example.com/c?x=1#y\n", "https://example.com/c?x=1#y")]
    public void ClipboardFilter_accepts_single_url_trimmed(string text, string expected)
    {
        Assert.True(ClipboardUrlFilter.TryGetUrl(text, out var url));
        Assert.Equal(expected, url.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("merhaba dünya")]
    [InlineData("indir: https://example.com/a.zip lütfen")]
    [InlineData("https://example.com/a.zip https://example.com/b.zip")]
    [InlineData("https://example.com/a.zip\r\nhttps://example.com/b.zip")]
    [InlineData("https://example.com/a.zip\nbir şey")]
    [InlineData("ftp://example.com/a.zip")]
    [InlineData("file:///C:/x.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pw@example.com/a.zip")]
    [InlineData("example.com/a.zip")]
    public void ClipboardFilter_rejects(string? text) => Assert.False(ClipboardUrlFilter.TryGetUrl(text, out _));

    [Fact]
    public void ClipboardFilter_rejects_over_4096_but_accepts_exactly_4096()
    {
        const string prefix = "https://example.com/";
        Assert.True(ClipboardUrlFilter.TryGetUrl(prefix + new string('a', UrlValidator.MaxUrlLength - prefix.Length), out _));
        Assert.False(ClipboardUrlFilter.TryGetUrl(prefix + new string('a', UrlValidator.MaxUrlLength - prefix.Length + 1), out _));
    }

    [Fact]
    public void UrlTextExtractor_tries_each_line_dedupes_and_caps()
    {
        var urls = UrlTextExtractor.Extract("https://a.example/1\r\nnot a url\n\nhttps://a.example/1\nhttp://b.example/2\nftp://c.example/3");
        Assert.Equal(["https://a.example/1", "http://b.example/2"], urls.Select(u => u.AbsoluteUri));

        var many = string.Join('\n', Enumerable.Range(0, 250).Select(i => $"https://example.com/{i}"));
        Assert.Equal(UrlTextExtractor.DefaultMaxUrls, UrlTextExtractor.Extract(many).Count);

        Assert.Empty(UrlTextExtractor.Extract("yalnız bir cümle https://example.com/a içinde"));
        Assert.Empty(UrlTextExtractor.Extract(null));
    }

    // ---- --minimized ----

    [Fact]
    public void Parse_minimized_alone_is_show_minimized()
    {
        var r = CommandLineRequest.Parse(["--minimized"]);
        Assert.Equal(CommandKind.Show, r.Kind);
        Assert.True(r.Minimized);
        Assert.False(CommandLineRequest.Parse([]).Minimized);
    }

    [Fact]
    public void Parse_minimized_with_other_arguments_is_invalid_and_unknown_flags_still_rejected()
    {
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--minimized", "--add", "https://example.com/a"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--add", "https://example.com/a", "--minimized"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--minimized", "--start"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--minimized", "https://example.com/a"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--minimised"]).Kind);
        Assert.Equal(CommandKind.Invalid, CommandLineRequest.Parse(["--minimized", "--bogus"]).Kind);
    }

    // ---- Windows ile başlat ----

    [Fact]
    public void BuildCommand_quotes_path_and_appends_minimized()
    {
        Assert.Equal("\"C:\\Program Files\\Bolt Fetch\\BoltFetch.Desktop.exe\" --minimized",
            StartupRegistration.BuildCommand(@"C:\Program Files\Bolt Fetch\BoltFetch.Desktop.exe"));
        Assert.Equal("\"C:\\a\\b.exe\" --minimized", StartupRegistration.BuildCommand(@"C:\a\b.exe"));
        Assert.Throws<ArgumentException>(() => StartupRegistration.BuildCommand(""));
        Assert.Throws<ArgumentException>(() => StartupRegistration.BuildCommand("C:\\a\"b.exe"));
    }

    private sealed class FakeStore : IRunValueStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public List<string> Calls { get; } = [];
        public Exception? ThrowOnSet { get; set; }

        public string? Get(string name) => Values.GetValueOrDefault(name);

        public void Set(string name, string value)
        {
            Calls.Add("set");
            if (ThrowOnSet is not null)
            {
                throw ThrowOnSet;
            }

            Values[name] = value;
        }

        public void Delete(string name)
        {
            Calls.Add("delete");
            Values.Remove(name);
        }
    }

    [Fact]
    public void Startup_disabled_without_value_never_writes_or_deletes()
    {
        var store = new FakeStore();
        Assert.Null(StartupRegistration.Apply(store, enabled: false, @"C:\x\app.exe"));
        Assert.Empty(store.Calls);
        Assert.Empty(store.Values);
    }

    [Fact]
    public void Startup_enabled_writes_then_updates_only_when_path_changes()
    {
        var store = new FakeStore();
        Assert.Null(StartupRegistration.Apply(store, true, @"C:\x\app.exe"));
        Assert.Equal("\"C:\\x\\app.exe\" --minimized", store.Values[StartupRegistration.ValueName]);

        store.Calls.Clear();
        Assert.Null(StartupRegistration.Apply(store, true, @"C:\x\app.exe"));
        Assert.Empty(store.Calls); // aynı yol: yazma yok

        Assert.Null(StartupRegistration.Apply(store, true, @"D:\moved\app.exe"));
        Assert.Equal(["set"], store.Calls);
        Assert.Equal("\"D:\\moved\\app.exe\" --minimized", store.Values[StartupRegistration.ValueName]);
    }

    [Fact]
    public void Startup_disabled_deletes_existing_value()
    {
        var store = new FakeStore();
        store.Values[StartupRegistration.ValueName] = "\"C:\\x\\app.exe\" --minimized";
        Assert.Null(StartupRegistration.Apply(store, false, @"C:\x\app.exe"));
        Assert.Equal(["delete"], store.Calls);
        Assert.Empty(store.Values);
    }

    [Fact]
    public void Startup_store_failures_return_message_instead_of_throwing()
    {
        foreach (var ex in new Exception[] { new UnauthorizedAccessException("reddedildi"), new SecurityException("güvenlik"), new IOException("g/ç") })
        {
            var store = new FakeStore { ThrowOnSet = ex };
            var message = StartupRegistration.Apply(store, true, @"C:\x\app.exe");
            Assert.NotNull(message);
            Assert.Contains(ex.Message, message);
        }

        Assert.NotNull(StartupRegistration.Apply(new FakeStore(), true, null)); // exe yolu yok
    }

    // ---- Ayarlar ----

    [Fact]
    public void AppSettings_new_fields_default_to_false()
    {
        var s = new AppSettings();
        Assert.False(s.MonitorClipboard);
        Assert.False(s.StartWithWindows);
        Assert.False(s.Clone().MonitorClipboard);
    }

    [Fact]
    public void Settings_json_without_new_fields_loads_with_both_false()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{\"FormatVersion\":1,\"DefaultConnections\":6,\"ComputeHash\":true}");

        var loaded = new SettingsStore(path, null, disableDefaultProtector: true).Load();
        Assert.Null(loaded.Warning);
        Assert.Equal(6, loaded.Settings.DefaultConnections);
        Assert.True(loaded.Settings.ComputeHash);
        Assert.False(loaded.Settings.MonitorClipboard);
        Assert.False(loaded.Settings.StartWithWindows);
    }

    [Fact]
    public void Settings_new_fields_round_trip()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path, null, disableDefaultProtector: true);
        store.Save(new AppSettings { MonitorClipboard = true, StartWithWindows = true });
        var text = File.ReadAllText(path);
        Assert.Contains("MonitorClipboard", text);
        Assert.Contains("StartWithWindows", text);

        var loaded = new SettingsStore(path, null, disableDefaultProtector: true).Load().Settings;
        Assert.True(loaded.MonitorClipboard);
        Assert.True(loaded.StartWithWindows);

        store.Save(new AppSettings { MonitorClipboard = true });
        var again = new SettingsStore(path, null, disableDefaultProtector: true).Load().Settings;
        Assert.True(again.MonitorClipboard);
        Assert.False(again.StartWithWindows);
    }
}
