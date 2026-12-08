using System.Diagnostics;
using System.Text.Json;
using BoltFetch.NativeMessaging;

namespace BoltFetch.Tests;

/// <summary>Faz 13b: tarayıcı uzantısının (extension/) statik denetimi.</summary>
public sealed class Phase13bTests
{
    private static string ExtensionDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BoltFetch.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "extension");
    }

    private static JsonElement Manifest()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(ExtensionDir(), "manifest.json")));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Manifest_IsMv3_WithFixedKey()
    {
        var m = Manifest();
        Assert.Equal(3, m.GetProperty("manifest_version").GetInt32());
        Assert.Equal(BrowserExtension.PublicKeyBase64, m.GetProperty("key").GetString());
        Assert.Equal(BrowserExtension.Id, BrowserExtension.ComputeId(Convert.FromBase64String(m.GetProperty("key").GetString()!)));
    }

    [Fact]
    public void Manifest_Permissions_AreExpected_AndNoHostPermissions()
    {
        var m = Manifest();
        var perms = m.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Order().ToArray();
        Assert.Equal(new[] { "activeTab", "contextMenus", "cookies", "downloads", "nativeMessaging", "storage" }, perms);
        Assert.False(m.TryGetProperty("host_permissions", out _));
        var optional = m.GetProperty("optional_host_permissions").EnumerateArray().Select(p => p.GetString()).Order().ToArray();
        Assert.Equal(new[] { "http://*/*", "https://*/*" }, optional);
    }

    [Fact]
    public void Manifest_ReferencedFiles_Exist()
    {
        var dir = ExtensionDir();
        var m = Manifest();
        var files = new List<string>
        {
            m.GetProperty("background").GetProperty("service_worker").GetString()!,
            m.GetProperty("action").GetProperty("default_popup").GetString()!,
        };
        files.AddRange(m.GetProperty("icons").EnumerateObject().Select(p => p.Value.GetString()!));
        foreach (var f in files)
        {
            Assert.True(File.Exists(Path.Combine(dir, f)), f);
        }
    }

    [Fact]
    public void Scripts_ContainHostName_AndDoNotLogSecrets()
    {
        var dir = ExtensionDir();
        Assert.Contains($"\"{BrowserExtension.HostName}\"", File.ReadAllText(Path.Combine(dir, "settings.js")));
        foreach (var js in Directory.GetFiles(dir, "*.js"))
        {
            Assert.DoesNotContain("console.", File.ReadAllText(js));
        }
    }

    [Fact]
    public void Scripts_HaveValidSyntax_WhenNodeAvailable()
    {
        ProcessStartInfo Psi(string args) => new("node", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        try
        {
            using var probe = Process.Start(Psi("--version"));
            if (probe is null)
            {
                return;
            }

            probe.WaitForExit();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return; // node yok: atla
        }

        foreach (var js in Directory.GetFiles(ExtensionDir(), "*.js"))
        {
            var psi = Psi($"--check \"{js}\"");
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit();
            Assert.True(p.ExitCode == 0, $"{Path.GetFileName(js)}: {err}");
        }
    }
}
