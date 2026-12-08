using System.Diagnostics;

namespace BoltFetch.Media.Tools;

public sealed record ProcessResult(int ExitCode, string? FirstStdoutLine = null);

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken cancellationToken);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(
        string exe, IReadOnlyList<string> args, Action<string>? stderrLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Süreç başlatılamadı.");
        var stdout = ReadStdoutAsync(process.StandardOutput, cancellationToken);
        var stderr = ReadStderrAsync(process.StandardError, stderrLine, cancellationToken);
        var exit = process.WaitForExitAsync(cancellationToken);
        try
        {
            var first = await Task.WhenAny(stdout, stderr, exit).ConfigureAwait(false);
            await first.ConfigureAwait(false);
            if (first != exit)
            {
                var other = first == stdout ? stderr : stdout;
                await await Task.WhenAny(other, exit).ConfigureAwait(false);
            }

            await Task.WhenAll(stdout, stderr, exit).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return new ProcessResult(process.ExitCode, await stdout.ConfigureAwait(false));
        }
        catch
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // The process exited just before cancellation or pipe failure.
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<string?> ReadStdoutAsync(StreamReader reader, CancellationToken token)
    {
        var first = await reader.ReadLineAsync(token).ConfigureAwait(false);
        var buffer = new char[4096];
        while (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) != 0)
        {
        }

        return first;
    }

    private static async Task ReadStderrAsync(StreamReader reader, Action<string>? report, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            report?.Invoke(line);
        }
    }
}
