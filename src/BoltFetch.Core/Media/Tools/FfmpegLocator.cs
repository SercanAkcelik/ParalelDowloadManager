namespace BoltFetch.Media.Tools;

public static class FfmpegLocator
{
    internal const string ExecutableName = "ffmpeg.exe";
    internal static string InstallDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoltFetch", "tools", "ffmpeg");

    public static string? Find(string? configuredPath)
    {
        if (ExistingExecutable(configuredPath) is { } configured)
        {
            return configured;
        }

        if (ExistingExecutable(Path.Combine(InstallDirectory, ExecutableName)) is { } installed)
        {
            return installed;
        }

        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (Path.IsPathFullyQualified(directory) && ExistingExecutable(Path.Combine(directory, ExecutableName)) is { } onPath)
            {
                return onPath;
            }
        }

        return null;
    }

    public static async Task<string?> ReadVersionAsync(
        string executablePath, IProcessRunner runner, CancellationToken cancellationToken = default)
    {
        var result = await runner.RunAsync(executablePath, ["-version"], null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.FirstStdoutLine : null;
    }

    private static string? ExistingExecutable(string? path) => path is not null &&
        string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase) && File.Exists(path)
            ? Path.GetFullPath(path) : null;
}
