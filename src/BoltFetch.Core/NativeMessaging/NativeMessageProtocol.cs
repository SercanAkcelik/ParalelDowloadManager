using System.Buffers.Binary;
using System.Text.Json;
using BoltFetch.Ipc;

namespace BoltFetch.NativeMessaging;

/// <summary>Native messaging çerçevesi/mesajı geçersiz. Mesajlar alan DEĞERLERİNİ (cookie/referer/URL) içermez.</summary>
public sealed class NativeMessageException(string message) : Exception(message);

/// <summary>Tarayıcıdan gelen doğrulanmış indirme isteği.</summary>
public sealed record NativeHostRequest(Uri Url, bool Start, CaptureOptions? Capture)
{
    /// <summary>Cookie yazdırılmaz.</summary>
    public override string ToString() => "NativeHostRequest";
}

/// <summary>
/// Chrome/Edge native messaging: 4 bayt little-endian uzunluk + UTF-8 JSON. Gelen sınır 64 KiB.
/// İstek <c>{ v:1, url, referer?, cookie?, fileName?, start }</c>; yanıt her zaman <c>{ ok, error? }</c>.
/// Ham <see cref="Stream"/> kullanılır (Console.In/Out yok).
/// </summary>
public static class NativeMessageProtocol
{
    public const int MaxIncomingBytes = 64 * 1024;
    public const int CurrentVersion = 1;

    /// <summary>
    /// Bir çerçeve okur. İlk bayttan önce EOF (tarayıcı kapattı) → null. Uzunluk ≤0 ya da sınırı aşıyorsa gövde OKUNMAZ ve
    /// <see cref="NativeMessageException"/> fırlar; önek/gövde kesilirse de.
    /// </summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var prefix = new byte[4];
        var read = 0;
        while (read < prefix.Length)
        {
            var n = await input.ReadAsync(prefix.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0)
                {
                    return null;
                }

                throw new NativeMessageException("Mesaj kesildi (uzunluk öneki).");
            }

            read += n;
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is <= 0 or > MaxIncomingBytes)
        {
            throw new NativeMessageException("Geçersiz ya da çok büyük mesaj uzunluğu.");
        }

        var body = new byte[length];
        try
        {
            await input.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            throw new NativeMessageException("Mesaj kesildi (gövde).");
        }

        return body;
    }

    /// <summary>Gövdeyi doğrular. Şema dışı her şey (tür, eksik/uzun alan, ftp URL, CRLF cookie…) <see cref="NativeMessageException"/>.</summary>
    public static NativeHostRequest ParseRequest(ReadOnlySpan<byte> body)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException)
        {
            throw new NativeMessageException("Geçersiz JSON."); // JsonException.Message girdiden parça içerebilir
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new NativeMessageException("Mesaj bir nesne olmalı.");
            }

            long version = 0;
            string? url = null, referer = null, cookie = null, fileName = null;
            var start = false;
            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "v":
                        if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt64(out version))
                        {
                            throw new NativeMessageException("v bir sayı olmalı.");
                        }

                        break;
                    case "url":
                        url = ReadString(property, "url");
                        break;
                    case "referer":
                        referer = ReadString(property, "referer");
                        break;
                    case "cookie":
                        cookie = ReadString(property, "cookie");
                        break;
                    case "fileName":
                        fileName = ReadString(property, "fileName");
                        break;
                    case "start":
                        if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            throw new NativeMessageException("start true/false olmalı.");
                        }

                        start = property.Value.GetBoolean();
                        break;
                }
            }

            if (version != CurrentVersion)
            {
                throw new NativeMessageException("Desteklenmeyen sürüm.");
            }

            if (!UrlValidator.TryValidate(url, out var uri, out var urlError))
            {
                throw new NativeMessageException(urlError);
            }

            if (!CaptureValidator.TryValidate(referer, cookie, fileName, out var capture, out var captureError))
            {
                throw new NativeMessageException(captureError);
            }

            return new NativeHostRequest(uri, start, CaptureValidator.MarkFromBrowser(capture)); // native mesaj her zaman tarayıcı uzantısından gelir
        }
    }

    private static string? ReadString(JsonProperty property, string name)
    {
        return property.Value.ValueKind switch
        {
            JsonValueKind.String => property.Value.GetString(),
            JsonValueKind.Null => null,
            _ => throw new NativeMessageException($"{name} metin olmalı."),
        };
    }

    /// <summary>Yanıt gövdesi (çerçevesiz): <c>{"ok":true}</c> ya da <c>{"ok":false,"error":"..."}</c>.</summary>
    public static byte[] BuildResponse(bool ok, string? error = null)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean("ok", ok);
            if (!ok)
            {
                writer.WriteString("error", error ?? "Bilinmeyen hata.");
            }

            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    /// <summary>Tek yanıt çerçevesi yazar ve boşaltır. stdout'a bunun dışında hiçbir şey yazılmaz.</summary>
    public static async Task WriteResponseAsync(Stream output, bool ok, string? error = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        var body = BuildResponse(ok, error);
        var frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
        body.CopyTo(frame, 4);
        await output.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
