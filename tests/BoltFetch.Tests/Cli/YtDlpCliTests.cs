using BoltFetch.Cli;
using Spectre.Console;

namespace BoltFetch.Tests.Cli;

/// <summary>REVIEW 21d-1: <c>ytdlp</c> komutu geçersiz URL'de ve yt-dlp yokken çökmez; anlamlı hata + çıkış kodu verir.</summary>
public sealed class YtDlpCliTests
{
    private static (CliContext Ctx, StringWriter Err) NewContext()
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(o), Ansi = AnsiSupport.No, ColorSystem = ColorSystemSupport.NoColors });
        return (new CliContext(o, e, console, hookConsole: false) { LiveAllowed = false }, e);
    }

    [Theory]
    [InlineData("file:///C:/sample.mp4")]
    [InlineData("ftp://example.invalid/v")]
    [InlineData("relative/path")]
    [InlineData("-f")]
    public async Task Unsupported_url_exits_2_without_throwing(string url)
    {
        var (ctx, err) = NewContext();
        var code = await Program.RunAsync(["ytdlp", url], ctx);
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("Hata", err.ToString());
    }

    [Fact]
    public async Task Missing_ytdlp_exits_with_tool_message()
    {
        var missing = Path.Combine(Path.GetTempPath(), "BoltFetchBench", "tests", Guid.NewGuid().ToString("N"), "yt-dlp.exe");
        var (ctx, err) = NewContext();
        var code = await Program.RunAsync(["ytdlp", "https://example.invalid/watch?v=x", "--ytdlp", missing, "--list"], ctx);
        Assert.Equal(ExitCodes.ToolNotFound, code);
        Assert.Contains("yt-dlp bulunamadı", err.ToString());
    }
}
