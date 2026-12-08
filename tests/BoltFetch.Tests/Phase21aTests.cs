using System.Diagnostics;
using System.Text.Json;

namespace BoltFetch.Tests;

public sealed class Phase21aTests
{
    [Fact]
    public void Manifests_KeepNonBlockingWebRequestAndHostsOptional()
    {
        var extension = Path.Combine(FindRepositoryRoot(), "extension");
        using var chrome = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(extension, "manifest.json")));
        using var firefox = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(extension, "manifest.firefox.json")));
        foreach (var manifest in new[] { chrome.RootElement, firefox.RootElement })
        {
            Assert.False(manifest.TryGetProperty("host_permissions", out _));
            Assert.Equal(new[] { "http://*/*", "https://*/*" }, ReadPermissions(manifest, "optional_host_permissions"));
            var required = ReadPermissions(manifest, "permissions");
            Assert.Equal(new[] { "webRequest" }, ReadPermissions(manifest, "optional_permissions"));
            Assert.DoesNotContain("webRequest", required);
            Assert.DoesNotContain("webRequestBlocking", required);
            Assert.DoesNotContain("tabs", required);
            Assert.DoesNotContain(required, permission => permission == "<all_urls>" || permission!.Contains("://"));
        }
        Assert.Equal(ReadPermissions(chrome.RootElement, "permissions"), ReadPermissions(firefox.RootElement, "permissions"));
    }

    [NodeFact]
    public Task Background_SyntaxIsValid() => RunNode("--check", "extension/background.js");

    [NodeFact]
    public Task Media_ClassificationAndBrowserLifecycle() => RunNode("--test", "tools/extension/test-media.mjs");

    private static string?[] ReadPermissions(JsonElement manifest, string name) =>
        manifest.GetProperty(name).EnumerateArray().Select(value => value.GetString()).ToArray();

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "BoltFetch.sln")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return directory!.FullName;
    }

    private static async Task RunNode(params string[] args)
    {
        var start = new ProcessStartInfo(NodeFactAttribute.NodePath!)
        {
            WorkingDirectory = FindRepositoryRoot(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }
        var diagnostics = await output + await errors;
        Assert.True(process.ExitCode == 0, diagnostics);
    }

    private sealed class NodeFactAttribute : FactAttribute
    {
        public static string? NodePath { get; } = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => Path.Combine(path.Trim('"'), OperatingSystem.IsWindows() ? "node.exe" : "node"))
            .FirstOrDefault(File.Exists);

        public NodeFactAttribute()
        {
            if (NodePath is null)
                Skip = "Node.js is not available on PATH.";
        }
    }
}
