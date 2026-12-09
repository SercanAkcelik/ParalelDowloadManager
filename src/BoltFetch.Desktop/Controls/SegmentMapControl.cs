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

    private static readonly DependencyProperty TrackBrushProperty = RegisterBrush("TrackBrush");
    private static readonly DependencyProperty PendingBrushProperty = RegisterBrush("PendingBrush");
    private static readonly DependencyProperty ActiveBrushProperty = RegisterBrush("ActiveBrush");
    private static readonly DependencyProperty CompletedBrushProperty = RegisterBrush("CompletedBrush");
    private static readonly DependencyProperty FailedBrushProperty = RegisterBrush("FailedBrush");
    private static readonly DependencyProperty SeparatorBrushProperty = RegisterBrush("SeparatorBrush");
    private static readonly DependencyProperty BorderBrushProperty = RegisterBrush("BorderBrush");

    public SegmentMapControl()
    {
        SetResourceReference(TrackBrushProperty, "SegmentMapTrackBrush");
        SetResourceReference(PendingBrushProperty, "SegmentMapPendingBrush");
        SetResourceReference(ActiveBrushProperty, "SegmentMapActiveBrush");
        SetResourceReference(CompletedBrushProperty, "SegmentMapCompletedBrush");
        SetResourceReference(FailedBrushProperty, "SegmentMapFailedBrush");
        SetResourceReference(SeparatorBrushProperty, "SegmentMapSeparatorBrush");
        SetResourceReference(BorderBrushProperty, "SegmentMapBorderBrush");
    }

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

        var borderPen = new Pen((Brush?)GetValue(BorderBrushProperty), 1);
        dc.DrawRectangle((Brush?)GetValue(TrackBrushProperty), borderPen,
            new Rect(0.5, 0.5, Math.Max(0, width - 1), Math.Max(0, height - 1)));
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
        var separatorPen = new Pen((Brush?)GetValue(SeparatorBrushProperty), 1);
        var failedBrush = (Brush?)GetValue(FailedBrushProperty);
        foreach (var s in segments)
        {
            var x = s.Start * scale;
            var w = s.Length * scale;
            if (s.Done > 0)
            {
                var fillWidth = Math.Max(1, w * Math.Min(1.0, (double)s.Done / s.Length));
                dc.DrawRectangle(BrushFor(s.State), null, new Rect(x, 1, Math.Min(fillWidth, width - x), height - 2));
            }
            else if (s.State is SegmentSnapshotState.Failed)
            {
                dc.DrawRectangle(failedBrush, null, new Rect(x, height - 4, Math.Min(Math.Max(1, w), width - x), 3));
            }

            if (x > 0.5)
            {
                dc.DrawLine(separatorPen, new Point(x, 1), new Point(x, height - 1));
            }
        }
    }

    private Brush? BrushFor(SegmentSnapshotState state) => (Brush?)GetValue(state switch
    {
        SegmentSnapshotState.Active => ActiveBrushProperty,
        SegmentSnapshotState.Completed => CompletedBrushProperty,
        SegmentSnapshotState.Failed => FailedBrushProperty,
        _ => PendingBrushProperty,
    });

    private static DependencyProperty RegisterBrush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(SegmentMapControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
