using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoltFetch.Media.Dash;

internal sealed record DashDownloadState(
    int Version, Guid? OwnerId, string Fingerprint, Dictionary<int, long> Video, Dictionary<int, long> Audio)
{
    /// <summary>İstenen MPD adresinin SHA-256 özeti (adres düz yazılmaz); sahipsiz (CLI) durumun eşlemesi için.</summary>
    public string? ManifestHash { get; set; }

    /// <summary>Birleştirilmiş dosya yayımlanmak üzere: <see cref="ExpectedLength"/> bayt olmalı (kesinti kurtarması).</summary>
    public bool Assembling { get; set; }

    public long ExpectedLength { get; set; }
}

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
            using (var file = File.OpenRead(_statePath))
            {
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
            }

            if (State.Version != Version || State.OwnerId != ownerId || State.Video is null || State.Audio is null)
            {
                throw Conflict();
            }

            if (State.Fingerprint != fingerprint)
            {
                // Kuyruk (sahipli) durumunda MPD'nin segment adresleri (imzalı sorgu vb.) değişmiş olabilir: kendi eski parçalarımız atılıp baştan başlanır.
                // Sahipsiz (CLI) durumda sessizce atmayız.
                if (ownerId is null)
                {
                    throw Conflict();
                }

                // Kesintiye dayanıklı sıra: önce sahiplik kaydını koruyan yeni (boş) durum yazılır, sonra eski parçalar silinir.
                State = NewState(ownerId, fingerprint, requestedUri);
                Save();
                RemovePartFiles(output);
            }
        }
        else
        {
            if (Path.Exists(_partsDirectory))
            {
                throw Conflict();
            }

            State = NewState(ownerId, fingerprint, requestedUri);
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

    public DashDownloadState State { get; private set; }

    private static DashDownloadState NewState(Guid? ownerId, string fingerprint, Uri requestedUri) =>
        new(Version, ownerId, fingerprint, [], []) { ManifestHash = Hash(requestedUri) };

    public static string Hash(Uri uri) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));

    /// <summary>Hedefteki <c>.dash.json</c>; yok/okunamıyorsa null.</summary>
    public static DashDownloadState? ReadState(string output)
    {
        try
        {
            using var file = File.OpenRead(output + ".dash.json");
            return file.Length <= DashManifestParser.MaxManifestBytes
                ? JsonSerializer.Deserialize(file, DashJsonContext.Default.DashDownloadState)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Devam bilgisi bu indirmeye ait mi (hedef seçimi, devralma ve silme için tek kural). Kuyruk öğesi (sahip kimliği var) yalnız kendi
    /// kimliğiyle yazılmış durumu; CLI (sahipsiz) yalnız sahipsiz ve aynı MPD adresli durumu benimser.
    /// </summary>
    public static bool StateBelongsTo(DashDownloadState? state, Uri manifestUri, Guid? ownerId)
    {
        if (state is null)
        {
            return false;
        }

        var sameManifest = state.ManifestHash == Hash(manifestUri);
        return ownerId is null ? state.OwnerId is null && sameManifest : state.OwnerId == ownerId;
    }

    /// <summary>Birleştirilmiş dosya yayımlanmadan hemen önce: kesinti olursa devamda hedefin tamamlandığı anlaşılsın.</summary>
    public void MarkAssembling(long length)
    {
        State.Assembling = true;
        State.ExpectedLength = length;
        Save();
    }

    /// <summary>
    /// Durum dosyası ve indiricinin kendi adlandırdığı parçalar (<c>video.00000.seg</c>, <c>audio.00000.seg</c> ve <c>.tmp</c>, iki iz dosyası);
    /// joker yok. Dizin yalnız boşsa silinir.
    /// </summary>
    public static void RemoveFilesFor(string output)
    {
        RemovePartFiles(output);
        File.Delete(output + ".dash.json");
    }

    /// <summary>Yalnız indiricinin adlandırdığı parça dosyaları; dizin yalnız boşsa silinir. Durum dosyasına dokunmaz.</summary>
    private static void RemovePartFiles(string output)
    {
        var parts = output + ".dashparts";
        if (Directory.Exists(parts) && !File.GetAttributes(parts).HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var file in Directory.EnumerateFiles(parts))
            {
                if (IsOwnPartName(Path.GetFileName(file)))
                {
                    File.Delete(file);
                }
            }

            if (!Directory.EnumerateFileSystemEntries(parts).Any())
            {
                Directory.Delete(parts);
            }
        }
    }

    internal static bool IsOwnPartName(string name)
    {
        var stem = name.EndsWith(".tmp", StringComparison.Ordinal) ? name[..^4] : name;
        if (stem is "video.mp4.track" or "audio.m4a.track")
        {
            return true;
        }

        if (name is "mux.part.mp4")
        {
            return true;
        }

        return stem.Length == 15 && stem.EndsWith(".seg", StringComparison.Ordinal)
            && (stem.StartsWith("video.", StringComparison.Ordinal) || stem.StartsWith("audio.", StringComparison.Ordinal))
            && stem.AsSpan(6, 5).IndexOfAnyExceptInRange('0', '9') < 0;
    }
    public string SegmentPath(bool video, int index) => Path.Combine(_partsDirectory,
        (video ? "video." : "audio.") + index.ToString("D5", CultureInfo.InvariantCulture) + ".seg");

    /// <summary>ffmpeg'in geçici çıktısı: öğenin kendi parça dizininde (başka indirmenin olası hedeflerine dokunulmaz).</summary>
    public string StagingPath => StagingPathFor(_statePath[..^".dash.json".Length]);

    public static string StagingPathFor(string output) => Path.Combine(output + ".dashparts", "mux.part.mp4");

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
