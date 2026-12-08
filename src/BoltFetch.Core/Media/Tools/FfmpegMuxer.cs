using System.ComponentModel;
using System.Text.RegularExpressions;
using BoltFetch.Media.Dash;

namespace BoltFetch.Media.Tools;

public sealed partial class FfmpegMuxer(string executablePath, IProcessRunner? runner = null)
{
    private readonly IProcessRunner _runner = runner ?? new ProcessRunner();

    public Task MuxAsync(string videoPath, string? audioPath, string outputPath, CancellationToken cancellationToken = default) =>
        MuxAsync(videoPath, audioPath, outputPath, null, cancellationToken);

    /// <param name="stagingPath">ffmpeg'in yazdığı geçici dosya; verilmezse <see cref="StagingPathFor"/>. Kuyruk, öğeye ait parça dizininin içini verir.</param>
    internal async Task MuxAsync(string videoPath, string? audioPath, string outputPath,
        Action<string>? prepareOutput, CancellationToken cancellationToken, string? stagingPath = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var video = Path.GetFullPath(videoPath);
        var audio = audioPath is null ? null : Path.GetFullPath(audioPath);
        var output = Path.GetFullPath(outputPath);
        var staging = stagingPath is null ? StagingPathFor(output) : Path.GetFullPath(stagingPath);
        var args = new List<string> { "-hide_banner", "-nostdin", "-y", "-i", video };
        if (audio is not null)
        {
            args.AddRange(["-i", audio]);
        }

        args.AddRange(["-map", "0:v:0"]);
        if (audio is not null)
        {
            args.AddRange(["-map", "1:a:0"]);
        }

        args.AddRange(["-c", "copy", "-movflags", "+faststart", staging]);
        var tail = new Queue<string>(20);
        File.Delete(staging); // yarıda kalmış önceki birleştirmeden artık (hedef kilidi çağıranda)
        using (new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
        }

        var published = false;
        try
        {
            ProcessResult result;
            try
            {
                result = await _runner.RunAsync(executablePath, args, Capture, cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception)
            {
                throw Failed("ffmpeg başlatılamadı.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (result.ExitCode != 0)
            {
                var details = tail.Count == 0 ? string.Empty : Environment.NewLine + string.Join(Environment.NewLine, tail);
                throw Failed($"ffmpeg çıkış kodu: {result.ExitCode}.{details}");
            }

            if (!File.Exists(staging) || new FileInfo(staging).Length == 0)
            {
                throw Failed("ffmpeg çıktı dosyası üretmedi.");
            }

            prepareOutput?.Invoke(staging);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, output, overwrite: false);
            published = true;
        }
        finally
        {
            if (!published)
            {
                File.Delete(staging);
            }
        }

        void Capture(string line)
        {
            if (tail.Count == 20)
            {
                tail.Dequeue();
            }

            line = RedactPath(RedactPath(RedactPath(line, video), audio), staging);
            line = UrlPattern().Replace(line, "[URL]");
            tail.Enqueue(line[..Math.Min(line.Length, 2048)]);
        }
    }

    /// <summary>ffmpeg'in yazdığı geçici dosya (başarıda hedefe taşınır): <c>ad.part.mp4</c>.</summary>
    internal static string StagingPathFor(string output) => output.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
        ? Path.ChangeExtension(output, ".part.mp4") : output + ".part.mp4";

    private static string RedactPath(string line, string? path) => path is null ? line : line
        .Replace(path, "[dosya]", StringComparison.OrdinalIgnoreCase)
        .Replace(path.Replace('\\', '/'), "[dosya]", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"[a-zA-Z][a-zA-Z0-9+.-]*://[^\s'""<>]+", RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    private static DashException Failed(string message) => new(DashErrorCode.MediaMuxFailed, message);
}
