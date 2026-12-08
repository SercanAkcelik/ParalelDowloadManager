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

        var selected = candidates.FirstOrDefault()
            ?? throw new HlsException(HlsErrorCode.NoMatchingVariant, "Yükseklik sınırına uyan HLS varyantı bulunamadı.");
        if (selected.AudioGroup is { } group && master.Renditions.Any(rendition =>
            rendition.Type == HlsRenditionType.Audio && rendition.GroupId == group && rendition.Uri is not null))
        {
            throw new HlsException(HlsErrorCode.SeparateAudioRequiresMuxer, "Ayrı ses akışı için birleştirici gerekli.");
        }

        return selected;
    }
}
