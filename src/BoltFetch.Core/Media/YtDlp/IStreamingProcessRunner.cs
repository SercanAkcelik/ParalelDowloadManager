using BoltFetch.Media.Tools;

namespace BoltFetch.Media.YtDlp;

public interface IStreamingProcessRunner
{
    Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> args,
        Action<string> stdoutLine, Action<string> stderrLine, CancellationToken cancellationToken);
}
