using System.CommandLine;
using BoltFetch.Engine;
using BoltFetch.Cli.UI;

namespace BoltFetch.Cli.Commands;

internal static class DownloadCommand
{
    public static Command Create(
        CliContext ctx, Option<bool> verbose, bool isResume, NetworkOptions? networkOptions = null, TransferOptions? transferOptions = null)
    {
        var command = new Command(
            isResume ? "resume" : "download",
            isResume
                ? "Yarım kalan indirmeyi (journal ile) sürdürür; devam edilecek kayıt yoksa hata verir."
                : "Bir URL'yi paralel bağlantılarla indirir.");
        var url = RequestFactory.UrlArgument();
        var net = networkOptions ?? new NetworkOptions();
        var transfer = transferOptions ?? new TransferOptions();
        command.Arguments.Add(url);
        net.AddTo(command);
        transfer.AddTo(command, isResume);

        command.SetAction((pr, _) =>
        {
            var uriText = pr.GetValue(url)!;
            RequestFactory.TryParseUri(uriText, out var uri);
            var quiet = pr.GetValue(transfer.Quiet);
            var output = pr.GetValue(transfer.Output);
            return CommandSupport.RunAsync(
                ctx,
                pr.GetValue(verbose),
                async cancel =>
                {
                    var request = RequestFactory.Build(pr, net, transfer, uri, isResume);
                    var renderer = new ConsoleProgressRenderer(
                        ctx.Console, ctx.Out, ctx.Error, quiet, live: ConsoleProgressRenderer.ShouldDrawLive(quiet) && ctx.LiveAllowed);
                    var engine = new DownloadEngine();
                    var result = await renderer.RunAsync(
                        progress => engine.DownloadAsync(request, progress, cancel.Token), uriText).ConfigureAwait(false);
                    renderer.WriteSummary(result, request.ExpectedHash is not null);
                    return ExitCodes.Success;
                },
                () => "boltfetch resume " + QuoteArg(uriText) + (output is null ? string.Empty : " -o " + QuoteArg(output)));
        });
        return command;
    }

    internal static string QuoteArg(string value) =>
        value.Length > 0 && value.All(static c => !char.IsWhiteSpace(c) && c != '"') ? value : "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
