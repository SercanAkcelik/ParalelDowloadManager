using Spectre.Console;

namespace BoltFetch.Cli;

/// <summary>Komutların kullandığı çıktı hedefleri (testte değiştirilebilir).</summary>
internal sealed class CliContext(TextWriter output, TextWriter error, IAnsiConsole console, bool hookConsole = true)
{
    public TextWriter Out { get; } = output;

    public TextWriter Error { get; } = error;

    public IAnsiConsole Console { get; } = console;

    /// <summary>true ise Ctrl+C (Console.CancelKeyPress) bağlanır; testlerde kapatılır.</summary>
    public bool HookConsole { get; } = hookConsole;

    /// <summary>false ise canlı Spectre çizimi yapılmaz (testler).</summary>
    public bool LiveAllowed { get; init; } = true;
}
