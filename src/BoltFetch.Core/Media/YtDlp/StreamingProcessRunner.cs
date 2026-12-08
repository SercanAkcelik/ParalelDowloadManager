using System.Diagnostics;
using System.Text;
using BoltFetch.Media.Tools;

namespace BoltFetch.Media.YtDlp;

internal sealed class StreamingProcessRunner : IStreamingProcessRunner
{
    public async Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args,
        Action<string> stdoutLine, Action<string> stderrLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("yt-dlp başlatılamadı.");
        var pending = new List<Task>
        {
            ReadLinesAsync(process.StandardOutput, stdoutLine, YtDlpClient.MaxInfoBytes, cancellationToken),
            ReadLinesAsync(process.StandardError, stderrLine, 64 * 1024, cancellationToken),
            process.WaitForExitAsync(cancellationToken),
        };
        try
        {
            while (pending.Count > 0)
            {
                var completed = await Task.WhenAny(pending).ConfigureAwait(false);
                pending.Remove(completed);
                await completed.ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new ProcessResult(process.ExitCode);
        }
        catch
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // The process already exited.
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string> report, int maxLength, CancellationToken token)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        while (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) is var read && read > 0)
        {
            var start = 0;
            while (start < read)
            {
                var end = Array.IndexOf(buffer, '\n', start, read - start);
                var length = (end < 0 ? read : end) - start;
                if (line.Length + length > maxLength)
                {
                    throw new YtDlpException(YtDlpErrorCode.Failed, "yt-dlp çıktı satırı boyut sınırını aşıyor.");
                }

                line.Append(buffer, start, length);
                if (end < 0)
                {
                    break;
                }

                report(line.ToString().TrimEnd('\r'));
                line.Clear();
                start = end + 1;
            }
        }

        if (line.Length > 0)
        {
            report(line.ToString().TrimEnd('\r'));
        }
    }
}
