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
        var output = Path.GetFullPath(string.IsNullOrEmpty(request.OutputPath) ? SuggestFileName(request.ManifestUri) : request.OutputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var targetLock = ResumeJournal.Acquire(output);
        if (Path.Exists(output) || Path.Exists(ResumeJournal.PartPathFor(output)))
        {
            throw new IOException($"Hedef veya .part dosyası zaten var: {output}");
        }

        var checkpoint = new DashCheckpoint(output, request.ManifestUri, manifest.Uri, request.OwnerId, video, audio);
        using var session = DashHttpSession.OpenSegments(request);
        var videoCount = video?.Segments.Count ?? 0;
        var audioCount = audio?.Segments.Count ?? 0;
        var segmentCount = videoCount + audioCount;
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
            await muxer.MuxAsync(checkpoint.TrackPath(true), checkpoint.TrackPath(false), output, MarkOutput, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var track = checkpoint.TrackPath(video is not null);
            MarkOutput(track);
            cancellationToken.ThrowIfCancellationRequested();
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
