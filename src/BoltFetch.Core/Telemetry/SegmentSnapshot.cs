namespace BoltFetch.Telemetry;

/// <summary>Segment haritası girişinin durumu (arayüz için; <see cref="Engine.SegmentState"/>'in sadeleştirilmişi).</summary>
public enum SegmentSnapshotState
{
    Pending = 0,
    Active,
    Completed,
    Failed,
}

/// <summary>
/// Segment haritasının bir girişi: [Start, Start+Length) aralığı ve bunun diske yazılmış (<paramref name="Done"/>) baytı.
/// Çok sayıda segment varsa bitişik segmentler tek girişte birleştirilir (<see cref="DownloadProgress.SegmentMap"/>).
/// </summary>
public readonly record struct SegmentSnapshot(long Start, long Length, long Done, SegmentSnapshotState State);
