using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoltFetch.Media.Hls;

/// <summary>
/// Devam bilgisi. Liste/varyant adresleri (imzalı sorgu içerebilir) düz yazılmaz; eşleme için SHA-256 özetleri saklanır.
/// <see cref="OwnerId"/>: yöneticideki öğenin kimliği (CLI'da null). <see cref="Assembling"/>: birleştirilmiş dosya yayımlanmak üzere,
/// <see cref="ExpectedLength"/> bayt olmalı (yayımlama sırasında kesinti kurtarması).
/// </summary>
internal sealed record HlsDownloadState(
    string PlaylistHash, string? VariantHash, int SegmentCount, ulong Fingerprint, Dictionary<int, long> Completed)
{
    public string? OwnerId { get; set; }

    public bool Assembling { get; set; }

    public long ExpectedLength { get; set; }
}

[JsonSerializable(typeof(HlsDownloadState))]
internal sealed partial class HlsJsonContext : JsonSerializerContext;

internal sealed class HlsCheckpoint
{
    private const int MaxStateBytes = 4 * 1024 * 1024;
    private readonly string _path;
    private readonly string _directory;
    private long _lastSave;

    public HlsCheckpoint(string outputPath, Uri playlistUri, Uri? variantUri, HlsMediaPlaylist media, string? ownerId = null)
    {
        _path = outputPath + ".hls.json";
        _directory = outputPath + ".hlsparts";
        Directory.CreateDirectory(_directory);
        if ((File.GetAttributes(_directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("HLS parça dizini bir dosya sistemi bağlantısı olamaz.");
        }

        var expected = new HlsDownloadState(Hash(playlistUri), variantUri is null ? null : Hash(variantUri),
            media.Segments.Count, ComputeFingerprint(media), []) { OwnerId = ownerId };
        var previous = Load();
        if (previous is { Completed: { } completed } &&
            previous.PlaylistHash == expected.PlaylistHash && previous.VariantHash == expected.VariantHash &&
            previous.SegmentCount == expected.SegmentCount && previous.Fingerprint == expected.Fingerprint)
        {
            foreach (var (index, length) in completed)
            {
                if (index < 0 || index >= expected.SegmentCount || length < 0)
                {
                    continue;
                }

                var file = new FileInfo(SegmentPath(index));
                if (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 && file.Length == length)
                {
                    expected.Completed.Add(index, length);
                }
            }
        }

        State = expected;
        Save();
    }

    public HlsDownloadState State { get; }

    public static string Hash(Uri uri) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));

    /// <summary>Hedefteki <c>.hls.json</c>; yok/okunamıyorsa null.</summary>
    public static HlsDownloadState? ReadState(string outputPath)
    {
        try
        {
            using var file = File.OpenRead(outputPath + ".hls.json");
            return file.Length <= MaxStateBytes
                ? JsonSerializer.Deserialize(file, HlsJsonContext.Default.HlsDownloadState)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Devam bilgisi bu indirmeye ait mi. Sahip kimliği verilmişse: aynı kimlik ya da sahipsiz (CLI) durumda liste özeti eşleşmesi;
    /// verilmemişse liste özeti eşleşmesi.
    /// </summary>
    public static bool StateBelongsTo(HlsDownloadState? state, Uri playlistUri, string? ownerId)
    {
        if (state is null)
        {
            return false;
        }

        var sameList = state.PlaylistHash == Hash(playlistUri);
        return ownerId is null ? sameList : state.OwnerId == ownerId || (state.OwnerId is null && sameList);
    }

    public static bool StateBelongsTo(string outputPath, Uri playlistUri, string? ownerId) =>
        StateBelongsTo(ReadState(outputPath), playlistUri, ownerId);

    /// <summary>Birleştirilmiş dosya yayımlanmadan hemen önce: kesinti olursa devamda hedefin tamamlandığı anlaşılsın.</summary>
    public void MarkAssembling(long length)
    {
        State.Assembling = true;
        State.ExpectedLength = length;
        Save();
    }

    public string SegmentPath(int index) =>
        Path.Combine(_directory, (index + 1).ToString("D5", CultureInfo.InvariantCulture) + ".seg");

    /// <summary>ffmpeg'in geçici çıktısı: öğenin kendi parça dizininde.</summary>
    public const string MuxStagingName = "mux.part.mp4";

    public string MuxStagingPath => Path.Combine(_directory, MuxStagingName);

    public string InitPath => Path.Combine(_directory, "init.seg");
    public string AssemblyPath => Path.Combine(_directory, "assembly.tmp");

    public void SavePeriodically()
    {
        if (Stopwatch.GetElapsedTime(_lastSave) >= TimeSpan.FromSeconds(2))
        {
            Save();
        }
    }

    public void Save()
    {
        var temp = _path + ".tmp";
        File.Delete(temp);
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, State, HlsJsonContext.Default.HlsDownloadState);
            file.Flush(flushToDisk: true);
        }

        File.Move(temp, _path, overwrite: true);
        _lastSave = Stopwatch.GetTimestamp();
    }

    public void Remove() => RemoveFiles(_path, _directory);

    /// <summary>Durum dosyası ve indiricinin kendi adlandırdığı parça dosyaları; dizin boşsa silinir.</summary>
    public static void RemoveFiles(string statePath, string directory)
    {
        if (!Directory.Exists(directory))
        {
            File.Delete(statePath);
            return;
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(file.AsSpan());
            var stem = name.EndsWith(".tmp", StringComparison.Ordinal) ? name[..^4] : name;
            if (stem.SequenceEqual("init.seg") || name.SequenceEqual("assembly.tmp") || name.SequenceEqual(MuxStagingName) || stem.Length is 9 or 10 &&
                stem.EndsWith(".seg", StringComparison.Ordinal) && stem[..^4].IndexOfAnyExceptInRange('0', '9') < 0)
            {
                File.Delete(file);
            }
        }

        File.Delete(statePath);
        Directory.Delete(directory);
    }

    public static void RemoveFilesFor(string outputPath) => RemoveFiles(outputPath + ".hls.json", outputPath + ".hlsparts");

    private HlsDownloadState? Load()
    {
        try
        {
            using var file = File.OpenRead(_path);
            return file.Length <= MaxStateBytes
                ? JsonSerializer.Deserialize(file, HlsJsonContext.Default.HlsDownloadState)
                : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or JsonException)
        {
            return null;
        }
    }

    private static ulong ComputeFingerprint(HlsMediaPlaylist media)
    {
        // FNV-1a, sabit ayraçlarla sıralı URI/aralık ve çözme parametreleri üzerinde.
        var hash = 14695981039346656037UL;
        void Add(string? value)
        {
            if (value is not null)
            {
                foreach (var c in value)
                {
                    hash = unchecked((hash ^ c) * 1099511628211UL);
                }
            }

            hash = unchecked((hash ^ 0xFFFFUL) * 1099511628211UL);
        }

        void AddResource(Uri uri, HlsByteRange? range, HlsKey? key)
        {
            Add(uri.AbsoluteUri);
            Add(range?.Start.ToString(CultureInfo.InvariantCulture));
            Add(range?.Length.ToString(CultureInfo.InvariantCulture));
            Add(key?.Uri.AbsoluteUri);
            Add(key?.IvHex);
        }

        Add(media.MediaSequence.ToString(CultureInfo.InvariantCulture));
        if (media.Segments[0].Map is { } map)
        {
            AddResource(map.Uri, map.ByteRange, map.Key);
        }

        foreach (var segment in media.Segments)
        {
            AddResource(segment.Uri, segment.ByteRange, segment.Key);
        }

        return hash;
    }
}
