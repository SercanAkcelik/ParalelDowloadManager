using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BoltFetch.Engine;
using BoltFetch.Media.Tools;
using BoltFetch.Models;

namespace BoltFetch.Media.YtDlp;

public sealed class YtDlpInstaller(IToolSource? source = null, string? installDirectory = null)
{
    private const long ApproxSizeBytes = 20 * 1024 * 1024;
    private const long MaxExecutableBytes = 128 * 1024 * 1024;
    private const int MaxChecksumsBytes = 256 * 1024;
    private readonly IToolSource _source = source ?? new GitHubSource();

    /// <returns>The path to the executable, or null if consent was declined.</returns>
    public async Task<string?> InstallAsync(
        IToolInstallConsent consent, IProgress<ToolInstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consent);
        cancellationToken.ThrowIfCancellationRequested();
        var executableUri = _source.ArchiveUri;
        var info = new ToolInstallInfo("yt-dlp", executableUri, ApproxSizeBytes, "Unlicense");
        if (!await consent.ConfirmAsync(info, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var client = new HttpClient(ConnectionFactory.CreateHandler(
            new DownloadRequest { Uri = executableUri }, handler => handler.AllowAutoRedirect = true));
        using var checksums = new MemoryStream();
        await DownloadAsync(client, _source.ChecksumsUri, checksums, MaxChecksumsBytes, null, cancellationToken).ConfigureAwait(false);
        var expected = ReadChecksum(Encoding.UTF8.GetString(checksums.ToArray()));

        var directory = Path.GetFullPath(installDirectory ?? YtDlpLocator.InstallDirectory);
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, YtDlpLocator.ExecutableName);
        var staging = Path.Combine(directory, $".yt-dlp-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.None, 64 * 1024, FileOptions.Asynchronous))
            {
                await DownloadAsync(client, executableUri, file, MaxExecutableBytes, progress, cancellationToken).ConfigureAwait(false);
                file.Position = 0;
                var actual = await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false);
                if (file.Length == 0 || !CryptographicOperations.FixedTimeEquals(expected, actual))
                {
                    throw new InvalidDataException("yt-dlp dosyasının SHA-256 özeti uyuşmuyor veya dosya boş.");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, destination, overwrite: true);
            return destination;
        }
        finally
        {
            File.Delete(staging);
        }
    }

    public Task<string?> UpdateAsync(
        IToolInstallConsent consent, IProgress<ToolInstallProgress>? progress = null, CancellationToken cancellationToken = default) =>
        InstallAsync(consent, progress, cancellationToken);

    private static byte[] ReadChecksum(string text)
    {
        using var lines = new StringReader(text.TrimStart('\uFEFF'));
        byte[]? hash = null;
        while (lines.ReadLine() is { } line)
        {
            if (line.Length <= 64 || !char.IsWhiteSpace(line[64]) ||
                line[64..].TrimStart().TrimStart('*') != YtDlpLocator.ExecutableName)
            {
                continue;
            }

            var bytes = new byte[32];
            if (hash is not null || Convert.FromHexString(line.AsSpan(0, 64), bytes, out _, out _) != System.Buffers.OperationStatus.Done)
            {
                throw new InvalidDataException("yt-dlp dosyasının checksum kaydı geçersiz.");
            }

            hash = bytes;
        }

        return hash ?? throw new InvalidDataException("Checksum dosyasında yt-dlp.exe kaydı bulunamadı.");
    }

    private static async Task DownloadAsync(HttpClient client, Uri uri, Stream output, long limit,
        IProgress<ToolInstallProgress>? progress, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var size = response.Content.Headers.ContentLength;
        if (size > limit)
        {
            throw new InvalidDataException("yt-dlp kurulum dosyası boyut sınırını aşıyor.");
        }

        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[64 * 1024];
        long count = 0;
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is var read && read != 0)
        {
            count += read;
            if (count > limit)
            {
                throw new InvalidDataException("yt-dlp kurulum dosyası boyut sınırını aşıyor.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            progress?.Report(new ToolInstallProgress(count, size));
        }
    }

    private sealed class GitHubSource : IToolSource
    {
        private const string Release = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
        public Uri ArchiveUri { get; } = new(Release + YtDlpLocator.ExecutableName);
        public Uri ChecksumsUri { get; } = new(Release + "SHA2-256SUMS");
    }
}
