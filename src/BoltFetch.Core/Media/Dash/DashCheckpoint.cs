using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoltFetch.Media.Dash;

internal sealed record DashDownloadState(
    int Version, Guid? OwnerId, string Fingerprint, Dictionary<int, long> Video, Dictionary<int, long> Audio);

[JsonSerializable(typeof(DashDownloadState))]
internal sealed partial class DashJsonContext : JsonSerializerContext;

internal sealed class DashCheckpoint
{
    private const int Version = 1;
    private readonly string _statePath;
    private readonly string _partsDirectory;
    private readonly Stopwatch _lastSave = Stopwatch.StartNew();

    public DashCheckpoint(string output, Uri requestedUri, Uri effectiveUri, Guid? ownerId,
        DashRepresentation? video, DashRepresentation? audio)
    {
        _statePath = output + ".dash.json";
        _partsDirectory = output + ".dashparts";
        var fingerprint = Fingerprint(requestedUri, effectiveUri, video, audio);
        if (Path.Exists(_statePath))
        {
            using var file = File.OpenRead(_statePath);
            if (file.Length > DashManifestParser.MaxManifestBytes)
            {
                throw Conflict();
            }

            try
            {
                State = JsonSerializer.Deserialize(file, DashJsonContext.Default.DashDownloadState) ?? throw Conflict();
            }
            catch (JsonException)
            {
                throw Conflict();
            }

            if (State.Version != Version || State.OwnerId != ownerId || State.Fingerprint != fingerprint ||
                State.Video is null || State.Audio is null)
            {
                throw Conflict();
            }
        }
        else
        {
            if (Path.Exists(_partsDirectory))
            {
                throw Conflict();
            }

            State = new DashDownloadState(Version, ownerId, fingerprint, [], []);
            Save();
        }

        Directory.CreateDirectory(_partsDirectory);
        if (File.GetAttributes(_partsDirectory).HasFlag(FileAttributes.ReparsePoint))
        {
            throw Conflict();
        }

        ValidateParts(State.Video, true, video?.Segments.Count ?? 0);
        ValidateParts(State.Audio, false, audio?.Segments.Count ?? 0);
    }

    public DashDownloadState State { get; }
    public string SegmentPath(bool video, int index) => Path.Combine(_partsDirectory,
        (video ? "video." : "audio.") + index.ToString("D5", CultureInfo.InvariantCulture) + ".seg");

    public string TrackPath(bool video) => Path.Combine(_partsDirectory, video ? "video.mp4.track" : "audio.m4a.track");

    public void SavePeriodically()
    {
        if (_lastSave.Elapsed >= TimeSpan.FromSeconds(1))
        {
            Save();
        }
    }

    public void Save()
    {
        var temporary = Path.Combine(Path.GetDirectoryName(_statePath)!, $".dash-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, State, DashJsonContext.Default.DashDownloadState);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporary, _statePath, overwrite: true);
            _lastSave.Restart();
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public void Remove()
    {
        RemoveTrack(true, State.Video);
        RemoveTrack(false, State.Audio);
        if (!Directory.EnumerateFileSystemEntries(_partsDirectory).Any())
        {
            Directory.Delete(_partsDirectory);
        }

        File.Delete(_statePath);
    }

    private void RemoveTrack(bool video, Dictionary<int, long> completed)
    {
        if (completed.Count == 0)
        {
            return;
        }

        foreach (var index in completed.Keys)
        {
            File.Delete(SegmentPath(video, index));
        }

        File.Delete(TrackPath(video));
    }

    private void ValidateParts(Dictionary<int, long> completed, bool video, int count)
    {
        foreach (var (index, length) in completed)
        {
            if (index < 0 || index >= count || length < 0)
            {
                throw Conflict();
            }

            var file = new FileInfo(SegmentPath(video, index));
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length != length)
            {
                completed.Remove(index);
            }
        }
    }

    private static string Fingerprint(Uri requestedUri, Uri effectiveUri, DashRepresentation? video, DashRepresentation? audio)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(requestedUri.AbsoluteUri);
        Append(effectiveUri.AbsoluteUri);
        AppendTrack(video);
        AppendTrack(audio);
        return Convert.ToHexString(hash.GetHashAndReset());

        void Append(string value)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(value));
            hash.AppendData([0]);
        }

        void AppendTrack(DashRepresentation? track)
        {
            Append((track?.Segments.Count ?? 0).ToString(CultureInfo.InvariantCulture));
            if (track is null)
            {
                return;
            }

            Append(track.Id);
            foreach (var segment in track.Segments)
            {
                Append(segment.Uri.AbsoluteUri);
                Append(segment.ByteRange is { } range ? FormattableString.Invariant($"{range.Start}-{range.End}") : "");
            }
        }
    }

    private static DashException Conflict() => new(DashErrorCode.ResumeConflict,
        "DASH devam kaydı bu indirmeyle eşleşmiyor veya okunamadı. Başka bir hedef yolu seçin.");
}
