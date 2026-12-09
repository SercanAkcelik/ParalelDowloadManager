using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BoltFetch.Ipc;

/// <summary>Geçersiz ya da sınırı aşan IPC mesajı.</summary>
public sealed class IpcProtocolException(string message) : Exception(message);

/// <summary>
/// Çerçeve: 4 bayt little-endian uzunluk + UTF-8 JSON gövde (sert sınır 64 KiB).
/// Gövde: <c>{ "v": 1, "kind": "show" | "add", "url"?, "start", "referer"?, "cookie"?, "fileName"?, "refresh"?, "size"?, "media"?: "hls" | "dash" | "youtube" }</c>. Yanıt: 1 bayt (0 kabul, 1 red).
/// </summary>
public static class IpcProtocol
{
    public const int MaxMessageBytes = 64 * 1024;
    public const int CurrentVersion = 1;
    public const byte Accepted = 0;
    public const byte Rejected = 1;

    public static async Task WriteMessageAsync(Stream stream, CommandLineRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(request);
        var wire = request.Kind switch
        {
            CommandKind.Show => new WireMessage { V = CurrentVersion, Kind = "show" },
            CommandKind.Add when request.Url is not null =>
                new WireMessage
                {
                    V = CurrentVersion,
                    Kind = "add",
                    Url = request.Url.AbsoluteUri,
                    Start = request.Start,
                    Referer = request.Capture?.Referer?.AbsoluteUri,
                    Cookie = request.Capture?.Cookie,
                    FileName = request.Capture?.FileName,
                    Refresh = request.Capture?.Refresh ?? false,
                    Browser = request.Capture?.FromBrowser ?? false,
                    Size = request.Capture?.TotalBytes,
                    Media = global::BoltFetch.Media.MediaDetector.ToHint(request.Capture?.Media),
                },
            _ => throw new ArgumentException("Yalnız Show veya URL'li Add gönderilebilir.", nameof(request)),
        };
        var body = JsonSerializer.SerializeToUtf8Bytes(wire, IpcJsonContext.Default.WireMessage);
        if (body.Length > MaxMessageBytes)
        {
            throw new IpcProtocolException("Mesaj 64 KiB sınırını aşıyor.");
        }

        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Bir mesaj okur ve doğrular; geçersizse <see cref="IpcProtocolException"/> fırlatır (büyük gövde okunmaz).</summary>
    public static async Task<CommandLineRequest> ReadMessageAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var prefix = new byte[4];
        await ReadExactAsync(stream, prefix, "uzunluk öneki", cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is <= 0 or > MaxMessageBytes)
        {
            throw new IpcProtocolException($"Geçersiz mesaj uzunluğu: {length}.");
        }

        var body = new byte[length];
        await ReadExactAsync(stream, body, "gövde", cancellationToken).ConfigureAwait(false);
        return Parse(body);
    }

    internal static CommandLineRequest Parse(ReadOnlySpan<byte> body)
    {
        WireMessage? wire;
        try
        {
            wire = JsonSerializer.Deserialize(body, IpcJsonContext.Default.WireMessage);
        }
        catch (JsonException)
        {
            throw new IpcProtocolException("Geçersiz JSON."); // ex.Message girdiden parça içerebilir (cookie sızmasın)
        }

        if (wire is null)
        {
            throw new IpcProtocolException("Boş mesaj.");
        }

        if (wire.V != CurrentVersion)
        {
            throw new IpcProtocolException($"Desteklenmeyen sürüm: {wire.V}.");
        }

        switch (wire.Kind)
        {
            case "show":
                return CommandLineRequest.Show;
            case "add":
                if (!UrlValidator.TryValidate(wire.Url, out var uri, out var error))
                {
                    throw new IpcProtocolException(error);
                }

                if (!CaptureValidator.TryValidate(wire.Referer, wire.Cookie, wire.FileName, out var capture, out var captureError, wire.Refresh, wire.Size, wire.Media))
                {
                    throw new IpcProtocolException(captureError); // hata metni alan değerlerini içermez
                }

                if (capture?.Media == global::BoltFetch.Media.MediaKind.YouTube && !global::BoltFetch.Media.MediaDetector.IsYouTubeUrl(uri))
                {
                    throw new IpcProtocolException("media \"youtube\" yalnız bir YouTube video adresiyle kullanılabilir.");
                }

                if (wire.Browser)
                {
                    capture = CaptureValidator.MarkFromBrowser(capture);
                }

                return new CommandLineRequest(CommandKind.Add, uri, wire.Start, Capture: capture);
            default:
                throw new IpcProtocolException("Bilinmeyen kind.");
        }
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, string what, CancellationToken cancellationToken)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            throw new IpcProtocolException($"Mesaj kesildi ({what}).");
        }
    }
}

internal sealed class WireMessage
{
    public int V { get; set; }

    public string? Kind { get; set; }

    public string? Url { get; set; }

    public bool Start { get; set; }

    public string? Referer { get; set; }

    public string? Cookie { get; set; }

    public string? FileName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Refresh { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Browser { get; set; }

    public long? Size { get; set; }

    public string? Media { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WireMessage))]
internal sealed partial class IpcJsonContext : JsonSerializerContext;
