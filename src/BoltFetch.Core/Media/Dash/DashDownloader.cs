using System.Diagnostics;
using BoltFetch.Media.Hls;
using BoltFetch.Media.Tools;
using BoltFetch.Storage;

namespace BoltFetch.Media.Dash;

public sealed class DashDownloader(IProcessRunner? processRunner = null, Func<string?, string?>? findFfmpeg = null)
{
    private readonly Func<string?, string?> _findFfmpeg = findFfmpeg ?? FfmpegLocator.Find;

    public Task<DashManifest> ListRepresentationsAsync(DashDownloadRequest request, CancellationToken cancellationToken = default)
    {
        Validate(request);
        return DashHttpSession.ReadManifestAsync(request, cancellationToken);
    }

    public async Task<DashDownloadResult> DownloadAsync(
        DashDownloadRequest request, IProgress<DashProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var manifest = await ListRepresentationsAsync(request, cancellationToken).ConfigureAwait(false);
        var video = manifest.VideoRepresentations
            .Where(track => request.MaxHeight is null || track.Height <= request.MaxHeight)
            .OrderByDescending(track => track.Height).ThenByDescending(track => track.Bandwidth).FirstOrDefault();
        var audio = manifest.AudioRepresentations.OrderByDescending(track => track.Bandwidth).FirstOrDefault();
        if ((video is null && manifest.VideoRepresentations.Count > 0) || (video is null && audio is null))
        {
            throw new DashException(DashErrorCode.NoMatchingRepresentation, "Uygun DASH temsili bulunamadı.");
        }

        FfmpegMuxer? muxer = null;
        if (video is not null && audio is not null)
        {
            var executable = _findFfmpeg(request.FfmpegPath) ?? throw new DashException(
                DashErrorCode.MuxerRequired, "DASH ses ve görüntü izlerini birleştirmek için ffmpeg.exe gerekli.");
            muxer = new FfmpegMuxer(executable, processRunner);
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var targetLock = AcquireTarget(request, out var output, out var recovered);
        request.OutputSelected?.Invoke(output);
        var videoCount = video?.Segments.Count ?? 0;
        var audioCount = audio?.Segments.Count ?? 0;
        var segmentCount = videoCount + audioCount;
        if (recovered is { } publishedLength)
        {
            // Önceki çalıştırma birleştirmeyi yayımlamış ama bitirememiş: dosya zaten tam, yalnız artıklar temizlenir.
            var leftovers = new List<string>();
            try
            {
                DashCheckpoint.RemoveFilesFor(output);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                leftovers.Add($"DASH geçici dosyaları temizlenemedi: {ex.Message}");
            }

            return new DashDownloadResult(output, segmentCount, publishedLength) { Warnings = leftovers.AsReadOnly() };
        }

        var checkpoint = new DashCheckpoint(output, request.ManifestUri, manifest.Uri, request.OwnerId, video, audio);
        using var session = DashHttpSession.OpenSegments(request);
        await DownloadSegmentsAsync(request.Connections, video, audio, checkpoint, session, progress, cancellationToken)
            .ConfigureAwait(false);

        if (video is not null)
        {
            await AssembleTrackAsync(checkpoint, true, videoCount, cancellationToken).ConfigureAwait(false);
        }

        if (audio is not null)
        {
            await AssembleTrackAsync(checkpoint, false, audioCount, cancellationToken).ConfigureAwait(false);
        }

        var warnings = new List<string>();
        if (muxer is not null)
        {
            await muxer.MuxAsync(checkpoint.TrackPath(true), checkpoint.TrackPath(false), output, staging =>
            {
                MarkOutput(staging);
                checkpoint.MarkAssembling(new FileInfo(staging).Length); // yayımdan hemen önce: kesinti olursa devam tamamlanmayı tanır
            }, cancellationToken, checkpoint.StagingPath).ConfigureAwait(false);
        }
        else
        {
            var track = checkpoint.TrackPath(video is not null);
            MarkOutput(track);
            cancellationToken.ThrowIfCancellationRequested();
            checkpoint.MarkAssembling(new FileInfo(track).Length);
            File.Move(track, output, overwrite: false);
        }

        var length = new FileInfo(output).Length;
        try
        {
            checkpoint.Remove();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"DASH geçici dosyaları temizlenemedi: {ex.Message}");
        }

        return new DashDownloadResult(output, segmentCount, length) { Warnings = warnings.AsReadOnly() };

        void MarkOutput(string path)
        {
            if (MarkOfTheWeb.TryWrite(path, request.ManifestUri) is { } warning)
            {
                warnings.Add(warning);
            }
        }
    }

    /// <summary>
    /// Hedefi seçer ve kilidini alır. Açık <see cref="DashDownloadRequest.OutputPath"/> (ya da çözücü yok) → tek aday: dolu ise hata, yalnız
    /// bu indirmenin yayımlanmış-ama-temizlenmemiş çıktısı (<c>recovered</c>) kabul edilir. <see cref="DashDownloadRequest.ResolveOutputBase"/> →
    /// <c>ad</c>, <c>ad (1)</c>... adayları sırayla kilitlenip doğrulanır; dolu ya da başkasına ait devam bilgisi olan aday atlanır.
    /// </summary>
    private static ResumeJournal AcquireTarget(DashDownloadRequest request, out string output, out long? recovered)
    {
        recovered = null;
        if (string.IsNullOrEmpty(request.OutputPath) && request.ResolveOutputBase is { } resolver)
        {
            var basePath = Path.GetFullPath(HlsDownloader.ForceMp4(resolver(SuggestFileName(request.ManifestUri)), muxed: true));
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

                if (IsAvailable(candidate, request.ManifestUri, request.OwnerId))
                {
                    output = candidate;
                    return journal;
                }

                journal.Dispose();
            }

            throw new IOException($"'{basePath}' için benzersiz ad bulunamadı.");
        }

        output = Path.GetFullPath(string.IsNullOrEmpty(request.OutputPath) ? SuggestFileName(request.ManifestUri) : request.OutputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var targetLock = ResumeJournal.Acquire(output);
        try
        {
            var state = DashCheckpoint.ReadState(output);
            if (state is { Assembling: true, ExpectedLength: > 0 }
                && DashCheckpoint.StateBelongsTo(state, request.ManifestUri, request.OwnerId)
                && TryRecoverPublished(output, state.ExpectedLength))
            {
                recovered = state.ExpectedLength;
                return targetLock;
            }

            if (Path.Exists(output) || Path.Exists(ResumeJournal.PartPathFor(output)))
            {
                throw new IOException($"Hedef veya .part dosyası zaten var: {output}");
            }

            return targetLock;
        }
        catch
        {
            targetLock.Dispose();
            throw;
        }
    }

    private static bool IsAvailable(string candidate, Uri manifestUri, Guid? ownerId)
    {
        if (Path.Exists(candidate) || Path.Exists(ResumeJournal.PartPathFor(candidate)))
        {
            return false;
        }

        var hasState = Path.Exists(candidate + ".dash.json") || Path.Exists(candidate + ".dashparts");
        return !hasState || DashCheckpoint.StateBelongsTo(DashCheckpoint.ReadState(candidate), manifestUri, ownerId);
    }

    /// <summary>Hedef (ya da yarım kalan ffmpeg çıktısı) beklenen uzunlukta ise yayım tamamlanmıştır.</summary>
    private static bool TryRecoverPublished(string output, long expectedLength)
    {
        var staging = DashCheckpoint.StagingPathFor(output);
        try
        {
            if (File.Exists(output))
            {
                return new FileInfo(output).Length == expectedLength;
            }

            if (File.Exists(staging) && new FileInfo(staging).Length == expectedLength)
            {
                File.Move(staging, output, overwrite: false);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return false;
    }

    private static async Task DownloadSegmentsAsync(int connections, DashRepresentation? video, DashRepresentation? audio,
        DashCheckpoint checkpoint, HlsHttpSession session, IProgress<DashProgress>? progress, CancellationToken token)
    {
        var state = checkpoint.State;
        var remaining = Pending(video, true, state.Video).Concat(Pending(audio, false, state.Audio)).ToArray();
        var segmentCount = (video?.Segments.Count ?? 0) + (audio?.Segments.Count ?? 0);
        var resumed = state.Video.Values.Concat(state.Audio.Values).Sum();
        var transferred = resumed;
        var timer = Stopwatch.StartNew();
        var gate = new Lock();

        try
        {
            Report();
            await Parallel.ForEachAsync(remaining, new ParallelOptions { MaxDegreeOfParallelism = connections, CancellationToken = token },
                async (work, ct) =>
                {
                    var length = await DownloadSegmentAsync(session, work.Segment, checkpoint.SegmentPath(work.Video, work.Index), ct)
                        .ConfigureAwait(false);
                    lock (gate)
                    {
                        var completed = work.Video ? state.Video : state.Audio;
                        completed.Add(work.Index, length);
                        transferred = checked(transferred + length);
                        checkpoint.SavePeriodically();
                        Report();
                    }
                }).ConfigureAwait(false);
        }
        finally
        {
            checkpoint.Save();
        }

        void Report()
        {
            var done = state.Video.Count + state.Audio.Count;
            var estimate = done == 0 ? (long?)null : (long)Math.Min(long.MaxValue, (decimal)transferred * segmentCount / done);
            var speed = (transferred - resumed) / Math.Max(timer.Elapsed.TotalSeconds, 0.001);
            progress?.Report(new DashProgress(done, segmentCount, transferred, estimate, speed));
        }
    }

    private static IEnumerable<(bool Video, int Index, DashSegment Segment)> Pending(
        DashRepresentation? track, bool video, Dictionary<int, long> completed) => track is null ? [] :
        track.Segments.Select((segment, index) => (video, index, segment)).Where(work => !completed.ContainsKey(work.index));

    private static Task<long> DownloadSegmentAsync(HlsHttpSession session, DashSegment segment, string path, CancellationToken token)
    {
        var range = segment.ByteRange is { } bytes ? new HlsByteRange(bytes.Start, bytes.Length) : null;
        return HlsHttpSession.RetryAsync(async ct =>
        {
            var temporary = path + ".tmp";
            File.Delete(temporary);
            try
            {
                long length;
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await session.DownloadAsync(segment.Uri, range, file, ct).ConfigureAwait(false);
                    length = file.Length;
                }

                ct.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
                return length;
            }
            catch (HlsException ex) when (ex.Code == HlsErrorCode.RangeNotHonored)
            {
                throw new DashException(DashErrorCode.RangeNotHonored, "Sunucu DASH bayt aralığını doğru döndürmedi.", ex);
            }
            catch (HlsException ex)
            {
                throw new DashException(DashErrorCode.Malformed, "DASH segment isteği geçersiz.", ex);
            }
            finally
            {
                File.Delete(temporary);
            }
        }, token);
    }

    private static async Task AssembleTrackAsync(DashCheckpoint checkpoint, bool video, int count, CancellationToken token)
    {
        var path = checkpoint.TrackPath(video);
        var staging = path + ".tmp";
        File.Delete(staging);
        try
        {
            await using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                for (var index = 0; index < count; index++)
                {
                    await using var input = new FileStream(checkpoint.SegmentPath(video, index), FileMode.Open, FileAccess.Read,
                        FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await input.CopyToAsync(output, token).ConfigureAwait(false);
                }

                await output.FlushAsync(token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    private static string SuggestFileName(Uri uri)
    {
        var name = FilenameSanitizer.Resolve(null, uri);
        var stem = name.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return FilenameSanitizer.Sanitize(stem[..Math.Min(stem.Length, 240)]) + ".mp4";
    }

    private static void Validate(DashDownloadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!DashManifestParser.IsHttpUri(request.ManifestUri))
        {
            throw new ArgumentException("MPD adresi HTTP veya HTTPS olmalı ve kullanıcı bilgisi içermemeli.", nameof(request));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(request.Connections, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(request.Connections, 16);
        if (request.MaxHeight is <= 0 || request.MaxBytesPerSecond is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Yükseklik ve hız sınırı pozitif olmalı.");
        }
    }
}
