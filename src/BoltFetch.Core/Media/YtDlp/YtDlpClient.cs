using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BoltFetch.Media.YtDlp;

public sealed partial class YtDlpClient(string executablePath, IStreamingProcessRunner? runner = null)
{
    public const string BestFormatSelector = "bv*+ba/b";
    internal const int MaxInfoBytes = 32 * 1024 * 1024;
    private const string ProgressPrefix = "BF ";
    private const string ProgressTemplate =
        "download:BF %(progress.downloaded_bytes)s %(progress.total_bytes)s %(progress.total_bytes_estimate)s %(progress.speed)s";
    private readonly IStreamingProcessRunner _runner = runner ?? new StreamingProcessRunner();

    public async Task<YtDlpVideoInfo> GetInfoAsync(Uri url, YtDlpOptions options, CancellationToken cancellationToken = default)
    {
        var args = new List<string> { "-J", "--no-playlist", "--no-warnings", "--ignore-config" };
        AddFfmpeg(args, options);
        AddUrl(args, url);
        var json = new StringBuilder();
        long bytes = 0;
        await RunAsync(args, line =>
        {
            bytes += Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes > MaxInfoBytes)
            {
                throw new YtDlpException(YtDlpErrorCode.Failed, "yt-dlp JSON çıktısı boyut sınırını aşıyor.");
            }

            json.Append(line).Append('\n');
        }, cancellationToken).ConfigureAwait(false);

        YtDlpVideoInfo info;
        try
        {
            info = JsonSerializer.Deserialize(json.ToString(), YtDlpJsonContext.Default.YtDlpVideoInfo)
                ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new YtDlpException(YtDlpErrorCode.Failed, "yt-dlp video bilgisi okunamadı.");
        }

        if (info.IsLive == true)
        {
            throw new YtDlpException(YtDlpErrorCode.LiveNotSupported, "Canlı yayın indirme desteklenmiyor.");
        }

        return info;
    }

    /// <summary>Biçim seçicisi güvenli mi: boş değil, en çok 512 karakter, denetim karakteri yok, <c>-</c> ile başlamıyor.</summary>
    public static bool IsValidFormatSelector(string? selector) =>
        !string.IsNullOrWhiteSpace(selector) && selector.Length <= 512 && selector[0] != '-' && !selector.Any(char.IsControl);

    /// <summary>
    /// Seçici ayrı biçimleri birleştirmeyi (<c>+</c>) isteyebilir mi: ffmpeg gerekir. Kuyruk ve Ekle penceresi aynı (kasıtlı muhafazakâr) kuralı kullanır;
    /// yt-dlp çoğu videoda ses ve görüntüyü ayrı sunduğundan "yükseklik sınırlı" seçiciler de birleştirme ister.
    /// </summary>
    public static bool SelectorNeedsFfmpeg(string? selector) => selector?.Contains('+', StringComparison.Ordinal) == true;

    public static IReadOnlyList<YtDlpChoice> BuildChoices(YtDlpVideoInfo info)
    {
        var formats = (info.Formats ?? []).Where(format => format is not null).ToArray();
        var video = formats.Where(format => HasCodec(format.Vcodec)).ToArray();
        var hasAudioOnly = formats.Any(format => !HasCodec(format.Vcodec) && HasCodec(format.Acodec));
        var choices = new List<YtDlpChoice>();
        if (video.Length > 0)
        {
            choices.Add(new("En iyi (video+ses)", BestFormatSelector, NeedsMerge(video[^1])));
            foreach (var height in video.Select(format => format.Height).OfType<int>().Where(height => height > 0).Distinct().OrderDescending())
            {
                var limit = height.ToString(CultureInfo.InvariantCulture);
                var best = video.Last(format => format.Height <= height);
                choices.Add(new($"{limit}p", $"bv*[height<={limit}]+ba/b[height<={limit}]", NeedsMerge(best)));
            }
        }

        if (hasAudioOnly)
        {
            choices.Add(new("Yalnız ses (m4a)", "ba[ext=m4a]/ba", false));
        }

        return choices;

        // yt-dlp returns formats in ascending preference order. bv* can already contain audio.
        bool NeedsMerge(YtDlpFormat format) => hasAudioOnly && !HasCodec(format.Acodec);
    }

    public async Task<string> DownloadAsync(Uri url, string formatSelector, string outputPathWithoutExt,
        YtDlpOptions options, IProgress<YtDlpProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formatSelector);
        if (!IsValidFormatSelector(formatSelector))
        {
            throw new ArgumentException("Geçersiz biçim seçicisi.", nameof(formatSelector));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(outputPathWithoutExt);
        var outputTemplate = Path.GetFullPath(outputPathWithoutExt).Replace("%", "%%", StringComparison.Ordinal) + ".%(ext)s";
        var args = new List<string>
        {
            "--no-playlist", "--ignore-config", "--newline", "--no-colors", "--progress", "--no-simulate",
            "--progress-template", ProgressTemplate, "--print", "after_move:filepath",
            "-f", formatSelector, "-o", outputTemplate,
        };
        AddFfmpeg(args, options);
        if (options.MergeToMp4)
        {
            args.AddRange(["--merge-output-format", "mp4"]);
        }

        if (options.LimitRateBytesPerSecond is > 0 and var limit)
        {
            args.AddRange(["--limit-rate", limit.ToString(CultureInfo.InvariantCulture)]);
        }

        AddUrl(args, url);
        string? outputPath = null;

        // İlerleme satırı mı (true: tüketildi). --print sessiz kipi (--quiet) ima ettiğinden yt-dlp ekran çıktısını (ilerleme şablonu dahil)
        // stderr'e yazabilir; --print çıktısı (son dosya yolu) stdout'ta kalır. İki akış da ilerleme için dinlenir.
        bool TryReportProgress(string line)
        {
            if (!line.StartsWith(ProgressPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 5)
            {
                progress?.Report(new YtDlpProgress(ParseBytes(fields[1]), ParseBytes(fields[2]), ParseBytes(fields[3]),
                    double.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) &&
                    double.IsFinite(speed) && speed >= 0 ? speed : null));
            }

            return true;
        }

        await RunAsync(args, line =>
        {
            if (!TryReportProgress(line) && Path.IsPathFullyQualified(line))
            {
                outputPath = line;
            }
        }, cancellationToken, TryReportProgress).ConfigureAwait(false);

        return outputPath ?? throw new YtDlpException(YtDlpErrorCode.Failed, "yt-dlp çıktı dosyasının yolunu bildirmedi.");
    }

    private async Task RunAsync(List<string> args, Action<string> stdout, CancellationToken cancellationToken,
        Func<string, bool>? consumeStderr = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stderr = new Queue<string>(20);
        int exitCode;
        try
        {
            var result = await _runner.RunAsync(executablePath, args, stdout, line =>
            {
                if (consumeStderr?.Invoke(line) == true)
                {
                    return; // ilerleme satırı hata penceresine girmez
                }

                if (stderr.Count == 20)
                {
                    stderr.Dequeue();
                }

                stderr.Enqueue(line[^Math.Min(line.Length, 4096)..]);
            }, cancellationToken).ConfigureAwait(false);
            exitCode = result.ExitCode;
        }
        catch (Win32Exception)
        {
            throw new YtDlpException(YtDlpErrorCode.Failed, "yt-dlp başlatılamadı.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (exitCode != 0)
        {
            throw ClassifyError(string.Join('\n', stderr));
        }
    }

    private static void AddUrl(List<string> args, Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Yalnız HTTP ve HTTPS adresleri desteklenir.", nameof(url));
        }

        args.AddRange(["--", url.AbsoluteUri]);
    }

    private static void AddFfmpeg(List<string> args, YtDlpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.IsNullOrWhiteSpace(options.FfmpegPath))
        {
            args.AddRange(["--ffmpeg-location", options.FfmpegPath]);
        }
    }

    private static bool HasCodec(string? codec) =>
        !string.IsNullOrEmpty(codec) && !codec.Equals("none", StringComparison.OrdinalIgnoreCase);

    private static long? ParseBytes(string field) =>
        decimal.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out var bytes) &&
        bytes is >= 0 and <= long.MaxValue ? (long)bytes : null;

    private static YtDlpException ClassifyError(string stderr)
    {
        if (stderr.Contains("HTTP Error 429", StringComparison.OrdinalIgnoreCase))
        {
            return new(YtDlpErrorCode.RateLimited, "Sunucu istek sınırı uyguluyor.");
        }

        if (DrmPattern().IsMatch(stderr))
        {
            return new(YtDlpErrorCode.DrmProtected, "DRM korumalı içerik desteklenmiyor.");
        }

        if (stderr.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase) || AgePattern().IsMatch(stderr))
        {
            return new(YtDlpErrorCode.SignInRequired, "Bu video oturum açmayı gerektiriyor.");
        }

        if (stderr.Contains("Private video", StringComparison.OrdinalIgnoreCase) ||
            stderr.Contains("unavailable", StringComparison.OrdinalIgnoreCase))
        {
            return new(YtDlpErrorCode.Unavailable, "Video kullanılamıyor.");
        }

        return new(YtDlpErrorCode.Failed, "yt-dlp işlemi başarısız oldu.");
    }

    [GeneratedRegex(@"\bage\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AgePattern();

    [GeneratedRegex(@"\bDRM\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DrmPattern();
}
