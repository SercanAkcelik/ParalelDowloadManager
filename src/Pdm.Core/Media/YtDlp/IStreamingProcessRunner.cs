using Pdm.Media.Tools;

namespace Pdm.Media.YtDlp;

public interface IStreamingProcessRunner
{
    Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args,
        Action<string> stdoutLine, Action<string> stderrLine, CancellationToken cancellationToken);
}
