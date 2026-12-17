using System.Globalization;
using BoltFetch.BenchServer;

internal static class BenchServerMain
{
    private static async Task<int> Main(string[] args)
    {
        var port = 18080;
        int? adminPort = null;
        string? scenariosPath = null;
        var exitOnStdinClose = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--port" when i + 1 < args.Length:
                    port = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--admin-port" when i + 1 < args.Length:
                    adminPort = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    break;
                case "--scenarios" when i + 1 < args.Length:
                    scenariosPath = args[++i];
                    break;
                case "--exit-on-stdin-close":
                    exitOnStdinClose = true;
                    break;
                default:
                    Console.Error.WriteLine("Kullanım: BenchServer [--port 18080] [--admin-port N] [--scenarios yol] [--exit-on-stdin-close]");
                    return 2;
            }
        }

        scenariosPath ??= FindScenarios();
        if (scenariosPath is null || !File.Exists(scenariosPath))
        {
            Console.Error.WriteLine("scenarios.json bulunamadı; --scenarios ile verin.");
            return 2;
        }

        var scenarios = ScenarioConfig.Load(scenariosPath);
        await using var host = await BenchHost.StartAsync(new BenchOptions
        {
            Scenarios = scenarios,
            BasePort = port,
            AdminPort = adminPort ?? port - 1,
        });

        Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"icerik: tek is parcacigi {host.SingleThreadFillMBps:F0} MB/s, bellege hazirlama {host.ContentPrepareSeconds:F1} sn; yonetim portu {host.AdminPort}"));
        foreach (var (name, p) in host.ScenarioPorts)
        {
            Console.Error.WriteLine($"  {name} -> 127.0.0.1:{p}");
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };
        if (exitOnStdinClose)
        {
            _ = Task.Run(async () =>
            {
                while (await Console.In.ReadLineAsync() is not null)
                {
                }

                cts.Cancel();
            });
        }

        Console.Out.WriteLine("READY");
        Console.Out.Flush();
        try
        {
            await Task.Delay(Timeout.Infinite, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }

        return 0;

    }

    static string? FindScenarios()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "tools", "bench", "scenarios.json");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
