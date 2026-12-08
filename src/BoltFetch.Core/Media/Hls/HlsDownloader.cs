using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Storage;

namespace BoltFetch.Media.Hls;

public sealed class HlsDownloader
{
    public static string SuggestExtension(HlsMediaPlaylist mediaPlaylist) =>
        mediaPlaylist.Segments.Any(segment => segment.Map is not null) ? ".mp4" : ".ts";

    public async Task<IReadOnlyList<HlsVariantInfo>> ListVariantsAsync(
        HlsDownloadRequest request, CancellationToken cancellationToken = default)
    {
        Validate(request);
        using var session = new HlsHttpSession(request);
        var playlist = await session.ReadPlaylistAsync(request.PlaylistUri, cancellationToken).ConfigureAwait(false);
        return HlsVariantSelector.ListVariants(playlist);
    }

    public async Task<HlsDownloadResult> DownloadAsync(
        HlsDownloadRequest request, IProgress<HlsProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        Validate(request);
        using var session = new HlsHttpSession(request);
        var playlist = await session.ReadPlaylistAsync(request.PlaylistUri, cancellationToken).ConfigureAwait(false);
        Uri? variantUri = null;
        if (playlist is HlsMasterPlaylist master)
        {
            variantUri = HlsVariantSelector.Select(master, request.MaxHeight).Uri;
            playlist = await session.ReadPlaylistAsync(variantUri, cancellationToken).ConfigureAwait(false);
        }

        if (playlist is not HlsMediaPlaylist media)
        {
            throw HlsPlaylistParser.Malformed("Seçilen varyant bir HLS medya listesi olmalı.");
        }

        var map = media.Segments[0].Map;
        if (media.Segments.Any(segment => segment.Map != map))
        {
            throw new HlsException(HlsErrorCode.UnsupportedMapChange, "İndirme sırasında EXT-X-MAP değişimi desteklenmiyor.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var output = ResolveOutput(request, media);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var targetLock = ResumeJournal.Acquire(output);
        if (Path.Exists(output))
        {
            throw new IOException($"Hedef dosya zaten var: {output}");
        }

        var partPath = ResumeJournal.PartPathFor(output);
        if (Path.Exists(partPath))
        {
            throw new IOException($"Hedef için bir .part dosyası zaten var: {partPath}");
        }

        await using var keys = new KeyCache(session, cancellationToken);
        var checkpoint = new HlsCheckpoint(output, request.PlaylistUri, variantUri, media);
        await DownloadSegmentsAsync(request, media, session, keys, checkpoint, progress, cancellationToken).ConfigureAwait(false);

        if (map is not null)
        {
            await DownloadResourceAsync(session, keys, map.Uri, map.ByteRange, map.Key, 0, checkpoint.InitPath, cancellationToken)
                .ConfigureAwait(false);
        }

        var warnings = new List<string>();
        var length = await AssembleAsync(output, partPath, checkpoint, media.Segments.Count, map is not null,
            request.PlaylistUri, warnings, cancellationToken).ConfigureAwait(false);
        try
        {
            checkpoint.Remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"HLS geçici dosyaları temizlenemedi: {ex.Message}");
        }

        return new HlsDownloadResult(output, variantUri, media.Segments.Count, length) { Warnings = warnings.AsReadOnly() };
    }

    private static async Task DownloadSegmentsAsync(
        HlsDownloadRequest request, HlsMediaPlaylist media, HlsHttpSession session, KeyCache keys,
        HlsCheckpoint checkpoint, IProgress<HlsProgress>? progress, CancellationToken token)
    {
        var completed = checkpoint.State.Completed;
        var count = media.Segments.Count;
        var pending = Enumerable.Range(0, count).Where(index => !completed.ContainsKey(index)).ToArray();
        var gate = new Lock();
        var resumedBytes = completed.Values.Sum();
        var totalBytes = resumedBytes;
        var watch = Stopwatch.StartNew();

        void Report()
        {
            var done = completed.Count;
            var projected = done == 0 ? 0 : (decimal)totalBytes * count / done;
            var estimate = done == 0 ? (long?)null : (long)Math.Min(long.MaxValue, projected);
            var speed = (totalBytes - resumedBytes) / Math.Max(watch.Elapsed.TotalSeconds, 0.001);
            progress?.Report(new HlsProgress(done, count, totalBytes, estimate, speed));
        }

        try
        {
            Report();
            await Parallel.ForEachAsync(pending, new ParallelOptions
            {
                MaxDegreeOfParallelism = request.Connections,
                CancellationToken = token,
            }, async (index, ct) =>
            {
                var segment = media.Segments[index];
                var length = await DownloadResourceAsync(session, keys, segment.Uri, segment.ByteRange,
                    segment.Key, segment.Sequence, checkpoint.SegmentPath(index), ct).ConfigureAwait(false);
                lock (gate)
                {
                    completed.Add(index, length);
                    totalBytes = checked(totalBytes + length);
                    checkpoint.SavePeriodically();
                    Report();
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            // Paralel işçiler durduktan sonra, iptal edilmiş olsa bile son tamamlanan parçaları kaydet.
            checkpoint.Save();
        }
    }

    private static async Task<long> DownloadResourceAsync(
        HlsHttpSession session, KeyCache keys, Uri uri, HlsByteRange? range, HlsKey? key,
        ulong sequence, string path, CancellationToken token)
    {
        var keyBytes = key is null ? null : await keys.GetAsync(key.Uri, token).ConfigureAwait(false);
        var iv = key is null ? null : GetIv(key, sequence);
        var temp = path + ".tmp";
        return await HlsHttpSession.RetryAsync(async ct =>
        {
            File.Delete(temp);
            try
            {
                long length;
                await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    if (keyBytes is null)
                    {
                        await session.DownloadAsync(uri, range, file, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        await DownloadEncryptedAsync(session, uri, range, file, keyBytes, iv!, ct).ConfigureAwait(false);
                    }

                    length = file.Length;
                }

                ct.ThrowIfCancellationRequested();
                File.Move(temp, path, overwrite: true);
                return length;
            }
            finally
            {
                File.Delete(temp);
            }
        }, token).ConfigureAwait(false);
    }

    private static byte[] GetIv(HlsKey key, ulong sequence)
    {
        if (key.IvHex is { } hex)
        {
            return Convert.FromHexString(hex);
        }

        var iv = new byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(iv.AsSpan(8), sequence);
        return iv;
    }

    private static async Task DownloadEncryptedAsync(
        HlsHttpSession session, Uri uri, HlsByteRange? range, Stream file, byte[] key, byte[] iv, CancellationToken token)
    {
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var transform = aes.CreateDecryptor(key, iv);
        var crypto = new CryptoStream(file, transform, CryptoStreamMode.Write, leaveOpen: true);
        try
        {
            await session.DownloadAsync(uri, range, crypto, token).ConfigureAwait(false);
            await crypto.FlushFinalBlockAsync(token).ConfigureAwait(false);
        }
        catch (CryptographicException ex)
        {
            throw new HlsException(HlsErrorCode.InvalidEncryption, "AES-128 segmenti çözülemedi.", ex);
        }
        finally
        {
            try
            {
                await crypto.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is CryptographicException or IOException)
            {
                // Yarım aktarımda kapanış son bloğu doğrulamayı dener. Asıl hatayı koru.
            }
        }
    }

    private static async Task<long> AssembleAsync(
        string output, string partPath, HlsCheckpoint checkpoint, int segmentCount, bool hasMap,
        Uri source, List<string> warnings, CancellationToken token)
    {
        var stagingPath = checkpoint.AssemblyPath;
        File.Delete(stagingPath);
        var file = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var movedToPart = false;
        try
        {
            long length;
            await using (file.ConfigureAwait(false))
            {
                if (hasMap)
                {
                    await AppendAsync(checkpoint.InitPath).ConfigureAwait(false);
                }

                for (var i = 0; i < segmentCount; i++)
                {
                    await AppendAsync(checkpoint.SegmentPath(i)).ConfigureAwait(false);
                }

                length = file.Length;
                await file.FlushAsync(token).ConfigureAwait(false);
            }

            if (MarkOfTheWeb.TryWrite(stagingPath, source) is { } warning)
            {
                warnings.Add(warning);
            }

            token.ThrowIfCancellationRequested();
            File.Move(stagingPath, partPath, overwrite: false);
            movedToPart = true;
            File.Move(partPath, output, overwrite: false);
            return length;
        }
        catch
        {
            File.Delete(movedToPart ? partPath : stagingPath);
            throw;
        }

        async Task AppendAsync(string path)
        {
            await using var part = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await part.CopyToAsync(file, token).ConfigureAwait(false);
        }
    }

    private static string ResolveOutput(HlsDownloadRequest request, HlsMediaPlaylist media)
    {
        if (!string.IsNullOrEmpty(request.OutputPath))
        {
            return Path.GetFullPath(request.OutputPath);
        }

        var name = FilenameSanitizer.Resolve(null, request.PlaylistUri);
        var extension = SuggestExtension(media);
        var stem = name.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
        var maxStemLength = 255 - extension.Length - ".part.lock".Length;
        return Path.GetFullPath(FilenameSanitizer.Sanitize(stem[..Math.Min(stem.Length, maxStemLength)]) + extension);
    }

    private static void Validate(HlsDownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.PlaylistUri);
        if (!HlsPlaylistParser.IsHttpUri(request.PlaylistUri))
        {
            throw new ArgumentException("Liste adresi HTTP veya HTTPS olmalı.", nameof(request));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(request.Connections, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(request.Connections, 16);
        if (request.MaxHeight is <= 0 || request.MaxBytesPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Yükseklik ve hız sınırı pozitif olmalı.");
        }
    }

    private sealed class KeyCache(HlsHttpSession session, CancellationToken token) : IAsyncDisposable
    {
        private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _keys = new(StringComparer.Ordinal);
        private readonly CancellationTokenSource _requests = CancellationTokenSource.CreateLinkedTokenSource(token);

        public Task<byte[]> GetAsync(Uri uri, CancellationToken workerToken) =>
            _keys.GetOrAdd(uri.AbsoluteUri, _ => new Lazy<Task<byte[]>>(() => session.ReadKeyAsync(uri, _requests.Token)))
                .Value.WaitAsync(workerToken);

        public async ValueTask DisposeAsync()
        {
            using var requests = _requests;
            await requests.CancelAsync().ConfigureAwait(false);
            foreach (var key in _keys.Values)
            {
                if (!key.IsValueCreated)
                {
                    continue;
                }

                try
                {
                    CryptographicOperations.ZeroMemory(await key.Value.ConfigureAwait(false));
                }
                catch (Exception)
                {
                    // İstek hatası bekleyen işçiye iletildi veya indirme zaten iptal edildi.
                }
            }
        }
    }
}
