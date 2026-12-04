using System.CommandLine;
using System.Globalization;
using BoltFetch.Cli.Parsing;
using BoltFetch.Engine;
using BoltFetch.Models;
using Spectre.Console;

namespace BoltFetch.Cli.Commands;

internal static class ProbeCommand
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public static Command Create(CliContext ctx, Option<bool> verbose)
    {
        var command = new Command("probe", "Sunucu yeteneklerini ve dosya bilgisini gösterir (indirmez).");
        var url = RequestFactory.UrlArgument();
        var net = new NetworkOptions();
        command.Arguments.Add(url);
        net.AddTo(command);

        command.SetAction((pr, _) =>
        {
            RequestFactory.TryParseUri(pr.GetValue(url)!, out var uri);
            return CommandSupport.RunAsync(ctx, pr.GetValue(verbose), async cancel =>
            {
                var request = new DownloadRequest
                {
                    Uri = uri,
                    Headers = net.GetHeaders(pr),
                    Cookie = pr.GetValue(net.Cookie),
                    UserAgent = pr.GetValue(net.UserAgent),
                    KeepHeadersOnRedirect = pr.GetValue(net.KeepHeadersOnRedirect),
                    HttpVersion = net.GetHttp(pr),
                    Connections = 1,
                };
                using var invoker = new HttpMessageInvoker(ConnectionFactory.CreateHandler(request), disposeHandler: true);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
                timeout.CancelAfter(Timeout);
                ProbeResult info;
                try
                {
                    info = await new HttpProbe(invoker).ProbeAsync(request, timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested && timeout.IsCancellationRequested)
                {
                    throw new BoltFetchException(BoltFetchErrorCode.ProbeTimeout, $"Sunucu {Timeout.TotalSeconds:0} sn içinde yanıt vermedi.");
                }

                Write(ctx, info, TimeProvider.System, request.Headers.Count > 0 || request.Cookie is not null);
                return ExitCodes.Success;
            });
        });
        return command;
    }

    internal static List<(string Key, string Value)> Rows(ProbeResult info, TimeProvider time, bool hadCustomHeaders)
    {
        var kind = ResumeValidator.Classify(info, time);
        var ifRange = ResumeValidator.IfRangeValue(kind, info.ETag, info.LastModified);
        var validator = kind switch
        {
            ResumeValidatorKind.StrongETag => $"güçlü ETag: {ifRange}",
            ResumeValidatorKind.LastModified => $"Last-Modified (Date'ten >= 60 sn eski): {ifRange}",
            _ => "yok",
        };

        string safety;
        if (!info.SupportsRanges || info.TotalBytes is not > 0)
        {
            safety = "güvenli değil: Range desteklenmiyor ya da boyut bilinmiyor (tek bağlantı, resume yok)";
        }
        else if (kind == ResumeValidatorKind.None)
        {
            safety = "güvenli değil: güvenilir doğrulayıcı yok (--force-resume gerekir)";
        }
        else
        {
            safety = "güvenli";
        }

        var etag = info.ETag is not null
            ? $"{info.ETag} (güçlü)"
            : info.IsWeakETag ? "zayıf (If-Range'de kullanılmaz)" : "yok";

        return
        [
            ("Nihai URL", info.FinalUri.ToString()),
            ("Boyut", info.TotalBytes is { } t ? $"{SizeFormatter.Bytes(t)} ({t.ToString(CultureInfo.InvariantCulture)} bayt)" : "bilinmiyor"),
            ("Range desteği", info.SupportsRanges ? "evet" : "hayır"),
            ("ETag", etag),
            ("Last-Modified", info.LastModified?.ToString("R", CultureInfo.InvariantCulture) ?? "yok"),
            ("Date", info.Date?.ToString("R", CultureInfo.InvariantCulture) ?? "yok"),
            ("If-Range doğrulayıcısı", validator),
            ("Resume güvenliği", safety),
            ("Content-Encoding", string.IsNullOrWhiteSpace(info.ContentEncoding) ? "yok" : info.ContentEncoding),
            ("Dosya adı", info.FileName),
            ("HTTP sürümü", info.HttpVersion.ToString(2)),
            ("Yönlendirmede başlıklar", hadCustomHeaders ? (info.FinalHeadersKept ? "korundu" : "düşürüldü") : "başlık verilmedi"),
        ];
    }

    private static void Write(CliContext ctx, ProbeResult info, TimeProvider time, bool hadCustomHeaders)
    {
        var rows = Rows(info, time, hadCustomHeaders);
        var table = new Table().Border(TableBorder.Rounded).AddColumn("Alan").AddColumn("Değer");
        foreach (var (k, v) in rows)
        {
            table.AddRow(new Text(k), new Text(v));
        }

        ctx.Console.Write(table);
    }
}
