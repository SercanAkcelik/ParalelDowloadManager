using System.Security.Cryptography;
using BoltFetch.Cli;
using BoltFetch.Tests.TestServer;
using Spectre.Console;

namespace BoltFetch.Tests.Cli;

public sealed class CliEndToEndTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"));

    public CliEndToEndTests() => Directory.CreateDirectory(_dir);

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

    private static (CliContext Ctx, StringWriter Out, StringWriter Err) NewContext()
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(o), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors });
        return (new CliContext(o, e, console, hookConsole: false) { LiveAllowed = false }, o, e);
    }

    [Fact]
    public async Task Download_succeeds_with_correct_hash()
    {
        await using var server = await MockDownloadServer.StartAsync();
        var (ctx, _, err) = NewContext();
        var target = Path.Combine(_dir, "ok.bin");

        var code = await Program.RunAsync(
            ["download", server.FileUri.ToString(), "-o", target, "-c", "4", "--sha256", server.ExpectedSha256Hex, "--quiet"], ctx);

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, err.ToString());
        Assert.Equal(server.ExpectedSha256, SHA256.HashData(File.ReadAllBytes(target)));
    }

    [Fact]
    public async Task Download_with_wrong_hash_exits_6_and_leaves_no_final_file()
    {
        await using var server = await MockDownloadServer.StartAsync();
        var (ctx, _, err) = NewContext();
        var target = Path.Combine(_dir, "bad.bin");

        var code = await Program.RunAsync(
            ["download", server.FileUri.ToString(), "-o", target, "--sha256", new string('0', 64), "--quiet"], ctx);

        Assert.Equal(6, code);
        Assert.Contains("Hata:", err.ToString());
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Probe_exits_0_and_prints_table()
    {
        await using var server = await MockDownloadServer.StartAsync();
        var (ctx, o, _) = NewContext();

        var code = await Program.RunAsync(["probe", server.FileUri.ToString()], ctx);

        Assert.Equal(0, code);
        var text = o.ToString();
        Assert.Contains("Range", text);
        Assert.Contains("güvenli", text);
    }

    [Fact]
    public async Task Resume_without_journal_exits_7()
    {
        await using var server = await MockDownloadServer.StartAsync();
        var (ctx, _, _) = NewContext();
        var code = await Program.RunAsync(["resume", server.FileUri.ToString(), "-o", Path.Combine(_dir, "none.bin")], ctx);
        Assert.Equal(7, code);
    }

    [Fact]
    public async Task Usage_error_exits_2()
    {
        var (ctx, _, err) = NewContext();
        var code = await Program.RunAsync(["download", "http://h/f", "-c", "99"], ctx);
        Assert.Equal(2, code);
        Assert.Contains("Hata:", err.ToString());
    }
}
