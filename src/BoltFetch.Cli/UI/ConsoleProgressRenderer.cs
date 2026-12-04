using BoltFetch.Cli.Parsing;
using BoltFetch.Models;
using BoltFetch.Telemetry;
using Spectre.Console;

namespace BoltFetch.Cli.UI;

/// <summary>Son ilerleme anlık görüntüsünü saklar; Spectre döngüsü okur (iş parçacığı sırası sorunu olmaz).</summary>
internal sealed class LatestProgress : IProgress<DownloadProgress>
{
    private DownloadProgress? _latest;

    public DownloadProgress? Latest => Volatile.Read(ref _latest);

    public void Report(DownloadProgress value) => Volatile.Write(ref _latest, value);
}

/// <summary>Canlı Spectre ilerleme çubuğu ve bitiş özeti; yönlendirilmiş/--quiet çıktıda sade satırlar.</summary>
internal sealed class ConsoleProgressRenderer(IAnsiConsole console, TextWriter plainOut, TextWriter plainError, bool quiet, bool live)
{
    /// <summary>Canlı çizim yalnızca --quiet değilken ve çıktı yönlendirilmemişken yapılır.</summary>
    public static bool ShouldDrawLive(bool quiet) => !quiet && !Console.IsOutputRedirected;

    public async Task<DownloadResult> RunAsync(
        Func<IProgress<DownloadProgress>?, Task<DownloadResult>> start, string url)
    {
        if (!live)
        {
            if (!quiet)
            {
                plainOut.WriteLine($"İndiriliyor: {url}");
            }

            return await start(null).ConfigureAwait(false);
        }

        var latest = new LatestProgress();
        DownloadResult? result = null;
        await console.Progress()
            .AutoClear(false)
            .HideCompleted(false)
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn())
            .StartAsync(async ctx =>
            {
                var task = ctx.AddTask("İndiriliyor", autoStart: true, maxValue: 1);
                task.IsIndeterminate = true;
                var work = start(latest);
                while (true)
                {
                    var finished = await Task.WhenAny(work, Task.Delay(100)).ConfigureAwait(false);
                    if (latest.Latest is { } p)
                    {
                        Update(task, p);
                    }

                    if (finished == work)
                    {
                        break;
                    }
                }

                result = await work.ConfigureAwait(false);
                task.IsIndeterminate = false;
                task.MaxValue = Math.Max(1, result.TotalBytes);
                task.Value = task.MaxValue;
                task.Description = "Tamamlandı";
            }).ConfigureAwait(false);
        return result!;
    }

    private static void Update(ProgressTask task, DownloadProgress p)
    {
        if (p.TotalBytes is > 0 and var total)
        {
            task.IsIndeterminate = false;
            task.MaxValue = total;
            task.Value = Math.Min(p.PersistedBytes, total);
        }

        var eta = p.Eta is { } e ? SizeFormatter.Duration(e) : "?";
        task.Description = Markup.Escape(
            $"{SizeFormatter.Speed(p.BytesPerSecond)}  ETA {eta}  {p.ActiveConnections} bağ  {SizeFormatter.Bytes(p.PersistedBytes)}");
    }

    public void WriteSummary(DownloadResult result, bool hashVerified)
    {
        var rows = SummaryRows(result, hashVerified);
        if (quiet)
        {
            foreach (var w in result.Warnings)
            {
                plainError.WriteLine($"Uyarı: {w}");
            }

            plainOut.WriteLine(result.FilePath);
            return;
        }

        if (!live)
        {
            foreach (var (k, v) in rows)
            {
                plainOut.WriteLine($"{k}: {v}");
            }

            return;
        }

        var table = new Table().Border(TableBorder.Rounded).AddColumn("Özet").AddColumn("Değer");
        foreach (var (k, v) in rows)
        {
            table.AddRow(new Text(k), new Text(v));
        }

        console.Write(table);
    }

    public static List<(string Key, string Value)> SummaryRows(DownloadResult r, bool hashVerified)
    {
        var rows = new List<(string, string)>
        {
            ("Dosya", r.FilePath),
            ("Boyut", $"{SizeFormatter.Bytes(r.TotalBytes)} ({r.TotalBytes} bayt)"),
            ("Süre", SizeFormatter.Duration(r.Elapsed)),
            ("Ortalama hız", SizeFormatter.Speed(r.AverageBytesPerSecond)),
            ("Bağlantı", r.ConnectionsUsed.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("Steal", r.StealCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("Retry", r.RetryCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("Resume edildi", r.Resumed ? "evet" : "hayır"),
            ("Hash", r.Hash is null ? "-" : $"{r.HashAlgorithm}: {r.Hash}" + (hashVerified ? " (doğrulandı)" : string.Empty)),
        };
        if (r.RateLimitCount > 0)
        {
            rows.Add(("Hız sınırı (429)", $"{r.RateLimitCount} kez; bağlantı sınırı {r.ConcurrencyReductions} kez düşürüldü"));
        }

        if (r.Warnings.Count > 0)
        {
            rows.Add(("Uyarılar", string.Join(" | ", r.Warnings)));
        }

        return rows;
    }
}
