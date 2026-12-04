using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using BoltFetch.Engine;
using BoltFetch.Models;

namespace BoltFetch.Cli.Commands;

internal sealed record BenchRun(string Tool, bool Ok, string? Error, double Seconds, long Bytes, string? Sha256);

internal sealed record BenchToolSummary(
    string Tool, string Status, double? MedianSeconds, double? MedianMiBps, double? MinSeconds, double? MaxSeconds);

/// <summary>TASARIM §4: eşit N ile BoltFetch (süreç içi) / aria2c / curl karşılaştırması.</summary>
internal static class BenchmarkRunner
{
    public static readonly string[] KnownTools = ["boltfetch", "aria2c", "curl"];

    public static string[] Aria2cArgs(Uri url, int n, string dir, string fileName) =>
    [
        "-x", n.ToString(CultureInfo.InvariantCulture), "-s", n.ToString(CultureInfo.InvariantCulture), "-k1M",
        "--allow-overwrite=true", "--file-allocation=none", "--auto-file-renaming=false",
        "--console-log-level=error", "--summary-interval=0", "--quiet=true",
        "-d", dir, "-o", fileName, url.AbsoluteUri,
    ];

    public static string[] CurlArgs(Uri url, string filePath) =>
        ["-f", "-L", "-s", "-S", "-o", filePath, url.AbsoluteUri];

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return double.NaN;
        }

        var s = values.OrderBy(static v => v).ToArray();
        return s.Length % 2 == 1 ? s[s.Length / 2] : (s[(s.Length / 2) - 1] + s[s.Length / 2]) / 2;
    }

    /// <summary>PATH + PATHEXT ile çalıştırılabilir dosyayı arar; yoksa null.</summary>
    public static string? FindOnPath(string name, string? path, string? pathExt)
    {
        var exts = OperatingSystem.IsWindows()
            ? (pathExt ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [string.Empty];
        foreach (var dir in (path ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var ext in exts.Prepend(string.Empty))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim('"'), name + ext);
                    if (File.Exists(candidate) && (ext.Length > 0 || !OperatingSystem.IsWindows() || Path.HasExtension(name)))
                    {
                        return candidate;
                    }
                }
                catch (ArgumentException)
                {
                }
            }
        }

        return null;
    }

    public static async Task<List<BenchToolSummary>> RunAsync(
        Uri url, int n, int runs, IReadOnlyList<string> tools, HttpVersionPreference http, TextWriter log, CancellationToken ct, string? userAgent = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "BoltFetchBench", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var located = new Dictionary<string, string?>();
            foreach (var t in tools)
            {
                located[t] = t == "boltfetch"
                    ? "(süreç içi)"
                    : FindOnPath(t, Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable("PATHEXT"));
                if (located[t] is null)
                {
                    log.WriteLine($"{t}: PATH'te bulunamadı, atlanıyor.");
                }
            }

            var active = tools.Where(t => located[t] is not null).ToList();
            var measured = tools.ToDictionary(static t => t, static _ => new List<BenchRun>());
            var mismatch = new HashSet<string>();
            var rounds = runs + 1; // ilk tur ısınma, ölçüme dahil değil
            for (var round = 0; round < rounds; round++)
            {
                var order = active.OrderBy(static _ => Random.Shared.Next()).ToList();
                var results = new List<BenchRun>();
                var roundDir = Path.Combine(root, $"r{round}");
                foreach (var tool in order)
                {
                    ct.ThrowIfCancellationRequested();
                    var dir = Path.Combine(roundDir, tool);
                    Directory.CreateDirectory(dir);
                    log.WriteLine($"{(round == 0 ? "ısınma" : $"tur {round}/{runs}")}: {tool} ...");
                    var run = await RunToolAsync(tool, located[tool]!, url, n, dir, http, ct, userAgent).ConfigureAwait(false);
                    log.WriteLine(run.Ok
                        ? $"  {run.Seconds.ToString("0.00", CultureInfo.InvariantCulture)} sn"
                        : $"  hata: {run.Error}");
                    results.Add(run);
                }

                // boyut + SHA-256 tüm araçlar arasında aynı mı?
                var ok = results.Where(static r => r.Ok).ToList();
                if (ok.Select(static r => (r.Bytes, r.Sha256)).Distinct().Count() > 1)
                {
                    var groups = ok.GroupBy(static r => (r.Bytes, r.Sha256)).OrderByDescending(static g => g.Count()).ToList();
                    foreach (var r in groups.Skip(1).SelectMany(static g => g))
                    {
                        mismatch.Add(r.Tool);
                    }

                    log.WriteLine("  UYARI: araçların çıktıları (boyut/SHA-256) uyuşmuyor.");
                }

                if (round > 0)
                {
                    foreach (var r in results)
                    {
                        measured[r.Tool].Add(r);
                    }
                }

                TryDelete(roundDir);
            }

            var summaries = new List<BenchToolSummary>();
            foreach (var t in tools)
            {
                if (located[t] is null)
                {
                    summaries.Add(new BenchToolSummary(t, "bulunamadı", null, null, null, null));
                    continue;
                }

                var list = measured[t];
                var good = list.Where(static r => r.Ok).ToList();
                if (good.Count == 0)
                {
                    summaries.Add(new BenchToolSummary(t, "hata: " + (list.FirstOrDefault(static r => !r.Ok)?.Error ?? "sonuç yok"), null, null, null, null));
                    continue;
                }

                var secs = good.Select(static r => r.Seconds).ToList();
                var speeds = good.Select(static r => r.Bytes / 1048576d / Math.Max(r.Seconds, 1e-9)).ToList();
                var status = mismatch.Contains(t) ? "UYUŞMUYOR (boyut/SHA-256)" : "doğrulandı";
                if (good.Count < list.Count)
                {
                    status += $" ({list.Count - good.Count} tur hatalı)";
                }

                summaries.Add(new BenchToolSummary(t, status, Median(secs), Median(speeds), secs.Min(), secs.Max()));
            }

            return summaries;
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static async Task<BenchRun> RunToolAsync(
        string tool, string exe, Uri url, int n, string dir, HttpVersionPreference http, CancellationToken ct, string? userAgent = null)
    {
        const string fileName = "bench.bin";
        var file = Path.Combine(dir, fileName);
        var sw = Stopwatch.StartNew();
        try
        {
            switch (tool)
            {
                case "boltfetch":
                    var engine = new DownloadEngine();
                    await engine.DownloadAsync(
                        new DownloadRequest
                        {
                            Uri = url,
                            Connections = n,
                            OutputPath = file,
                            OverwriteExisting = true,
                            ResumeMode = ResumeMode.Never,
                            HttpVersion = http,
                            UserAgent = userAgent,
                        },
                        progress: null,
                        ct).ConfigureAwait(false);
                    break;
                case "aria2c":
                    await RunProcessAsync(exe, Aria2cArgs(url, n, dir, fileName), ct).ConfigureAwait(false);
                    break;
                case "curl":
                    await RunProcessAsync(exe, CurlArgs(url, file), ct).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException($"Bilinmeyen araç: {tool}");
            }

            sw.Stop();
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return new BenchRun(tool, false, "çıktı dosyası oluşmadı", 0, 0, null);
            }

            await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
            var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
            return new BenchRun(tool, true, null, sw.Elapsed.TotalSeconds, info.Length, sha);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Win32Exception ex)
        {
            return new BenchRun(tool, false, "başlatılamadı: " + ex.Message, 0, 0, null);
        }
        catch (Exception ex)
        {
            return new BenchRun(tool, false, ex.Message, 0, 0, null);
        }
    }

    private static async Task RunProcessAsync(string exe, string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        var stderr = new System.Text.StringBuilder();
        process.OutputDataReceived += static (_, _) => { };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null && stderr.Length < 2000)
            {
                stderr.AppendLine(e.Data);
            }
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw;
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"çıkış kodu {process.ExitCode}: {stderr.ToString().Trim()}");
        }
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
