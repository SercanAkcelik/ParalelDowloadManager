using System.CommandLine;
using System.Reflection;
using BoltFetch.Cli;
using BoltFetch.Cli.Commands;
using BoltFetch.Media.Tools;
using BoltFetch.Media.YtDlp;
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
        root.Subcommands.Add(CreateYtDlpCommand(ctx, verbose));
        root.Subcommands.Add(BenchmarkCommand.Create(ctx, verbose));
        return root;
    }

    private static Command CreateYtDlpCommand(CliContext ctx, Option<bool> verbose)
    {
        var command = new Command("ytdlp", "yt-dlp ile video indirir veya kalite seçeneklerini listeler.");
        var url = new Argument<string>("url") { Description = "HTTP veya HTTPS video adresi." };
        url.Validators.Add(result =>
        {
            if (!Uri.TryCreate(result.GetValueOrDefault<string>(), UriKind.Absolute, out var address) ||
                address.Scheme is not ("http" or "https"))
            {
                result.AddError("Yalnız HTTP ve HTTPS adresleri desteklenir.");
            }
        });
        var list = new Option<bool>("--list") { Description = "Kalite seçeneklerini listeler." };
        var format = new Option<string>("-f")
        {
            Description = "yt-dlp biçim seçicisi.",
            DefaultValueFactory = _ => YtDlpClient.BestFormatSelector,
        };
        var output = new Option<string>("--output", "-o")
        {
            Description = "Uzantısız hedef dosya yolu.",
            DefaultValueFactory = _ => "video",
        };
        var ytdlp = new Option<string?>("--ytdlp") { Description = "yt-dlp.exe dosyasının yolu." };
        var ffmpeg = new Option<string?>("--ffmpeg") { Description = "ffmpeg.exe dosyasının yolu." };
        command.Arguments.Add(url);
        command.Options.Add(list);
        command.Options.Add(format);
        command.Options.Add(output);
        command.Options.Add(ytdlp);
        command.Options.Add(ffmpeg);
        command.SetAction((parse, _) => CommandSupport.RunAsync(ctx, parse.GetValue(verbose), async cancel =>
        {
            var configuredPath = parse.GetValue(ytdlp);
            var executable = configuredPath is null
                ? YtDlpLocator.Find(null)
                : File.Exists(configuredPath) ? Path.GetFullPath(configuredPath) : null;
            if (executable is null)
            {
                throw new YtDlpException(YtDlpErrorCode.ToolNotFound, "yt-dlp bulunamadı.");
            }
            var client = new YtDlpClient(executable);
            var options = new YtDlpOptions(FfmpegLocator.Find(parse.GetValue(ffmpeg)));
            var address = new Uri(parse.GetRequiredValue(url), UriKind.Absolute);
            if (parse.GetValue(list))
            {
                var info = await client.GetInfoAsync(address, options, cancel.Token).ConfigureAwait(false);
                foreach (var choice in YtDlpClient.BuildChoices(info))
                {
                    var requirement = choice.RequiresFfmpeg ? "\tffmpeg gerekli" : string.Empty;
                    ctx.Out.WriteLine($"{choice.Label}\t{choice.FormatSelector}{requirement}");
                }
            }
            else
            {
                var path = await client.DownloadAsync(address, parse.GetRequiredValue(format), parse.GetRequiredValue(output),
                    options, null, cancel.Token).ConfigureAwait(false);
                ctx.Out.WriteLine(path);
            }

            return ExitCodes.Success;
        }, () => "aynı ytdlp komutunu yeniden çalıştırın"));
        return command;
    }
}
