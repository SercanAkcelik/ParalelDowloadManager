using System.IO;
using BoltFetch.Desktop.Services;
using BoltFetch.Media;
using BoltFetch.Queue;
using BoltFetch.Telemetry;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BoltFetch.Desktop.ViewModels;

/// <summary>Çubuk genişliğine oranlı parça başlangıcı, bitişi ve dolgunun bitişi.</summary>
public readonly record struct ProgressBarPart(double Start, double End, double FillEnd, bool IsFailed);

/// <summary>Bir kuyruk öğesinin satır görünümü. Tüm üyeler UI iş parçacığında güncellenir.</summary>
public sealed class DownloadItemViewModel : ObservableObject
{
    private DownloadItem _item;
    private DownloadProgress? _progress;
    private ProgressBarPart[] _progressParts;

    public DownloadItemViewModel(DownloadItem item)
    {
        _item = item;
        _progressParts = CalculateProgressParts();
    }

    public DownloadItem Item => _item;

    /// <summary>Canlı ilerleme (yalnız aktifken); ayrıntı paneli segment haritası ve sayaçlar için okur.</summary>
    public DownloadProgress? Progress => _progress;

    public Guid Id => _item.Id;

    public DownloadState State => _item.State;

    /// <summary>Canlı ilerleme yalnız bu durumlarda geçerlidir (geç gelen ilerleme yok sayılır).</summary>
    public bool AcceptsProgress => _item.State is DownloadState.Starting or DownloadState.Downloading;

    public string Name => GetName(_item);

    internal static string GetName(DownloadItem item) => item.FinalPath is { } path
        ? Path.GetFileName(path)
        : item.FileName ?? LastSegment(item.Url);

    public string Tooltip => _item.ErrorMessage is { Length: > 0 } error
        ? $"{_item.Url}\n{error}"
        : _item.Url.ToString();

    /// <summary>Geçmiş görünümü: bitiş tarihi (yerel saat); bilinmiyorsa "—".</summary>
    public string FinishedText => _item.FinishedAt is { } at ? at.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) : "—";

    /// <summary>Geçmiş sıralaması: bitiş zamanı (yoksa eklenme zamanı).</summary>
    public DateTimeOffset FinishedSortKey => _item.FinishedAt ?? _item.AddedAt;

    /// <summary>Geçmiş görünümü: dosyanın klasörü (nihai yol yoksa hedef klasör).</summary>
    public string FolderText => _item.FinalPath is { Length: > 0 } path && System.IO.Path.GetDirectoryName(path) is { Length: > 0 } dir ? dir : _item.TargetFolder;

    public string StatusText => Formatting.State(_item);

    public string StatusTooltip => _item.ErrorMessage
        ?? (_item.State == DownloadState.Downloading && _item.RestartReason == RestartReason.RangeLost
            ? "Sunucu kaldığı yerden devamı desteklemiyor; baştan indiriliyor."
            : _item.State == DownloadState.Downloading && _item.RestartReason == RestartReason.UserRequested
                ? "Baştan indiriliyor."
                : _item.CanResume == false ? "Sunucu devam etmeyi desteklemiyor; duraklatılırsa indirme baştan başlar." : StatusText);

    public bool IsFailed => _item.State == DownloadState.Failed;

    public bool IsPaused => _item.State is DownloadState.Paused or DownloadState.Pausing;

    public bool IsCompleted => _item.State == DownloadState.Completed;

    public bool CannotResume => _item.CanResume == false && _item.State is not DownloadState.Completed;

    public long? TotalBytes => _progress?.TotalBytes ?? _item.TotalBytes;

    /// <summary>HLS akışı: boyut segmentlerden tahmin edilir; tamamlanana kadar "~" ile gösterilir.</summary>
    public bool IsHls => _item.Media == MediaKind.Hls;

    /// <summary>DASH akışı (HLS ile aynı boyut gösterimi).</summary>
    public bool IsDash => _item.Media == MediaKind.Dash;

    /// <summary>YouTube videosu (yt-dlp süreci; boyut tahmindir).</summary>
    public bool IsYouTube => _item.Media == MediaKind.YouTube;

    /// <summary>HLS, DASH ya da YouTube.</summary>
    public bool IsStream => _item.Media != MediaKind.File;

    public string StreamBadge => _item.Media switch { MediaKind.Dash => "DASH", MediaKind.YouTube => "YouTube", _ => "HLS" };

    public string StreamBadgeTooltip => _item.Media switch
    {
        MediaKind.Dash => "DASH akışı: ses ve görüntü parçaları indirilip birleştirilir.",
        MediaKind.YouTube => "YouTube videosu: yt-dlp ile indirilir; ses ve görüntü gerekirse ffmpeg ile birleştirilir.",
        _ => "HLS akışı: segmentler indirilip birleştirilir.",
    };

    public string SizeText => IsStream && !IsCompleted
        ? TotalBytes is > 0 ? "~" + Formatting.Bytes(TotalBytes) : "akış"
        : Formatting.Bytes(TotalBytes);

    public double ReceivedBytes => AcceptsProgress && _progress is not null
        ? (TotalBytes is > 0 and var t ? Math.Min(_progress.ReceivedBytes, t) : _progress.ReceivedBytes)
        : _item.State == DownloadState.Completed ? TotalBytes ?? 0 : _item.PersistedBytes;

    public bool IsIndeterminate => _item.State is DownloadState.Starting or DownloadState.Downloading && TotalBytes is not > 0;

    public double Percent => IsCompleted
        ? 100
        : TotalBytes is > 0 and var total ? Math.Clamp(ReceivedBytes * 100.0 / total, 0, 100) : 0;

    public string PercentText => IsIndeterminate ? string.Empty : $"{Percent:0}%";

    public string ProgressCaption => State == DownloadState.Downloading
        ? (IsIndeterminate ? string.Empty : $"{Percent:0}% · ") + $"{_progress?.ActiveConnections ?? 0} bağlantı"
        : PercentText;

    public IReadOnlyList<ProgressBarPart> ProgressParts => _progressParts;

    public double BytesPerSecond => AcceptsProgress ? _progress?.BytesPerSecond ?? 0 : 0;

    public string SpeedText => AcceptsProgress ? Formatting.Speed(BytesPerSecond) : "—";

    public string EtaText => AcceptsProgress ? Formatting.Eta(_progress?.Eta) : "—";

    public string ConnectionsText => _item.State is DownloadState.Downloading or DownloadState.Starting
        ? $"{_progress?.ActiveConnections ?? 0}/{_item.GrantedConnections ?? _item.Connections}"
        : "—";

    /// <summary>Durum değişikliği: yeni anlık görüntü uygulanır; aktif değilse eski canlı ilerleme atılır.</summary>
    public void Update(DownloadItem item)
    {
        _item = item;
        if (!AcceptsProgress)
        {
            _progress = null;
        }

        RefreshProgressParts();
        OnPropertyChanged(string.Empty);
    }

    public void ApplyProgress(DownloadProgress progress)
    {
        if (!AcceptsProgress)
        {
            return;
        }

        _progress = progress;
        if (RefreshProgressParts())
        {
            OnPropertyChanged(nameof(ProgressParts));
        }

        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(ProgressCaption));
        OnPropertyChanged(nameof(IsIndeterminate));
        OnPropertyChanged(nameof(BytesPerSecond));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(EtaText));
        OnPropertyChanged(nameof(ConnectionsText));
    }

    private bool RefreshProgressParts()
    {
        var parts = CalculateProgressParts();
        if (parts.AsSpan().SequenceEqual(_progressParts))
        {
            return false;
        }

        _progressParts = parts;
        return true;
    }

    private ProgressBarPart[] CalculateProgressParts()
    {
        if (TotalBytes is not (> 0 and var total) || _progress?.SegmentMap is not { Count: > 0 } segments)
        {
            return [new(0, 1, Percent / 100, false)];
        }

        var parts = new ProgressBarPart[segments.Count];
        for (var i = 0; i < parts.Length; i++)
        {
            var segment = segments[i];
            var start = Math.Clamp(segment.Start, 0, total);
            var length = Math.Clamp(segment.Length, 0, total - start);
            var done = Math.Clamp(segment.Done, 0, length);
            parts[i] = new ProgressBarPart(
                (double)start / total,
                (double)(start + length) / total,
                (double)(start + done) / total,
                segment.State == SegmentSnapshotState.Failed);
        }

        return parts;
    }

    private static string LastSegment(Uri uri)
    {
        var segment = uri.Segments.Length > 0 ? uri.Segments[^1].Trim('/') : string.Empty;
        if (segment.Length == 0)
        {
            return uri.Host;
        }

        try
        {
            return Uri.UnescapeDataString(segment);
        }
        catch (UriFormatException)
        {
            return segment;
        }
    }
}
