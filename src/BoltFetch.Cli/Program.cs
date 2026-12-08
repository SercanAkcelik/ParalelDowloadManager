using System.CommandLine;
using System.Reflection;
using BoltFetch.Cli;
using BoltFetch.Cli.Commands;
using Spectre.Console;

internal static class Program
{
    private static Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Console.InputEncoding = new System.Text.UTF8Encoding(false);
        }
        catch (IOException)
        {
            // konsol yok (ör. yönlendirilmiş); varsayılan kodlama kalır
        }

        return RunAsync(args);
    }

    /// <summary>Süreç içi giriş noktası (testler de kullanır); çıkış kodunu döndürür.</summary>
    internal static Task<int> RunAsync(string[] args) =>
        RunAsync(args, new CliContext(Console.Out, Console.Error, AnsiConsole.Console));

    internal static async Task<int> RunAsync(string[] args, CliContext ctx)
    {
        var root = BuildRoot(ctx, out _);
        var parse = root.Parse(args);
        if (parse.Errors.Count > 0)
        {
            foreach (var e in parse.Errors)
            {
                ctx.Error.WriteLine($"Hata: {e.Message}");
            }

            ctx.Error.WriteLine("İpucu: ayrıntı için 'boltfetch --help' ya da 'boltfetch <komut> --help'.");
            return ExitCodes.Usage;
        }

        var config = new InvocationConfiguration
        {
            ProcessTerminationTimeout = null, // Ctrl+C'yi CancelScope yönetir
            EnableDefaultExceptionHandler = false,
            Output = ctx.Out,
            Error = ctx.Error,
        };
        return await parse.InvokeAsync(config).ConfigureAwait(false);
    }

    internal static RootCommand BuildRoot(CliContext ctx, out Option<bool> verbose)
    {
        var root = new RootCommand("BoltFetch: paralel, devam ettirilebilir, güvenli HTTP indirici.");
        verbose = new Option<bool>("--verbose")
        {
            Description = "Hatalarda yığın izini de yazar.",
            Recursive = true,
        };
        root.Options.Add(verbose);
        root.Subcommands.Add(DownloadCommand.Create(ctx, verbose, isResume: false));
        root.Subcommands.Add(DownloadCommand.Create(ctx, verbose, isResume: true));
        root.Subcommands.Add(ProbeCommand.Create(ctx, verbose));
        root.Subcommands.Add(HlsCommand.Create(ctx, verbose));
        root.Subcommands.Add(DashCommand.Create(ctx, verbose));
        root.Subcommands.Add(BenchmarkCommand.Create(ctx, verbose));
        return root;
    }
}
