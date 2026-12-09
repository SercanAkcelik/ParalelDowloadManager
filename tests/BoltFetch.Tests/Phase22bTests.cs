using BoltFetch.Desktop.ViewModels;
using BoltFetch.Media;
using BoltFetch.Queue;
using BoltFetch.Telemetry;

namespace BoltFetch.Tests;

public sealed class Phase22bTests
{
    [Theory]
    [InlineData(8, "41% · 8 bağlantı")]
    [InlineData(1, "41% · 1 bağlantı")]
    [InlineData(0, "41% · 0 bağlantı")]
    public void Downloading_caption_shows_percent_and_active_connections(int connections, string expected)
    {
        var row = new DownloadItemViewModel(Item(DownloadState.Downloading));
        var captionChanged = false;
        row.PropertyChanged += (_, args) => captionChanged |= args.PropertyName == nameof(row.ProgressCaption);

        row.ApplyProgress(Progress(connections));

        Assert.Equal(expected, row.ProgressCaption);
        Assert.True(captionChanged);
    }

    [Theory]
    [InlineData(DownloadState.Starting, "41%")]
    [InlineData(DownloadState.Paused, "41%")]
    [InlineData(DownloadState.Failed, "41%")]
    [InlineData(DownloadState.Completed, "100%")]
    public void Other_states_keep_the_percentage_caption(DownloadState state, string expected)
    {
        var row = new DownloadItemViewModel(Item(DownloadState.Downloading));
        row.ApplyProgress(Progress(8));

        row.Update(Item(state));

        Assert.Equal(expected, row.ProgressCaption);
    }

    [Fact]
    public void Parts_use_byte_offsets_and_lengths_relative_to_the_whole_download()
    {
        var row = new DownloadItemViewModel(Item(DownloadState.Downloading));
        row.ApplyProgress(Progress(8) with
        {
            SegmentMap =
            [
                new(0, 300, 300, SegmentSnapshotState.Completed),
                new(300, 500, 110, SegmentSnapshotState.Active),
                new(800, 100, 0, SegmentSnapshotState.Pending),
                new(900, 100, 0, SegmentSnapshotState.Failed),
            ],
        });

        Assert.Collection(row.ProgressParts,
            part => Assert.Equal(new ProgressBarPart(0, 0.3, 0.3, false), part),
            part => Assert.Equal(new ProgressBarPart(0.3, 0.8, 0.41, false), part),
            part => Assert.Equal(new ProgressBarPart(0.8, 0.9, 0.8, false), part),
            part => Assert.Equal(new ProgressBarPart(0.9, 1, 0.9, true), part));
    }

    [Theory]
    [InlineData(DownloadState.Downloading, MediaKind.File, 1000L, 0.41)]
    [InlineData(DownloadState.Downloading, MediaKind.File, null, 0)]
    [InlineData(DownloadState.Downloading, MediaKind.Hls, 1000L, 0.41)]
    [InlineData(DownloadState.Downloading, MediaKind.Dash, 1000L, 0.41)]
    [InlineData(DownloadState.Downloading, MediaKind.YouTube, 1000L, 0.41)]
    [InlineData(DownloadState.Completed, MediaKind.File, null, 1)]
    public void Without_a_map_the_bar_has_one_part_based_on_percent(
        DownloadState state, MediaKind media, long? totalBytes, double fillEnd)
    {
        var row = new DownloadItemViewModel(Item(state) with { Media = media, TotalBytes = totalBytes });
        row.ApplyProgress(Progress(8) with { TotalBytes = totalBytes });

        Assert.Equal(new ProgressBarPart(0, 1, fillEnd, false), Assert.Single(row.ProgressParts));
    }

    [Fact]
    public void Equivalent_snapshots_keep_the_same_parts_and_skip_the_change_notification()
    {
        var row = new DownloadItemViewModel(Item(DownloadState.Downloading));
        var progress = Progress(8) with
        {
            SegmentMap = [new(0, 1000, 410, SegmentSnapshotState.Active)],
        };
        row.ApplyProgress(progress);
        var parts = row.ProgressParts;
        var notifications = 0;
        row.PropertyChanged += (_, args) => notifications += args.PropertyName == nameof(row.ProgressParts) ? 1 : 0;

        row.ApplyProgress(progress with { ActiveConnections = 1, SegmentMap = progress.SegmentMap.ToArray() });

        Assert.Same(parts, row.ProgressParts);
        Assert.Equal(0, notifications);
        Assert.Equal("41% · 1 bağlantı", row.ProgressCaption);

        row.ApplyProgress(progress with
        {
            SegmentMap = [new(0, 1000, 420, SegmentSnapshotState.Active)],
        });

        Assert.NotSame(parts, row.ProgressParts);
        Assert.Equal(1, notifications);
    }

    private static DownloadItem Item(DownloadState state) => new()
    {
        Id = Guid.NewGuid(),
        Url = new Uri("https://example.com/file.bin"),
        TargetFolder = ".",
        State = state,
        TotalBytes = 1000,
        PersistedBytes = 410,
    };

    private static DownloadProgress Progress(int connections) =>
        new(1000, 410, 410, 0, null, connections, default);
}
