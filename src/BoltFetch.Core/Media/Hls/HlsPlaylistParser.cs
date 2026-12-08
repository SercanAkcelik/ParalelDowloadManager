using System.Globalization;
using System.Text;

namespace BoltFetch.Media.Hls;

public static class HlsPlaylistParser
{
    public const int MaxPlaylistBytes = 8 * 1024 * 1024;
    public const int MaxSegments = 100_000;
    public const int MaxLineLength = 64 * 1024;

    public static HlsPlaylist Parse(string playlist, Uri playlistUri)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        ArgumentNullException.ThrowIfNull(playlistUri);
        if (playlist.Length > MaxPlaylistBytes || Encoding.UTF8.GetByteCount(playlist) > MaxPlaylistBytes)
        {
            throw TooLarge();
        }

        if (!IsHttpUri(playlistUri))
        {
            throw Malformed("Liste adresi HTTP veya HTTPS olmalı.");
        }

        return new Parser(playlistUri).Read(playlist);
    }

    internal static bool IsHttpUri(Uri uri) =>
        uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.UserInfo.Length == 0;

    internal static HlsException TooLarge() => new(HlsErrorCode.TooLarge, "HLS listesi boyut sınırını aşıyor.");

    internal static HlsException Malformed(string message) => new(HlsErrorCode.Malformed, message);

    private sealed class Parser(Uri playlistUri)
    {
        private readonly List<HlsVariantInfo> _variants = [];
        private readonly List<HlsRendition> _renditions = [];
        private readonly List<HlsSegment> _segments = [];
        private Dictionary<string, string>? _stream;
        private bool _master;
        private bool _media;
        private bool _endList;
        private long? _targetDuration;
        private ulong? _mediaSequence;
        private string? _playlistType;
        private double? _duration;
        private string? _range;
        private HlsKey? _key;
        private HlsMap? _map;
        private bool _discontinuity;

        public HlsPlaylist Read(string content)
        {
            using var reader = new StringReader(content);
            var header = reader.ReadLine();
            if (header?.Length > MaxLineLength)
            {
                throw TooLarge();
            }

            if (header is not "#EXTM3U")
            {
                throw new HlsException(HlsErrorCode.NotPlaylist, "HLS listesi #EXTM3U ile başlamalı.");
            }

            while (reader.ReadLine() is { } raw)
            {
                if (raw.Length > MaxLineLength)
                {
                    throw TooLarge();
                }

                var line = raw.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                if (line[0] != '#')
                {
                    ReadUri(line);
                }
                else if (line.StartsWith("#EXT", StringComparison.Ordinal))
                {
                    var colon = line.IndexOf(':');
                    ReadTag(colon < 0 ? line : line[..colon], colon < 0 ? string.Empty : line[(colon + 1)..]);
                }

                if (_master && _media)
                {
                    throw Malformed("Ana liste ve medya etiketleri aynı listede kullanılmış.");
                }
            }

            if (_master)
            {
                if (_stream is not null || _variants.Count == 0)
                {
                    throw Malformed("Ana listede varyant adresi eksik.");
                }

                return new HlsMasterPlaylist(playlistUri, _variants.AsReadOnly(), _renditions.AsReadOnly());
            }

            if (!_endList)
            {
                throw new HlsException(HlsErrorCode.LiveStreamNotSupported, "Canlı HLS akışı desteklenmiyor (ENDLIST eksik).");
            }

            if (_segments.Count == 0 || _duration.HasValue || _range is not null)
            {
                throw Malformed("Medya listesinde segment veya segment adresi eksik.");
            }

            return new HlsMediaPlaylist(playlistUri, _targetDuration, _mediaSequence ?? 0, _playlistType, _segments.AsReadOnly());
        }

        private void ReadTag(string tag, string value)
        {
            if (_stream is not null)
            {
                throw Malformed("EXT-X-STREAM-INF sonrasında varyant adresi eksik.");
            }

            switch (tag)
            {
                case "#EXT-X-STREAM-INF":
                    _master = true;
                    _stream = Attributes(value);
                    break;
                case "#EXT-X-MEDIA":
                    _master = true;
                    ReadRendition(Attributes(value));
                    break;
                case "#EXT-X-TARGETDURATION":
                    _media = true;
                    _targetDuration = PositiveLong(value);
                    break;
                case "#EXT-X-MEDIA-SEQUENCE":
                    _media = true;
                    if (_segments.Count != 0 || _mediaSequence.HasValue ||
                        !ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
                    {
                        throw Malformed("Medya sıra numarası geçersiz.");
                    }

                    _mediaSequence = sequence;
                    break;
                case "#EXTINF":
                    _media = true;
                    if (_duration.HasValue)
                    {
                        throw Malformed("EXTINF sonrasında segment adresi eksik.");
                    }

                    _duration = DecimalNumber(value.Split(',', 2)[0]);
                    break;
                case "#EXT-X-BYTERANGE":
                    _media = true;
                    if (_range is not null)
                    {
                        throw Malformed("Bir segmente birden çok BYTERANGE verilmiş.");
                    }

                    _range = value;
                    break;
                case "#EXT-X-KEY":
                    _media = true;
                    _key = ReadKey(Attributes(value));
                    break;
                case "#EXT-X-MAP":
                    _media = true;
                    ReadMap(Attributes(value));
                    break;
                case "#EXT-X-DISCONTINUITY":
                    _media = true;
                    _discontinuity = true;
                    break;
                case "#EXT-X-ENDLIST":
                    _media = true;
                    _endList = true;
                    break;
                case "#EXT-X-PLAYLIST-TYPE":
                    _media = true;
                    _playlistType = value;
                    break;
            }
        }

        private void ReadUri(string value)
        {
            var uri = Resolve(value);
            if (_stream is { } stream)
            {
                _variants.Add(ReadVariant(uri, stream));
                _stream = null;
                return;
            }

            if (_duration is not { } duration)
            {
                throw Malformed("Segment adresi için EXTINF eksik.");
            }

            if (_segments.Count >= MaxSegments)
            {
                throw TooLarge();
            }

            var sequence = _mediaSequence ?? 0;
            if (ulong.MaxValue - sequence < (ulong)_segments.Count)
            {
                throw Malformed("Medya sıra numarası sınırı aşıldı.");
            }

            var previous = _segments.Count > 0 ? _segments[^1] : null;
            var range = ReadRange(_range, previous?.Uri.AbsoluteUri == uri.AbsoluteUri ? previous.ByteRange : null);
            _segments.Add(new HlsSegment(uri, duration, sequence + (ulong)_segments.Count, range, _key, _map, _discontinuity));
            _duration = null;
            _range = null;
            _discontinuity = false;
        }

        private static HlsVariantInfo ReadVariant(Uri uri, Dictionary<string, string> stream)
        {
            var bandwidth = PositiveLong(Required(stream, "BANDWIDTH"));
            int? width = null;
            int? height = null;
            if (stream.TryGetValue("RESOLUTION", out var resolution))
            {
                var size = resolution.Split('x', 2);
                if (size.Length != 2 || !int.TryParse(size[0], NumberStyles.None, CultureInfo.InvariantCulture, out var w) ||
                    !int.TryParse(size[1], NumberStyles.None, CultureInfo.InvariantCulture, out var h) || w <= 0 || h <= 0)
                {
                    throw Malformed("Varyant çözünürlüğü geçersiz.");
                }

                (width, height) = (w, h);
            }

            return new HlsVariantInfo(uri, bandwidth,
                stream.TryGetValue("AVERAGE-BANDWIDTH", out var average) ? PositiveLong(average) : null,
                width, height, stream.GetValueOrDefault("CODECS"), stream.GetValueOrDefault("AUDIO"),
                stream.TryGetValue("FRAME-RATE", out var frameRate) ? DecimalNumber(frameRate) : null);
        }

        private void ReadRendition(Dictionary<string, string> attributes)
        {
            var type = Required(attributes, "TYPE");
            if (type is "AUDIO" or "SUBTITLES")
            {
                _renditions.Add(new HlsRendition(type == "AUDIO" ? HlsRenditionType.Audio : HlsRenditionType.Subtitles,
                    Required(attributes, "GROUP-ID"), Required(attributes, "NAME"), attributes.GetValueOrDefault("LANGUAGE"),
                    attributes.GetValueOrDefault("DEFAULT") == "YES",
                    attributes.TryGetValue("URI", out var uri) ? Resolve(uri) : null));
            }
        }

        private HlsKey? ReadKey(Dictionary<string, string> attributes)
        {
            var method = Required(attributes, "METHOD");
            if (method is not ("NONE" or "AES-128") ||
                attributes.TryGetValue("KEYFORMAT", out var format) && format != "identity")
            {
                throw new HlsException(HlsErrorCode.EncryptionNotSupported, "DRM/şifreli içerik desteklenmiyor.");
            }

            if (method == "NONE")
            {
                return null;
            }

            string? iv = null;
            if (attributes.TryGetValue("IV", out var text))
            {
                if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || text.Length is < 3 or > 34 ||
                    !text[2..].All(Uri.IsHexDigit))
                {
                    throw Malformed("AES-128 IV değeri geçersiz.");
                }

                iv = text[2..].ToUpperInvariant().PadLeft(32, '0');
            }

            return new HlsKey(Resolve(Required(attributes, "URI")), iv);
        }

        private void ReadMap(Dictionary<string, string> attributes)
        {
            var uri = Resolve(Required(attributes, "URI"));
            var range = ReadRange(attributes.GetValueOrDefault("BYTERANGE"), _map?.Uri.AbsoluteUri == uri.AbsoluteUri ? _map.ByteRange : null);
            if (_key is { IvHex: null })
            {
                throw Malformed("Şifreli EXT-X-MAP için açık IV gerekli.");
            }

            _map = new HlsMap(uri, range, _key);
        }

        private Uri Resolve(string value)
        {
            if (value.Length == 0 || !Uri.TryCreate(playlistUri, value, out var uri) || !IsHttpUri(uri))
            {
                throw Malformed("Listede geçersiz HTTP/HTTPS adresi var.");
            }

            return uri;
        }
    }

    private static HlsByteRange? ReadRange(string? value, HlsByteRange? previous)
    {
        if (value is null)
        {
            return null;
        }

        var parts = value.Split('@', 2);
        var length = PositiveLong(parts[0]);
        long start;
        if (parts.Length == 2)
        {
            if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out start))
            {
                throw Malformed("BYTERANGE başlangıcı geçersiz.");
            }
        }
        else if (previous is not null && previous.End < long.MaxValue)
        {
            start = previous.End + 1;
        }
        else
        {
            throw Malformed("Örtük BYTERANGE başlangıcı için aynı kaynağın önceki aralığı gerekli.");
        }

        if (long.MaxValue - start < length - 1)
        {
            throw Malformed("BYTERANGE sınırı aşıldı.");
        }

        return new HlsByteRange(start, length);
    }

    private static Dictionary<string, string> Attributes(string value)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var rest = value.AsSpan().Trim();
        while (!rest.IsEmpty)
        {
            var equals = rest.IndexOf('=');
            if (equals <= 0 || rest[..equals].Contains(','))
            {
                throw Malformed("HLS öznitelik listesi geçersiz.");
            }

            var name = rest[..equals].Trim().ToString();
            rest = rest[(equals + 1)..].TrimStart();
            string item;
            if (!rest.IsEmpty && rest[0] == '"')
            {
                var close = rest[1..].IndexOf('"') + 1;
                if (close == 0)
                {
                    throw Malformed("HLS özniteliğinde kapanış tırnağı eksik.");
                }

                item = rest[1..close].ToString();
                rest = rest[(close + 1)..].TrimStart();
            }
            else
            {
                var comma = rest.IndexOf(',');
                var end = comma < 0 ? rest.Length : comma;
                item = rest[..end].Trim().ToString();
                rest = rest[end..];
            }

            if (name.Length == 0 || !result.TryAdd(name, item) || (!rest.IsEmpty && rest[0] != ','))
            {
                throw Malformed("HLS öznitelik listesi geçersiz.");
            }

            if (!rest.IsEmpty)
            {
                rest = rest[1..].TrimStart();
                if (rest.IsEmpty)
                {
                    throw Malformed("Virgülden sonra HLS özniteliği eksik.");
                }
            }
        }

        return result;
    }

    private static string Required(Dictionary<string, string> attributes, string name) =>
        attributes.TryGetValue(name, out var value) && value.Length != 0
            ? value
            : throw Malformed($"HLS özniteliği eksik: {name}.");

    private static long PositiveLong(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) && result > 0
            ? result
            : throw Malformed("Pozitif HLS tamsayısı geçersiz.");

    private static double DecimalNumber(string value) =>
        double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result) && double.IsFinite(result)
            ? result
            : throw Malformed("HLS ondalık değeri geçersiz.");
}
