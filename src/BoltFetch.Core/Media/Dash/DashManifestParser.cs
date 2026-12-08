using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BoltFetch.Media.Dash;

public static class DashManifestParser
{
    public const int MaxManifestBytes = 8 * 1024 * 1024;
    private const int MaxSegments = 100_000;
    private const int MaxUriLength = 16_384;

    public static DashManifest Parse(string xml, Uri manifestUri)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (Encoding.UTF8.GetByteCount(xml) > MaxManifestBytes)
        {
            throw TooLarge();
        }

        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, Settings());
        return Parse(reader, manifestUri);
    }

    internal static DashManifest Parse(Stream xml, Uri manifestUri)
    {
        using var reader = XmlReader.Create(xml, Settings());
        return Parse(reader, manifestUri);
    }

    private static XmlReaderSettings Settings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxManifestBytes,
    };

    private static DashManifest Parse(XmlReader reader, Uri manifestUri)
    {
        if (!IsHttpUri(manifestUri))
        {
            throw new ArgumentException("MPD adresi HTTP veya HTTPS olmalı ve kullanıcı bilgisi içermemeli.", nameof(manifestUri));
        }

        try
        {
            var root = XElement.Load(reader);
            if (root.Name.LocalName != "MPD" || root.Name.NamespaceName is not ("" or "urn:mpeg:dash:schema:mpd:2011"))
            {
                throw Malformed("MPD kök öğesi bulunamadı.");
            }

            switch (Attr(root, "type"))
            {
                case "dynamic":
                    throw new DashException(DashErrorCode.LiveNotSupported, "Canlı DASH yayını desteklenmiyor.");
                case null or "static":
                    break;
                default:
                    throw Malformed("MPD türü geçersiz.");
            }

            var periods = Children(root, "Period").Take(2).ToArray();
            if (periods.Length > 1)
            {
                throw new DashException(DashErrorCode.MultiPeriodNotSupported, "Birden çok DASH Period öğesi desteklenmiyor.");
            }

            if (periods.Length == 0)
            {
                throw Malformed("MPD içinde Period bulunamadı.");
            }

            var period = periods[0];
            var mpdDuration = Duration(root, "mediaPresentationDuration");
            var periodDuration = Duration(period, "duration") ?? (mpdDuration - (Duration(period, "start") ?? TimeSpan.Zero));
            if (periodDuration < TimeSpan.Zero)
            {
                throw Malformed("DASH Period süresi geçersiz.");
            }

            var parser = new RepresentationParser(periodDuration);
            var periodBase = ResolveBase(ResolveBase((manifestUri, false), root), period);
            foreach (var adaptation in Children(period, "AdaptationSet"))
            {
                CheckProtection(adaptation);
                var adaptationBase = ResolveBase(periodBase, adaptation);
                foreach (var representation in Children(adaptation, "Representation"))
                {
                    CheckProtection(representation);
                    var type = TrackType(representation) ?? TrackType(adaptation);
                    if (type is "video" or "audio")
                    {
                        parser.Add(type, ResolveBase(adaptationBase, representation), period, adaptation, representation);
                    }
                }
            }

            return new DashManifest(manifestUri, mpdDuration, parser.Video.AsReadOnly(), parser.Audio.AsReadOnly());
        }
        catch (Exception ex) when (ex is XmlException or FormatException or OverflowException)
        {
            throw new DashException(DashErrorCode.Malformed, "MPD XML, süre veya sayısal alanı geçersiz.", ex);
        }
    }

    private sealed class RepresentationParser(TimeSpan? periodDuration)
    {
        public List<DashRepresentation> Video { get; } = [];
        public List<DashRepresentation> Audio { get; } = [];
        private int _segmentCount;
        private long _uriCharacters;

        public void Add(string type, (Uri Uri, bool HasBase) baseUrl, params XElement[] levels)
        {
            var representation = levels[^1];
            var adaptation = levels[^2];
            var id = Attr(representation, "id") ?? string.Empty;
            var bandwidth = Number(Attr(representation, "bandwidth"), 0, 0);
            var width = Dimension(representation, adaptation, "width");
            var height = Dimension(representation, adaptation, "height");
            var codecs = Attr(representation, "codecs") ?? Attr(adaptation, "codecs");
            var addressing = new List<XElement>();
            foreach (var level in levels)
            {
                var candidates = level.Elements().Where(e => e.Name.Namespace == level.Name.Namespace &&
                    e.Name.LocalName is "SegmentTemplate" or "SegmentList" or "SegmentBase").Take(2).ToArray();
                if (candidates.Length > 1)
                {
                    throw Malformed("Aynı düzeyde birden çok DASH segment tanımı var.");
                }

                if (candidates.Length == 1)
                {
                    if (addressing.Count > 0 && addressing[^1].Name != candidates[0].Name)
                    {
                        addressing.Clear();
                    }

                    addressing.Add(candidates[0]);
                }
            }

            addressing.Reverse();
            var segments = new List<DashSegment>();
            switch (addressing.FirstOrDefault()?.Name.LocalName)
            {
                case "SegmentTemplate":
                    AddTemplate(segments, addressing, baseUrl.Uri, id, bandwidth);
                    break;
                case "SegmentList":
                    var init = InheritedChild(addressing, "Initialization");
                    if (init is not null)
                    {
                        AddSegment(segments, baseUrl.Uri, Attr(init, "sourceURL"), Range(Attr(init, "range")));
                    }

                    var urls = addressing.Select(e => Children(e, "SegmentURL")).FirstOrDefault(items => items.Any());
                    if (urls is null)
                    {
                        throw Malformed("SegmentList içinde SegmentURL bulunamadı.");
                    }

                    foreach (var url in urls)
                    {
                        AddSegment(segments, baseUrl.Uri, Attr(url, "media"), Range(Attr(url, "mediaRange")));
                    }

                    break;
                default:
                    if (!baseUrl.HasBase)
                    {
                        throw Malformed("Tek dosyalı DASH temsili için BaseURL gerekli.");
                    }

                    // SegmentBase indexRange points into this same file. Fetch the whole file once.
                    AddSegment(segments, baseUrl.Uri);
                    break;
            }

            var track = new DashRepresentation(id, bandwidth, width, height, codecs, segments.AsReadOnly());
            (type == "video" ? Video : Audio).Add(track);
        }

        private void AddTemplate(List<DashSegment> segments, List<XElement> template, Uri baseUri, string id, long bandwidth)
        {
            string? Value(string name) => template.Select(e => Attr(e, name)).FirstOrDefault(value => value is not null);

            var media = Value("media") ?? throw Malformed("SegmentTemplate media alanı eksik.");
            var number = Number(Value("startNumber"), 1, 0);
            var timescale = Number(Value("timescale"), 1, 1);
            var offset = Number(Value("presentationTimeOffset"), 0, 0);
            var durationUnits = periodDuration is { } span ? (decimal)span.Ticks * timescale / TimeSpan.TicksPerSecond : (decimal?)null;
            var timeline = InheritedChild(template, "SegmentTimeline");
            var entries = timeline is null ? [] : Children(timeline, "S").ToArray();
            var start = entries.Length == 0 ? 0 : Number(Attr(entries[0], "t"), 0, 0);
            if (Value("initialization") is { } init)
            {
                AddSegment(segments, baseUri, Expand(init, id, bandwidth, number, start));
            }

            var beforeMedia = segments.Count;
            if (timeline is null)
            {
                var step = Number(Value("duration"), 0, 1);
                if (step == 0 || durationUnits is null)
                {
                    throw Malformed("SegmentTemplate için segment ve Period süreleri gerekli.");
                }

                Append(0, step, decimal.Ceiling(durationUnits.Value / step));
            }
            else
            {
                for (var index = 0; index < entries.Length; index++)
                {
                    var entry = entries[index];
                    start = Number(Attr(entry, "t"), start, 0);
                    var step = Number(Attr(entry, "d"), 0, 1);
                    if (step == 0)
                    {
                        throw Malformed("SegmentTimeline S öğesinde d gerekli.");
                    }

                    var repeat = Number(Attr(entry, "r"), 0, -1);
                    decimal count = (decimal)repeat + 1;
                    if (repeat == -1)
                    {
                        var end = index + 1 < entries.Length
                            ? Attr(entries[index + 1], "t") is { } next ? Number(next, 0, 0) : (decimal?)null
                            : durationUnits + offset;
                        if (end is null || end <= start)
                        {
                            throw Malformed("Açık uçlu SegmentTimeline tekrarı için geçerli bitiş zamanı gerekli.");
                        }

                        count = decimal.Ceiling((end.Value - start) / step);
                    }

                    Append(start, step, count);
                    if (index + 1 < entries.Length && Attr(entries[index + 1], "t") is null)
                    {
                        start = checked(start + step * (long)count);
                    }
                }
            }

            if (segments.Count == beforeMedia)
            {
                throw Malformed("DASH temsili medya segmenti içermiyor.");
            }

            void Append(long time, long step, decimal count)
            {
                if (count > MaxSegments - _segmentCount)
                {
                    throw TooLarge();
                }

                for (var i = 0; i < (int)count; i++)
                {
                    var currentNumber = checked(number + (segments.Count - beforeMedia));
                    AddSegment(segments, baseUri, Expand(media, id, bandwidth, currentNumber, checked(time + step * i)));
                }
            }
        }

        private void AddSegment(List<DashSegment> segments, Uri baseUri, string? path = null, DashByteRange? range = null)
        {
            if (++_segmentCount > MaxSegments)
            {
                throw TooLarge();
            }

            var uri = path is null ? baseUri : Resolve(baseUri, path);
            _uriCharacters += uri.AbsoluteUri.Length;
            if (_uriCharacters > 16L * 1024 * 1024)
            {
                throw TooLarge();
            }

            segments.Add(new DashSegment(uri, range));
        }
    }

    private static string Expand(string template, string id, long bandwidth, long number, long time)
    {
        if (template.Length > MaxUriLength)
        {
            throw TooLarge();
        }

        var output = new StringBuilder();
        var position = 0;
        while (position < template.Length)
        {
            var delimiter = template.IndexOf('$', position);
            if (delimiter < 0)
            {
                output.Append(template, position, template.Length - position);
                break;
            }

            output.Append(template, position, delimiter - position);
            var end = template.IndexOf('$', delimiter + 1);
            if (end < 0)
            {
                throw Malformed("SegmentTemplate belirteci kapanmamış.");
            }

            var token = template.AsSpan(delimiter + 1, end - delimiter - 1);
            if (token.IsEmpty)
            {
                output.Append('$');
            }
            else if (token.SequenceEqual("RepresentationID") && id.Length > 0)
            {
                output.Append(id);
            }
            else
            {
                var format = token.IndexOf('%');
                var name = format < 0 ? token : token[..format];
                var value = name switch
                {
                    "Number" => number,
                    "Bandwidth" => bandwidth,
                    "Time" => time,
                    _ => throw Malformed("SegmentTemplate belirteci geçersiz."),
                };
                var digits = 0;
                if (format >= 0)
                {
                    var specifier = token[format..];
                    if (specifier.Length < 4 || !specifier.StartsWith("%0", StringComparison.Ordinal) || specifier[^1] != 'd' ||
                        !int.TryParse(specifier[2..^1], NumberStyles.None, CultureInfo.InvariantCulture, out digits) || digits is < 1 or > 99)
                    {
                        throw Malformed("SegmentTemplate sayı biçimi geçersiz.");
                    }
                }

                output.Append(value.ToString($"D{digits}", CultureInfo.InvariantCulture));
            }

            if (output.Length > MaxUriLength)
            {
                throw TooLarge();
            }

            position = end + 1;
        }

        return output.ToString();
    }

    private static DashByteRange? Range(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var split = text.IndexOf('-');
        if (split < 1 || !long.TryParse(text.AsSpan(0, split), NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
            !long.TryParse(text.AsSpan(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var end) || end < start)
        {
            throw Malformed("DASH bayt aralığı geçersiz.");
        }

        return new DashByteRange(start, checked(end - start + 1));
    }

    private static int? Dimension(XElement representation, XElement adaptation, string name) =>
        (Attr(representation, name) ?? Attr(adaptation, name)) is { } value ? checked((int)Number(value, 0, 1)) : null;

    private static long Number(string? value, long fallback, long min) => value is null ? fallback :
        long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number >= min
            ? number : throw Malformed("DASH sayısal alanı geçersiz.");

    private static TimeSpan? Duration(XElement element, string name) => Attr(element, name) is { } value
        ? XmlConvert.ToTimeSpan(value) : null;

    private static string? TrackType(XElement element) => Attr(element, "contentType") ?? Attr(element, "mimeType")?.Split('/')[0];

    private static void CheckProtection(XElement element)
    {
        if (Child(element, "ContentProtection") is not null)
        {
            throw new DashException(DashErrorCode.EncryptionNotSupported, "DRM korumalı DASH içeriği desteklenmiyor.");
        }
    }

    private static XElement? InheritedChild(IEnumerable<XElement> levels, string name) =>
        levels.Select(level => Child(level, name)).FirstOrDefault(child => child is not null);

    private static string? Attr(XElement element, string name) => (string?)element.Attribute(name);
    private static XElement? Child(XElement element, string name) => element.Element(element.Name.Namespace + name);
    private static IEnumerable<XElement> Children(XElement element, string name) => element.Elements(element.Name.Namespace + name);

    private static (Uri Uri, bool HasBase) ResolveBase((Uri Uri, bool HasBase) current, XElement element) =>
        Child(element, "BaseURL") is { } next ? (Resolve(current.Uri, next.Value.Trim()), true) : current;

    private static Uri Resolve(Uri baseUri, string value) =>
        value.Length is > 0 and <= MaxUriLength && Uri.TryCreate(baseUri, value, out var uri) && IsHttpUri(uri)
            ? uri : throw Malformed("DASH kaynak adresi geçersiz.");

    internal static bool IsHttpUri(Uri? uri) => uri is { IsAbsoluteUri: true, UserInfo.Length: 0 } &&
        uri.Scheme is "http" or "https";

    internal static DashException TooLarge() => new(DashErrorCode.TooLarge, "MPD boyutu veya segment sayısı sınırı aşıldı.");

    private static DashException Malformed(string message) => new(DashErrorCode.Malformed, message);
}
