using System.CommandLine;
using System.Globalization;
using Spectre.Console;

namespace BoltFetch.Cli.Commands;

internal static class BenchmarkCommand
{
    public static Command Create(CliContext ctx, Option<bool> verbose)
    {
        var command = new Command("benchmark", "BoltFetch'i aria2c ve curl ile karşılaştırır (1 ısınma turu + --runs tur).");
        var url = RequestFactory.UrlArgument();
        var net = new NetworkOptions();
        var connections = new Option<int>("--connections", "-n")
        {
            Description = "Eşit bağlantı sayısı N (boltfetch ve aria2c -x N -s N); curl tek bağlantı (1..32).",
            DefaultValueFactory = _ => 8,
        };
        connections.Validators.Add(r =>
        {
            var v = r.GetValueOrDefault<int>();
            if (v is < 1 or > 32)
            {
                r.AddError($"--connections 1 ile 32 arasında olmalı (verilen: {v}).");
            }
        });
        var runs = new Option<int>("--runs")
        {
            Description = "Ölçülen tur sayısı (ısınma hariç).",
            DefaultValueFactory = _ => 3,
        };
        runs.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is < 1 or > 50)
            {
                r.AddError("--runs 1 ile 50 arasında olmalı.");
            }
        });
        var tools = new Option<string>("--tools")
        {
            Description = "Virgülle ayrılmış araçlar: boltfetch,aria2c,curl.",
            DefaultValueFactory = _ => "boltfetch,aria2c,curl",
        };
        tools.Validators.Add(r =>
        {
            var list = ParseTools(r.GetValueOrDefault<string>());
            if (list.Count == 0 || list.Any(static t => !BenchmarkRunner.KnownTools.Contains(t)))
            {
                r.AddError("--tools yalnız boltfetch, aria2c, curl içerebilir (virgülle ayrılmış).");
            }
        });
        command.Arguments.Add(url);
        command.Options.Add(connections);
        command.Options.Add(runs);
        command.Options.Add(tools);
        net.Http.Description = "HTTP sürümü (yalnız boltfetch için): 1, 2 (varsayılan) veya 3.";
        command.Options.Add(net.Http);
        net.UserAgent.Description = "User-Agent değeri (yalnız boltfetch için; varsayılan BoltFetch/{sürüm}).";
        command.Options.Add(net.UserAgent);

        command.SetAction((pr, _) =>
        {
            RequestFactory.TryParseUri(pr.GetValue(url)!, out var uri);
            return CommandSupport.RunAsync(ctx, pr.GetValue(verbose), async cancel =>
            {
                var n = pr.GetValue(connections);
                var summaries = await BenchmarkRunner.RunAsync(
                    uri, n, pr.GetValue(runs), ParseTools(pr.GetValue(tools)), net.GetHttp(pr), ctx.Error, cancel.Token, pr.GetValue(net.UserAgent)).ConfigureAwait(false);

                var table = new Table().Border(TableBorder.Rounded)
                    .AddColumn("Araç").AddColumn("Medyan süre").AddColumn("Medyan hız").AddColumn("Min / Maks süre").AddColumn("Doğrulama");
                foreach (var s in summaries)
                {
                    table.AddRow(
                        new Text(s.Tool),
                        new Text(Fmt(s.MedianSeconds, " sn")),
                        new Text(Fmt(s.MedianMiBps, " MiB/s")),
                        new Text(s.MinSeconds is { } mn && s.MaxSeconds is { } mx
                            ? string.Create(CultureInfo.InvariantCulture, $"{mn:0.00} / {mx:0.00} sn")
                            : "-"),
                        new Text(s.Status));
                }

                ctx.Console.Write(table);
                return summaries.Any(static s => s.MedianSeconds is not null) ? ExitCodes.Success : ExitCodes.Unexpected;
            });
        });
        return command;
    }

    internal static List<string> ParseTools(string? text) =>
        (text ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static t => t.ToLowerInvariant())
            .Distinct()
            .ToList();

    private static string Fmt(double? v, string unit) =>
        v is { } x ? x.ToString("0.00", CultureInfo.InvariantCulture) + unit : "-";
}
