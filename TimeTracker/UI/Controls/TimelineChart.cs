using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TimeTracker.UI.Controls;

/// <summary>Ein Block im <see cref="TimelineChart"/> (Minuten ab Mitternacht).</summary>
public sealed record TimelineSegment(double StartMinutes, double EndMinutes, Brush Brush, string ToolTip);

/// <summary>
/// Tagesverlauf als eine horizontale Spur: farbige Blöcke je Kategorie, darunter eine Stundenachse.
/// Der sichtbare Ausschnitt passt sich an die Daten an (volle Stunden rund um den ersten und letzten
/// Block), damit ein typischer Arbeitstag die Breite füllt statt in 24 h zu verschwinden.
/// </summary>
public sealed class TimelineChart : FrameworkElement
{
    private const double TrackHeight = 36;
    private const double AxisHeight = 22;
    private const double MinSegmentWidth = 1.5;

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<TimelineSegment>), typeof(TimelineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    // Von Hand geöffnet und mitgeführt (statt ToolTipService), weil der Inhalt vom Block unter der Maus abhängt.
    private readonly ToolTip _toolTip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };

    public TimelineChart()
    {
        _toolTip.PlacementTarget = this;
        Background = System.Windows.Media.Brushes.Transparent;
    }

    /// <summary>Nur damit die ganze Fläche Mausereignisse bekommt.</summary>
    public Brush Background { get; }

    public IReadOnlyList<TimelineSegment>? Segments
    {
        get => (IReadOnlyList<TimelineSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, TrackHeight + AxisHeight);

    /// <summary>Sichtbarer Bereich in ganzen Stunden (mindestens 4 h breit).</summary>
    private (int From, int To) VisibleHours()
    {
        var segments = Segments;
        if (segments is null || segments.Count == 0)
            return (8, 18);

        var from = (int)Math.Floor(segments.Min(s => s.StartMinutes) / 60);
        var to = (int)Math.Ceiling(segments.Max(s => s.EndMinutes) / 60);
        while (to - from < 4)
        {
            if (from > 0) from--;
            if (to - from < 4 && to < 24) to++;
            if (from == 0 && to == 24) break;
        }
        return (Math.Max(0, from), Math.Min(24, to));
    }

    private double X(double minutes, (int From, int To) hours) =>
        (minutes - hours.From * 60) / ((hours.To - hours.From) * 60) * ActualWidth;

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        if (width <= 0)
            return;

        var hours = VisibleHours();
        var track = Brush("ControlFillColorSecondaryBrush", Brushes.LightGray);
        var grid = Brush("DividerStrokeColorDefaultBrush", Brushes.Gray);
        var text = Brush("TextFillColorSecondaryBrush", Brushes.Gray);

        dc.DrawRectangle(Background, null, new Rect(0, 0, width, TrackHeight + AxisHeight)); // Treffer-Fläche
        dc.DrawRoundedRectangle(track, null, new Rect(0, 0, width, TrackHeight), 6, 6);

        // Blöcke, auf die Spur zugeschnitten
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, TrackHeight), 6, 6));
        foreach (var segment in Segments ?? [])
        {
            var x1 = Math.Max(0, X(segment.StartMinutes, hours));
            var x2 = Math.Min(width, X(segment.EndMinutes, hours));
            if (x2 <= 0 || x1 >= width)
                continue;
            dc.DrawRectangle(segment.Brush, null, new Rect(x1, 0, Math.Max(x2 - x1, MinSegmentWidth), TrackHeight));
        }
        dc.Pop();

        // Stundenachse: Striche an jeder Stunde, Beschriftung je nach Platz jede 1/2/3 Stunden
        var span = hours.To - hours.From;
        var pixelsPerHour = width / span;
        var labelEvery = pixelsPerHour >= 44 ? 1 : pixelsPerHour >= 22 ? 2 : 3;
        var pen = new Pen(grid, 1);
        pen.Freeze();
        var typeface = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (var hour = hours.From; hour <= hours.To; hour++)
        {
            var x = Math.Round(X(hour * 60, hours)) + 0.5;
            dc.DrawLine(pen, new Point(x, TrackHeight + 2), new Point(x, TrackHeight + 6));
            if ((hour - hours.From) % labelEvery != 0)
                continue;

            var label = new FormattedText($"{hour:00}:00", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, text, dpi);
            var lx = Math.Clamp(x - label.Width / 2, 0, width - label.Width);
            dc.DrawText(label, new Point(lx, TrackHeight + 7));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        var segment = position.Y <= TrackHeight ? SegmentAt(position.X) : null;
        if (segment is null)
        {
            _toolTip.IsOpen = false;
            return;
        }

        if (!Equals(_toolTip.Content, segment.ToolTip))
            _toolTip.Content = segment.ToolTip;
        _toolTip.HorizontalOffset = position.X + 12;
        _toolTip.VerticalOffset = position.Y + 18;
        _toolTip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _toolTip.IsOpen = false;
    }

    /// <summary>Block unter der Maus; bei sehr schmalen Blöcken der nächste in 3 px Umkreis.</summary>
    public TimelineSegment? SegmentAt(double x)
    {
        var hours = VisibleHours();
        TimelineSegment? best = null;
        var bestDistance = 3.0;
        foreach (var segment in Segments ?? [])
        {
            var x1 = X(segment.StartMinutes, hours);
            var x2 = Math.Max(X(segment.EndMinutes, hours), x1 + MinSegmentWidth);
            if (x >= x1 && x <= x2)
                return segment;
            var distance = Math.Min(Math.Abs(x - x1), Math.Abs(x - x2));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = segment;
            }
        }
        return best;
    }

    private Brush Brush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}
