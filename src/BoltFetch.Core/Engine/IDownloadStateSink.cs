using BoltFetch.Models;

namespace BoltFetch.Engine;

/// <summary>Anlık görüntünün neden alındığı.</summary>
public enum DownloadOutcome
{
    /// <summary>İndirme sürerken periyodik görüntü.</summary>
    Periodic,

    /// <summary>Tüm segmentler tamamlandı (taşıma/hash henüz yapılmadı).</summary>
    Completed,

    /// <summary>Kullanıcı iptali; worker tamponları yazıldı, devam edilebilir.</summary>
    Cancelled,

    /// <summary>Hata ile durdu; <c>errorCode</c> dolu. RemoteFileChanged ise journal geçersiz sayılmalıdır (K4).</summary>
    Failed,
}

/// <summary>
/// Faz 5 (ResumeJournal) genişletme noktası. Motor periyodik olarak ve bitişte segmentlerin yalnız
/// PersistedOffset içeren anlık görüntüsünü verir (K1: değerler diske ZATEN yazılmıştır, write-before-journal).
/// </summary>
public interface IDownloadStateSink
{
    /// <param name="segments">Start sırasıyla segmentler (Start, End, PersistedOffset).</param>
    /// <param name="outcome">Periodic dışındaki değerler, tüm worker'lar durduktan sonraki SON görüntüyü işaretler.</param>
    /// <param name="errorCode">outcome == Failed iken hata kodu.</param>
    ValueTask SnapshotAsync(
        IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken);
}

public sealed class NullDownloadStateSink : IDownloadStateSink
{
    public static NullDownloadStateSink Instance { get; } = new();

    public ValueTask SnapshotAsync(
        IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;
}

/// <summary>Anlık görüntüyü sırayla birden çok sink'e iletir (journal + kullanıcı sink'i).</summary>
internal sealed class CompositeStateSink(IDownloadStateSink first, IDownloadStateSink second) : IDownloadStateSink
{
    public async ValueTask SnapshotAsync(
        IReadOnlyList<SegmentRecord> segments, DownloadOutcome outcome, BoltFetchErrorCode? errorCode, CancellationToken cancellationToken)
    {
        await first.SnapshotAsync(segments, outcome, errorCode, cancellationToken).ConfigureAwait(false);
        await second.SnapshotAsync(segments, outcome, errorCode, cancellationToken).ConfigureAwait(false);
    }
}
