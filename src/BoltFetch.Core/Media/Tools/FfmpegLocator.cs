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

    /// <summary>
    /// Ayardaki elle seçilmiş exe, <c>-version</c> ilk satırı "ffmpeg version" ile başlıyorsa kullanılır (runner üzerinden; yalnız kullanıcının seçtiği
    /// dosya çalıştırılır). Aksi halde yok sayılıp kurulum klasörü ve PATH aranır.
    /// </summary>
    public static async Task<string?> FindVerifiedAsync(
        string? configuredPath, IProcessRunner runner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        if (ExistingExecutable(configuredPath) is { } configured)
        {
            try
            {
                var version = await ReadVersionAsync(configured, runner, cancellationToken).ConfigureAwait(false);
                if (version is not null && version.StartsWith("ffmpeg version", StringComparison.Ordinal))
                {
                    return configured;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                // çalıştırılamayan dosya: yok sayılır
            }
        }

        return Find(null);
    }

    private static string? ExistingExecutable(string? path) => path is not null && Path.IsPathFullyQualified(path) &&
        string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase) && File.Exists(path)
            ? Path.GetFullPath(path) : null;
}
