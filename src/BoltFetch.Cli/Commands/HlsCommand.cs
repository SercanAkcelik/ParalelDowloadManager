using System.CommandLine;
using BoltFetch.Cli.Parsing;
using BoltFetch.Media.Hls;

namespace BoltFetch.Cli.Commands;

internal static class HlsCommand
{
    public static Command Create(CliContext ctx, Option<bool> verbose)
    {
        var command = new Command("hls", "DRM'siz HLS video indirir veya varyantları listeler.");
        var url = RequestFactory.UrlArgument();
        var net = new NetworkOptions();
        var output = new Option<string?>("--output", "-o") { Description = "Hedef dosya yolu." };
        var connections = new Option<int>("--connections", "-c")
        {
            Description = "Paralel segment sayısı (1..16).",
            DefaultValueFactory = _ => 6,
        };
        var maxHeight = new Option<int?>("--max-height") { Description = "Azami varyant yüksekliği (piksel)." };
        var ffmpeg = new Option<string?>("--ffmpeg") { Description = "ffmpeg.exe dosyasının yolu (ses ayrı akıştaysa birleştirmek için)." };
        var list = new Option<bool>("--list") { Description = "Varyantları gösterir." };

        connections.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<int>() is < 1 or > 16)
            {
                result.AddError("--connections değeri 1 ile 16 arasında olmalı.");
            }
        });
        maxHeight.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<int?>() is <= 0)
            {
                result.AddError("--max-height değeri pozitif olmalı.");
            }
        });
        url.Validators.Add(result =>
        {
            if (RequestFactory.TryParseUri(result.GetValueOrDefault<string>(), out var uri) && uri.UserInfo.Length > 0)
            {
                result.AddError("HLS adresi kullanıcı bilgisi içeremez.");
            }
        });

        command.Arguments.Add(url);
        net.AddTo(command);
        command.Options.Add(output);
        command.Options.Add(connections);
        command.Options.Add(maxHeight);
        command.Options.Add(ffmpeg);
        command.Options.Add(list);

        command.SetAction((parse, _) => CommandSupport.RunAsync(ctx, parse.GetValue(verbose), async cancel =>
        {
            RequestFactory.TryParseUri(parse.GetValue(url), out var uri);
            var request = new HlsDownloadRequest
            {
                PlaylistUri = uri,
                OutputPath = parse.GetValue(output) ?? string.Empty,
                Connections = parse.GetValue(connections),
                MaxHeight = parse.GetValue(maxHeight),
                FfmpegPath = parse.GetValue(ffmpeg),
                Headers = net.GetHeaders(parse),
                Cookie = parse.GetValue(net.Cookie),
                UserAgent = parse.GetValue(net.UserAgent),
                Proxy = net.GetProxy(parse),
                KeepHeadersOnRedirect = parse.GetValue(net.KeepHeadersOnRedirect),
                HttpVersion = net.GetHttp(parse),
            };
            var downloader = new HlsDownloader();
            if (parse.GetValue(list))
            {
                var variants = await downloader.ListVariantsAsync(request, cancel.Token).ConfigureAwait(false);
                if (variants.Count == 0)
                {
                    ctx.Out.WriteLine("Tek medya listesi.");
                }

                foreach (var variant in variants)
                {
                    var resolution = variant.Height.HasValue ? $"{variant.Width}x{variant.Height}" : "çözünürlük bilinmiyor";
                    ctx.Out.WriteLine($"{resolution}\t{variant.Bandwidth} bit/sn\t{variant.Uri.AbsoluteUri}");
                }
            }
            else
            {
                var result = await downloader.DownloadAsync(request, cancellationToken: cancel.Token).ConfigureAwait(false);
                ctx.Out.WriteLine($"{result.OutputPath} ({result.SegmentCount} segment, {SizeFormatter.Bytes(result.BytesWritten)})");
                foreach (var warning in result.Warnings)
                {
                    ctx.Error.WriteLine($"Uyarı: {warning}");
                }
            }

            return ExitCodes.Success;
        }, () => "aynı hls komutunu yeniden çalıştırın"));
        return command;
    }
}
