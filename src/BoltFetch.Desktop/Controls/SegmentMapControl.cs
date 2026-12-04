using System.Windows;
using System.Windows.Media;
using BoltFetch.Telemetry;

namespace BoltFetch.Desktop.Controls;

/// <summary>
/// Segment haritası şeridi: her giriş toplam boyuta oranlı genişlikte, <c>Done</c> oranı kadar dolu çizilir (durum rengine göre).
/// Tek <see cref="OnRender"/> ile en çok ~128 dikdörtgen çizer; öğe başına görsel nesne yoktur.
/// </summary>
public sealed class SegmentMapControl : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<SegmentSnapshot>), typeof(SegmentMapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush TrackBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)));
    private static readonly Brush PendingBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x93, 0xC5, 0xFD)));
    private static readonly Brush ActiveBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly Brush CompletedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)));
    private static readonly Brush FailedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)));
    private static readonly Pen SeparatorPen = FreezePen(new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), 1));
    private static readonly Pen BorderPen = FreezePen(new Pen(new SolidColorBrush(Color.FromRgb(0xC7, 0xCC, 0xD1)), 1));

    public IReadOnlyList<SegmentSnapshot>? Segments
    {
        get => (IReadOnlyList<SegmentSnapshot>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        dc.DrawRectangle(TrackBrush, BorderPen, new Rect(0.5, 0.5, Math.Max(0, width - 1), Math.Max(0, height - 1)));
        if (Segments is not { Count: > 0 } segments)
        {
            return;
        }

        long total = 0;
        foreach (var s in segments)
        {
            total += s.Length;
        }

        if (total <= 0)
        {
            return;
        }

        var scale = width / total;
        foreach (var s in segments)
        {
            var x = s.Start * scale;
            var w = s.Length * scale;
            if (s.Done > 0)
            {
                var fillWidth = Math.Max(1, w * Math.Min(1.0, (double)s.Done / s.Length));
                dc.DrawRectangle(BrushFor(s.State, done: true), null, new Rect(x, 1, Math.Min(fillWidth, width - x), height - 2));
            }
            else if (s.State is SegmentSnapshotState.Failed)
            {
                dc.DrawRectangle(FailedBrush, null, new Rect(x, height - 4, Math.Min(Math.Max(1, w), width - x), 3));
            }

            if (x > 0.5)
            {
                dc.DrawLine(SeparatorPen, new Point(x, 1), new Point(x, height - 1));
            }
        }
    }

    private static Brush BrushFor(SegmentSnapshotState state, bool done) => state switch
    {
        SegmentSnapshotState.Active => ActiveBrush,
        SegmentSnapshotState.Completed => CompletedBrush,
        SegmentSnapshotState.Failed => FailedBrush,
        _ => done ? PendingBrush : TrackBrush,
    };

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Pen FreezePen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
}
