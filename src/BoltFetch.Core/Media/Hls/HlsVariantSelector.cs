namespace BoltFetch.Media.Hls;

public static class HlsVariantSelector
{
    public static IReadOnlyList<HlsVariantInfo> ListVariants(HlsPlaylist playlist) =>
        playlist is HlsMasterPlaylist master ? master.Variants : [];

    public static HlsVariantInfo Select(HlsMasterPlaylist master, int? maxHeight = null)
    {
        ArgumentNullException.ThrowIfNull(master);
        if (maxHeight is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxHeight));
        }

        var candidates = master.Variants.AsEnumerable();
        if (maxHeight is { } limit)
        {
            candidates = candidates.Where(variant => variant.Height <= limit)
                .OrderByDescending(variant => variant.Height).ThenByDescending(variant => variant.Bandwidth);
        }
        else
        {
            candidates = candidates.OrderByDescending(variant => variant.Bandwidth);
        }

        return candidates.FirstOrDefault()
            ?? throw new HlsException(HlsErrorCode.NoMatchingVariant, "Yükseklik sınırına uyan HLS varyantı bulunamadı.");
    }

    /// <summary>
    /// Varyantın ses grubunda ayrı (kendi adresi olan) bir ses akışı varsa onu döner: varsayılan olan, yoksa ilki. Ses görüntü akışında
    /// gömülüyse (ayrı akış yok) null.
    /// </summary>
    public static HlsRendition? SelectSeparateAudio(HlsMasterPlaylist master, HlsVariantInfo variant)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentNullException.ThrowIfNull(variant);
        if (variant.AudioGroup is not { } group)
        {
            return null;
        }

        var audio = master.Renditions
            .Where(rendition => rendition.Type == HlsRenditionType.Audio && rendition.GroupId == group && rendition.Uri is not null)
            .ToArray();
        return audio.FirstOrDefault(static rendition => rendition.IsDefault) ?? audio.FirstOrDefault();
    }
}
