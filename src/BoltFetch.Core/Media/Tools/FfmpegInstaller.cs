using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BoltFetch.Engine;
using BoltFetch.Models;

namespace BoltFetch.Media.Tools;

public sealed record ToolInstallInfo(string Name, Uri SourceUrl, long ApproxSizeBytes, string License);

public sealed record ToolInstallProgress(long BytesDownloaded, long? TotalBytes);

public interface IToolInstallConsent
{
    Task<bool> ConfirmAsync(ToolInstallInfo info, CancellationToken cancellationToken);
}

public interface IToolSource
{
    Uri ArchiveUri { get; }
    Uri ChecksumsUri { get; }
}

public sealed class FfmpegInstaller(IToolSource? source = null, string? installDirectory = null)
{
    private const long ApproxSizeBytes = 200 * 1024 * 1024;
    private const long MaxArchiveBytes = 512 * 1024 * 1024;
    private const int MaxChecksumsBytes = 256 * 1024;
    private readonly IToolSource _source = source ?? new BtbNSource();

    /// <returns>The path to the installed executable, or null if consent was declined.</returns>
    public async Task<string?> InstallAsync(
        IToolInstallConsent consent, IProgress<ToolInstallProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consent);
        cancellationToken.ThrowIfCancellationRequested();
        var archiveUri = _source.ArchiveUri;
        var checksumsUri = _source.ChecksumsUri;
        var info = new ToolInstallInfo("ffmpeg", archiveUri, ApproxSizeBytes, "GPL");
        if (!await consent.ConfirmAsync(info, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var request = new DownloadRequest { Uri = archiveUri };
        using var client = new HttpClient(ConnectionFactory.CreateHandler(request, handler => handler.AllowAutoRedirect = true));
        using var checksumData = new MemoryStream();
        await DownloadAsync(client, checksumsUri, checksumData, MaxChecksumsBytes, null, cancellationToken).ConfigureAwait(false);
        var assetName = Uri.UnescapeDataString(Path.GetFileName(archiveUri.AbsolutePath));
        var expected = ReadChecksum(Encoding.UTF8.GetString(checksumData.ToArray()), assetName);

        var directory = Path.GetFullPath(installDirectory ?? FfmpegLocator.InstallDirectory);
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, FfmpegLocator.ExecutableName);
        var prefix = Path.Combine(directory, $".ffmpeg-{Guid.NewGuid():N}");
        var staging = prefix + ".exe.tmp";
        await using var archiveFile = new FileStream(prefix + ".zip.tmp", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        try
        {
            await DownloadAsync(client, archiveUri, archiveFile, MaxArchiveBytes, progress, cancellationToken).ConfigureAwait(false);
            archiveFile.Position = 0;
            var actual = await SHA256.HashDataAsync(archiveFile, cancellationToken).ConfigureAwait(false);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            {
                throw new InvalidDataException("ffmpeg arşivinin SHA-256 özeti uyuşmuyor.");
            }

            archiveFile.Position = 0;
            using var archive = new ZipArchive(archiveFile, ZipArchiveMode.Read, leaveOpen: true);
            var executable = FindExecutable(archive);
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous))
            await using (var input = executable.Open())
            {
                await CopyAsync(input, output, executable.Length, executable.Length, null, cancellationToken).ConfigureAwait(false);
                if (output.Length != executable.Length)
                {
                    throw new InvalidDataException("ffmpeg arşivindeki dosya eksik.");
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

    private static byte[] ReadChecksum(string text, string assetName)
    {
        using var lines = new StringReader(text.TrimStart('\uFEFF'));
        byte[]? hash = null;
        while (lines.ReadLine() is { } line)
        {
            if (line.Length <= 64 || !char.IsWhiteSpace(line[64]) || line[64..].TrimStart().TrimStart('*') != assetName)
            {
                continue;
            }

            var bytes = new byte[32];
            if (hash is not null || Convert.FromHexString(line.AsSpan(0, 64), bytes, out _, out _) != System.Buffers.OperationStatus.Done)
            {
                throw new InvalidDataException("ffmpeg arşivinin checksum kaydı geçersiz.");
            }

            hash = bytes;
        }

        return hash ?? throw new InvalidDataException("Checksum dosyasında ffmpeg arşivinin kaydı bulunamadı.");
    }

    private static ZipArchiveEntry FindExecutable(ZipArchive archive)
    {
        ZipArchiveEntry? executable = null;
        foreach (var entry in archive.Entries)
        {
            var path = entry.FullName.Replace('\\', '/');
            var parts = path.TrimEnd('/').Split('/');
            if (parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') ||
                part.EndsWith(' ') || part.Contains(':') || part.Any(char.IsControl)))
            {
                throw new InvalidDataException("ffmpeg arşivinde güvenli olmayan dosya yolu var.");
            }

            if (!path.EndsWith('/') && parts.Length is 2 or 3 && parts[^2] == "bin" && parts[^1] == FfmpegLocator.ExecutableName)
            {
                if (executable is not null || entry.Length is <= 0 or > MaxArchiveBytes)
                {
                    throw new InvalidDataException("ffmpeg arşivindeki yürütülebilir dosya geçersiz.");
                }

                executable = entry;
            }
        }

        return executable ?? throw new InvalidDataException("Arşivde bin/ffmpeg.exe bulunamadı.");
    }

    private static async Task DownloadAsync(HttpClient client, Uri uri, Stream output, long limit,
        IProgress<ToolInstallProgress>? progress, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(15));
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        await CopyAsync(input, output, limit, response.Content.Headers.ContentLength, progress, deadline.Token).ConfigureAwait(false);
    }

    private static async Task CopyAsync(Stream input, Stream output, long limit, long? size,
        IProgress<ToolInstallProgress>? progress, CancellationToken token)
    {
        if (size > limit)
        {
            throw new InvalidDataException("ffmpeg kurulum dosyası boyut sınırını aşıyor.");
        }

        var buffer = new byte[64 * 1024];
        long count = 0;
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is var read && read != 0)
        {
            count += read;
            if (count > limit)
            {
                throw new InvalidDataException("ffmpeg kurulum dosyası boyut sınırını aşıyor.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            progress?.Report(new ToolInstallProgress(count, size));
        }
    }

    private sealed class BtbNSource : IToolSource
    {
        private const string Release = "https://github.com/BtbN/FFmpeg-Builds/releases/latest/download/";
        public Uri ArchiveUri { get; } = new(Release + "ffmpeg-master-latest-win64-gpl.zip");
        public Uri ChecksumsUri { get; } = new(Release + "checksums.sha256");
    }
}
