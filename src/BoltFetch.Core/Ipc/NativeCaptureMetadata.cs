using System.Text.Json;

namespace BoltFetch.Ipc;

/// <summary>Tarayıcının native mesajındaki isteğe bağlı yenileme ve akış türü alanları.</summary>
public readonly record struct NativeCaptureMetadata(bool Refresh, long? TotalBytes, global::BoltFetch.Media.MediaKind? Media = null)
{
    public override string ToString() => nameof(NativeCaptureMetadata);

    public static bool TryParse(ReadOnlyMemory<byte> body, out NativeCaptureMetadata metadata, out string error)
    {
        metadata = default;
        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Mesaj bir nesne olmalı.";
                return false;
            }

            var refresh = false;
            long? size = null;
            global::BoltFetch.Media.MediaKind? mediaKind = null;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.NameEquals("refresh"))
                {
                    if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        error = "refresh true/false olmalı.";
                        return false;
                    }

                    refresh = property.Value.GetBoolean();
                }
                else if (property.NameEquals("media"))
                {
                    if (property.Value.ValueKind == JsonValueKind.String
                        && global::BoltFetch.Media.MediaDetector.TryParseHint(property.Value.GetString(), out var parsedKind))
                    {
                        mediaKind = parsedKind;
                    }
                    else if (property.Value.ValueKind != JsonValueKind.Null)
                    {
                        error = "media yalnız \"hls\", \"dash\" ya da \"youtube\" olabilir.";
                        return false;
                    }
                }
                else if (property.NameEquals("size"))
                {
                    if (property.Value.ValueKind == JsonValueKind.Null)
                    {
                        size = null;
                    }
                    else if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var bytes) && bytes > 0)
                    {
                        size = bytes;
                    }
                    else
                    {
                        error = "İndirme boyutu sıfırdan büyük bir tam sayı olmalı.";
                        return false;
                    }
                }
            }

            metadata = new NativeCaptureMetadata(refresh, size, mediaKind);
            error = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            error = "Geçersiz JSON.";
            return false;
        }
    }
}
