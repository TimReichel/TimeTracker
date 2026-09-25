using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;

namespace TimeTracker.UI.Controls;

/// <summary>
/// Ringdiagramm, selbst gezeichnet (keine Chart-Bibliothek nötig). Segmente bekommen einen kleinen
/// Winkelabstand, damit benachbarte Farben klar getrennt bleiben.
/// </summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemsSourceChanged));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(DonutChart),
        new FrameworkPropertyMetadata(22.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(DonutChart),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (DonutChart)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
            oldCollection.CollectionChanged -= chart.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newCollection)
            newCollection.CollectionChanged += chart.OnCollectionChanged;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
            return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var outer = size / 2;
        var inner = Math.Max(outer - Thickness, 1);

        dc.DrawGeometry(TrackBrush, null, Ring(center, outer, inner));

        var slices = ItemsSource?.OfType<ChartSlice>().Where(s => s.Value > 0).ToList() ?? [];
        var total = slices.Sum(s => s.Value);
        if (total <= 0)
            return;

        if (slices.Count == 1)
        {
            dc.DrawGeometry(slices[0].Brush, null, Ring(center, outer, inner));
            return;
        }

        const double gapDegrees = 1.6;
        var angle = -90.0;
        foreach (var slice in slices)
        {
            var sweep = slice.Value / total * 360;
            var visibleSweep = sweep - gapDegrees;
            if (visibleSweep > 0.2)
                dc.DrawGeometry(slice.Brush, null, Segment(center, outer, inner, angle + gapDegrees / 2, visibleSweep));
            angle += sweep;
        }
    }

    private static Geometry Ring(Point center, double outer, double inner) =>
        new CombinedGeometry(GeometryCombineMode.Exclude,
            new EllipseGeometry(center, outer, outer),
            new EllipseGeometry(center, inner, inner));

    private static Geometry Segment(Point c, double outer, double inner, double startDeg, double sweepDeg)
    {
        var endDeg = startDeg + sweepDeg;
        var large = sweepDeg > 180;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(PointAt(c, outer, startDeg), isFilled: true, isClosed: true);
            ctx.ArcTo(PointAt(c, outer, endDeg), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true, true);
            ctx.LineTo(PointAt(c, inner, endDeg), true, true);
            ctx.ArcTo(PointAt(c, inner, startDeg), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    private static Point PointAt(Point c, double r, double deg)
    {
        var rad = deg * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }
}
