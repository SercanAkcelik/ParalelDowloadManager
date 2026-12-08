using System.Globalization;
using BoltFetch.Media.Tools;

namespace BoltFetch.Media.YtDlp;

public static class YtDlpLocator
{
    internal const string ExecutableName = "yt-dlp.exe";
    internal static string InstallDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BoltFetch", "tools", "yt-dlp");

    /// <summary>BoltFetch'in onaylı kurulumla yazdığı yt-dlp.exe yolu (kurulum klasörü); dosya var olmayabilir.</summary>
    public static string ManagedPath => Path.Combine(InstallDirectory, ExecutableName);

    public static string? Find(string? configured)
    {
        if (File.Exists(configured))
        {
            return Path.GetFullPath(configured);
        }

        var installed = Path.Combine(InstallDirectory, ExecutableName);
        if (File.Exists(installed))
        {
            return installed;
        }

        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (Path.IsPathFullyQualified(directory))
            {
                var candidate = Path.Combine(directory, ExecutableName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    public static async Task<string?> GetVersionAsync(
        string executablePath, IProcessRunner? runner = null, CancellationToken cancellationToken = default)
    {
        var result = await (runner ?? new ProcessRunner()).RunAsync(
            executablePath, ["--version"], null, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.FirstStdoutLine?.Trim() : null;
    }

    public static bool IsStale(string? version, DateOnly? today = null) =>
        DateOnly.TryParseExact(version, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var releaseDate) &&
        (today ?? DateOnly.FromDateTime(DateTime.Today)).DayNumber - releaseDate.DayNumber > 60;
}
