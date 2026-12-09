using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BoltFetch.Desktop.ViewModels;

namespace BoltFetch.Desktop.Controls;

/// <summary>İndirme satırının parça çubuğunu tek görselde çizer.</summary>
public sealed class SegmentBar : Control
{
    public static readonly DependencyProperty PartsProperty = DependencyProperty.Register(
        nameof(Parts), typeof(IReadOnlyList<ProgressBarPart>), typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FailureBrushProperty = DependencyProperty.Register(
        nameof(FailureBrush), typeof(Brush), typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty SeparatorBrushProperty = DependencyProperty.Register(
        "SeparatorBrush", typeof(Brush), typeof(SegmentBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    static SegmentBar()
    {
        BackgroundProperty.OverrideMetadata(typeof(SegmentBar),
            new FrameworkPropertyMetadata(BackgroundProperty.GetMetadata(typeof(Control)).DefaultValue, FrameworkPropertyMetadataOptions.AffectsRender));
        ForegroundProperty.OverrideMetadata(typeof(SegmentBar),
            new FrameworkPropertyMetadata(ForegroundProperty.GetMetadata(typeof(Control)).DefaultValue, FrameworkPropertyMetadataOptions.AffectsRender));
    }

    public SegmentBar() => SetResourceReference(SeparatorBrushProperty, "SurfaceBrush");

    public IReadOnlyList<ProgressBarPart>? Parts
    {
        get => (IReadOnlyList<ProgressBarPart>?)GetValue(PartsProperty);
        set => SetValue(PartsProperty, value);
    }

    public Brush? FailureBrush
    {
        get => (Brush?)GetValue(FailureBrushProperty);
        set => SetValue(FailureBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var bounds = new Rect(0, 0, width, height);
        var radius = Math.Min(2, Math.Min(width, height) / 2);
        drawingContext.DrawRoundedRectangle(Background, null, bounds, radius, radius);
        if (Parts is not { Count: > 0 } parts)
        {
            return;
        }

        drawingContext.PushClip(new RectangleGeometry(bounds, radius, radius));
        var pixelWidth = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
        var separatorBrush = (Brush?)GetValue(SeparatorBrushProperty);
        foreach (var part in parts)
        {
            var start = part.Start * width;
            var fillWidth = (part.FillEnd - part.Start) * width;
            if (fillWidth > 0)
            {
                var brush = part.IsFailed ? FailureBrush : Foreground;
                drawingContext.DrawRectangle(brush, null, new Rect(start, 0, fillWidth, height));
            }
            else if (part.IsFailed)
            {
                var markerHeight = Math.Min(2, height);
                drawingContext.DrawRectangle(FailureBrush, null,
                    new Rect(start, height - markerHeight, (part.End - part.Start) * width, markerHeight));
            }

            if (part.Start > 0 && part.End > part.Start)
            {
                var separator = Math.Round(start / pixelWidth) * pixelWidth - pixelWidth;
                drawingContext.DrawRectangle(separatorBrush, null, new Rect(separator, 0, pixelWidth, height));
            }
        }

        drawingContext.Pop();
    }
}
