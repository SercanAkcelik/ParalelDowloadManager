using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using BoltFetch.Media.Dash;
using BoltFetch.Media.Tools;
using BoltFetch.Storage;

namespace BoltFetch.Media.Hls;

/// <param name="processRunner">ffmpeg süreci çalıştırıcısı (yalnız ayrı ses birleştirmesinde); null → gerçek süreç.</param>
/// <param name="findFfmpeg">ffmpeg.exe bulucu (ayar yolu → yol); null → <see cref="FfmpegLocator.Find"/>. Testler kendi bulucusunu verir.</param>
public sealed class HlsDownloader(IProcessRunner? processRunner = null, Func<string?, string?>? findFfmpeg = null)
{
    private readonly Func<string?, string?> _findFfmpeg = findFfmpeg ?? FfmpegLocator.Find;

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
        Uri? audioUri = null;
        string? ffmpeg = null;
        if (playlist is HlsMasterPlaylist master)
        {
            var variant = HlsVariantSelector.Select(master, request.MaxHeight);
            variantUri = variant.Uri;
            audioUri = HlsVariantSelector.SelectSeparateAudio(master, variant)?.Uri;
            if (audioUri is not null)
            {
                // Hiçbir parça indirilmeden önce: ses ayrı akışta ve birleştirmek için ffmpeg şart.
                ffmpeg = _findFfmpeg(request.FfmpegPath) ?? throw new HlsException(
                    HlsErrorCode.SeparateAudioRequiresMuxer, "Ses ayrı bir akışta; birleştirmek için ffmpeg.exe gerekli.");
            }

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

        HlsMediaPlaylist? audioMedia = null;
        if (audioUri is not null)
        {
            audioMedia = await session.ReadPlaylistAsync(audioUri, cancellationToken).ConfigureAwait(false) as HlsMediaPlaylist
                ?? throw HlsPlaylistParser.Malformed("Seçilen ses akışı bir HLS medya listesi olmalı.");
            if (audioMedia.Segments.Any(segment => segment.Map != audioMedia.Segments[0].Map))
            {
                throw new HlsException(HlsErrorCode.UnsupportedMapChange, "İndirme sırasında EXT-X-MAP değişimi desteklenmiyor.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var targetLock = AcquireTarget(request, media, audioMedia is not null, out var output, out var recovered);
        var partPath = ResumeJournal.PartPathFor(output);
        request.OutputSelected?.Invoke(output);
        if (recovered is { } publishedLength)
        {
            // Önceki çalıştırma birleştirmeyi yayımlamış ama bitirememiş: dosya zaten tam, yalnız artıklar temizlenir.
            var leftovers = new List<string>();
            try
            {
                HlsCheckpoint.RemoveFilesFor(output);
                var audioBase = output + AudioSuffix;
                if (!File.Exists(audioBase + ".hls.json")
                    || HlsCheckpoint.StateBelongsTo(HlsCheckpoint.ReadState(audioBase), request.PlaylistUri, request.OwnerId))
                {
                    HlsCheckpoint.RemoveFilesFor(audioBase); // yabancı ses durumuna dokunulmaz
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                leftovers.Add($"HLS geçici dosyaları temizlenemedi: {ex.Message}");
            }

            return new HlsDownloadResult(output, variantUri, media.Segments.Count, publishedLength) { Warnings = leftovers.AsReadOnly() };
        }

        await using var keys = new KeyCache(session, cancellationToken);
        var checkpoint = new HlsCheckpoint(output, request.PlaylistUri, variantUri, media, request.OwnerId);
        if (audioMedia is not null && request.OwnerId is not null
            && HlsCheckpoint.ReadState(output + AudioSuffix) is { OwnerId: { } audioOwner } && audioOwner != request.OwnerId)
        {
            throw new BoltFetchException(BoltFetchErrorCode.DownloadInProgress,
                $"'{output}' için ayrı ses devam bilgisi başka bir indirmeye ait; üzerine yazılmadı.");
        }

        var audioCheckpoint = audioMedia is null || audioUri is null
            ? null
            : new HlsCheckpoint(output + AudioSuffix, request.PlaylistUri, audioUri, audioMedia, request.OwnerId);
        var warnings = new List<string>();
        long length;
        if (audioMedia is null || audioCheckpoint is null)
        {
            await DownloadSegmentsAsync(request, media, session, keys, checkpoint, progress, cancellationToken).ConfigureAwait(false);
            await DownloadMapAsync(session, keys, map, checkpoint, cancellationToken).ConfigureAwait(false);
            length = await AssembleAsync(output, partPath, checkpoint, media.Segments.Count, map is not null,
                request.PlaylistUri, warnings, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Önce küçük olan ses izi, sonra görüntü: ilerleme ve toplam tahmini tek akış gibi raporlanır.
            var audioMap = audioMedia.Segments[0].Map;
            var audioBytes = 0L;
            await DownloadSegmentsAsync(request, audioMedia, session, keys, audioCheckpoint,
                progress is null ? null : new InlineProgress(p => progress.Report(p with
                {
                    SegmentsTotal = p.SegmentsTotal + media.Segments.Count,
                    EstimatedTotalBytes = null,
                })), cancellationToken).ConfigureAwait(false);
            await DownloadMapAsync(session, keys, audioMap, audioCheckpoint, cancellationToken).ConfigureAwait(false);
            audioBytes = audioCheckpoint.State.Completed.Values.Sum();
            var audioCount = audioMedia.Segments.Count;
            await DownloadSegmentsAsync(request, media, session, keys, checkpoint,
                progress is null ? null : new InlineProgress(p => progress.Report(p with
                {
                    SegmentsDone = p.SegmentsDone + audioCount,
                    SegmentsTotal = p.SegmentsTotal + audioCount,
                    BytesDownloaded = p.BytesDownloaded + audioBytes,
                    EstimatedTotalBytes = p.EstimatedTotalBytes + audioBytes,
                })), cancellationToken).ConfigureAwait(false);
            await DownloadMapAsync(session, keys, map, checkpoint, cancellationToken).ConfigureAwait(false);

            var videoTrack = await AssembleTrackAsync(checkpoint, media.Segments.Count, map is not null, cancellationToken).ConfigureAwait(false);
            var audioTrack = await AssembleTrackAsync(audioCheckpoint, audioCount, audioMap is not null, cancellationToken).ConfigureAwait(false);
            var muxer = new FfmpegMuxer(ffmpeg!, processRunner);
            await muxer.MuxAsync(videoTrack, audioTrack, output, staging =>
            {
                if (MarkOfTheWeb.TryWrite(staging, request.PlaylistUri) is { } warning)
                {
                    warnings.Add(warning);
                }

                checkpoint.MarkAssembling(new FileInfo(staging).Length); // yayımdan hemen önce: kesinti olursa devam tamamlanmayı tanır
            }, cancellationToken, checkpoint.MuxStagingPath).ConfigureAwait(false);
            length = new FileInfo(output).Length;
            File.Delete(videoTrack);
            File.Delete(audioTrack);
        }

        try
        {
            checkpoint.Remove();
            audioCheckpoint?.Remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"HLS geçici dosyaları temizlenemedi: {ex.Message}");
        }

        return new HlsDownloadResult(output, variantUri, media.Segments.Count + (audioMedia?.Segments.Count ?? 0), length)
        {
            Warnings = warnings.AsReadOnly(),
        };
    }

    /// <summary>Ayrı ses izinin devam bilgisi/parçaları: <c>{hedef}.hlsaudio.hls.json</c> ve <c>{hedef}.hlsaudio.hlsparts</c>.</summary>
    internal const string AudioSuffix = ".hlsaudio";

    private static async Task DownloadMapAsync(
        HlsHttpSession session, KeyCache keys, HlsMap? map, HlsCheckpoint checkpoint, CancellationToken token)
    {
        if (map is not null)
        {
            await DownloadResourceAsync(session, keys, map.Uri, map.ByteRange, map.Key, 0, checkpoint.InitPath, token).ConfigureAwait(false);
        }
    }

    private sealed class InlineProgress(Action<HlsProgress> report) : IProgress<HlsProgress>
    {
        public void Report(HlsProgress value) => report(value);
    }

    /// <summary>İzin init + segmentlerini sırayla <c>assembly.tmp</c> dosyasında birleştirir (ffmpeg girişi); yolunu döner.</summary>
    private static async Task<string> AssembleTrackAsync(
        HlsCheckpoint checkpoint, int segmentCount, bool hasMap, CancellationToken token)
    {
        var path = checkpoint.AssemblyPath;
        File.Delete(path);
        await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            if (hasMap)
            {
                await AppendAsync(file, checkpoint.InitPath, token).ConfigureAwait(false);
            }

            for (var i = 0; i < segmentCount; i++)
            {
                await AppendAsync(file, checkpoint.SegmentPath(i), token).ConfigureAwait(false);
            }

            await file.FlushAsync(token).ConfigureAwait(false);
        }

        return path;
    }

    private static async Task AppendAsync(FileStream file, string path, CancellationToken token)
    {
        await using var part = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await part.CopyToAsync(file, token).ConfigureAwait(false);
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
            checkpoint.MarkAssembling(length); // kesinti olursa devam, tamamlanan yayımı bu kayıttan tanır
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

    /// <summary>
    /// Hedefi seçer ve kilidini alır. Açık <see cref="HlsDownloadRequest.OutputPath"/> (ya da çözücü yok) → tek aday, dolu ise hata.
    /// <see cref="HlsDownloadRequest.ResolveOutputBase"/> → <c>ad</c>, <c>ad (1)</c>... adayları sırayla kilitlenip doğrulanır (önce kilit, sonra
    /// denetim: aynı anda başlayan iki indirme aynı adı seçemez). Dolu aday atlanır; yalnız bu liste adresine ait devam bilgisi olan aday kullanılır.
    /// </summary>
    private static ResumeJournal AcquireTarget(
        HlsDownloadRequest request, HlsMediaPlaylist media, bool muxed, out string output, out long? recovered)
    {
        recovered = null;
        if (string.IsNullOrEmpty(request.OutputPath) && request.ResolveOutputBase is { } resolver)
        {
            var basePath = Path.GetFullPath(ForceMp4(resolver(SuggestFileName(request.PlaylistUri, media, muxed)), muxed));
            var directory = Path.GetDirectoryName(basePath)!;
            Directory.CreateDirectory(directory);
            var stem = Path.GetFileNameWithoutExtension(basePath);
            var extension = Path.GetExtension(basePath);
            for (var i = 0; i < 10_000; i++)
            {
                var candidate = i == 0 ? basePath : Path.Combine(directory, $"{stem} ({i}){extension}");
                ResumeJournal journal;
                try
                {
                    journal = ResumeJournal.Acquire(candidate);
                }
                catch (BoltFetchException ex) when (ex.Code == BoltFetchErrorCode.DownloadInProgress)
                {
                    continue;
                }

                if (IsAvailable(candidate, request.PlaylistUri, request.OwnerId))
                {
                    output = candidate;
                    return journal;
                }

                journal.Dispose();
            }

            throw new IOException($"'{basePath}' için benzersiz ad bulunamadı.");
        }

        output = !string.IsNullOrEmpty(request.OutputPath)
            ? Path.GetFullPath(ForceMp4(request.OutputPath, muxed))
            : Path.GetFullPath(SuggestFileName(request.PlaylistUri, media, muxed));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var targetLock = ResumeJournal.Acquire(output);
        try
        {
            var state = HlsCheckpoint.ReadState(output);
            if (request.OwnerId is not null && state is { OwnerId: { } stateOwner } && stateOwner != request.OwnerId)
            {
                throw new BoltFetchException(BoltFetchErrorCode.DownloadInProgress,
                    $"'{output}' için HLS devam bilgisi başka bir indirmeye ait; üzerine yazılmadı.");
            }

            if (state is { Assembling: true, ExpectedLength: > 0 } && TryRecoverPublished(output, state.ExpectedLength))
            {
                recovered = state.ExpectedLength;
                return targetLock;
            }

            if (Path.Exists(output))
            {
                throw new IOException($"Hedef dosya zaten var: {output}");
            }

            var partPath = ResumeJournal.PartPathFor(output);
            if (Path.Exists(partPath))
            {
                throw new IOException($"Hedef için bir .part dosyası zaten var: {partPath}");
            }

            return targetLock;
        }
        catch
        {
            targetLock.Dispose();
            throw;
        }
    }

    private static bool IsAvailable(string candidate, Uri playlistUri, string? ownerId)
    {
        if (Path.Exists(candidate) || Path.Exists(ResumeJournal.PartPathFor(candidate)))
        {
            return false;
        }

        var hasState = Path.Exists(candidate + ".hls.json") || Path.Exists(candidate + ".hlsparts");
        return !hasState || HlsCheckpoint.StateBelongsTo(candidate, playlistUri, ownerId);
    }

    /// <summary>Hedef (ya da yarım kalan <c>.part</c> taşıması) beklenen uzunlukta ise yayım tamamlanmıştır.</summary>
    private static bool TryRecoverPublished(string output, long expectedLength)
    {
        var part = ResumeJournal.PartPathFor(output);
        try
        {
            if (File.Exists(output))
            {
                return new FileInfo(output).Length == expectedLength;
            }

            if (File.Exists(part) && new FileInfo(part).Length == expectedLength)
            {
                File.Move(part, output, overwrite: false);
                return true;
            }

            var mux = Path.Combine(output + ".hlsparts", HlsCheckpoint.MuxStagingName);
            if (File.Exists(mux) && new FileInfo(mux).Length == expectedLength)
            {
                File.Move(mux, output, overwrite: false);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return false;
    }

    /// <summary>
    /// Ses ve görüntü ffmpeg ile birleştirilecekse çıktı her zaman MP4'tür: ad <c>.mp4</c> ile bitmiyorsa bilinen bir akış/kapsayıcı
    /// uzantısı değiştirilir, aksi halde (uzantısız ya da "Film 2021" gibi noktalı başlık) <c>.mp4</c> eklenir.
    /// </summary>
    internal static string ForceMp4(string path, bool muxed)
    {
        if (!muxed)
        {
            return path;
        }

        var extension = Path.GetExtension(path);
        if (extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return extension.ToLowerInvariant() is ".ts" or ".m3u8" or ".mpd" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".m4s" or ".m4a"
            ? Path.ChangeExtension(path, ".mp4")
            : path + ".mp4";
    }

    /// <summary>Liste adresinden ve medya türünden üretilen dosya adı (<c>ad.ts</c> / <c>ad.mp4</c>; ses birleştirilecekse hep <c>.mp4</c>).</summary>
    public static string SuggestFileName(Uri playlistUri, HlsMediaPlaylist media, bool muxed = false)
    {
        var name = FilenameSanitizer.Resolve(null, playlistUri);
        var extension = muxed ? ".mp4" : SuggestExtension(media);
        var stem = name.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;
        var maxStemLength = 255 - extension.Length - ".part.lock".Length;
        return FilenameSanitizer.Sanitize(stem[..Math.Min(stem.Length, maxStemLength)]) + extension;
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
