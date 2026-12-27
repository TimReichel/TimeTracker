using System.Windows;
using System.Windows.Media;

namespace TimeTracker.UI.Controls;

/// <summary>A segment in the <see cref="DonutChart"/> or a legend entry.</summary>
public sealed record ChartSlice(string Label, double Value, Brush Brush, string ValueText, string ShareText);

/// <summary>
/// A row in a bar list. The bar length uses two star columns (fill/rest) instead of
/// a scaled width - so the rounded ends stay undistorted.
/// </summary>
public class BarItem
{
    public required string Label { get; init; }
    public string? Detail { get; init; }
    public required string ValueText { get; init; }
    public string? ShareText { get; init; }
    public required double Fraction { get; init; }
    public required Brush Brush { get; init; }
    public ImageSource? Icon { get; init; }
    public long Seconds { get; init; }

    public GridLength Fill => new(Math.Max(Fraction, 0.004), GridUnitType.Star);
    public GridLength Rest => new(Math.Max(1 - Fraction, 0), GridUnitType.Star);
}

/// <summary>A column, optionally stacked (primary below, secondary on top), height relative to the maximum.</summary>
public sealed class ColumnItem
{
    public required string Label { get; init; }
    public required string ToolTip { get; init; }
    public double Primary { get; init; }
    public double Secondary { get; init; }
    public bool IsHighlighted { get; init; }

    public GridLength PrimaryHeight => new(Primary, GridUnitType.Star);
    public GridLength SecondaryHeight => new(Secondary, GridUnitType.Star);
    public GridLength EmptyHeight => new(Math.Max(1 - Primary - Secondary, 0), GridUnitType.Star);

    /// <summary>Small minimum gap between stacked segments only if both are visible.</summary>
    public bool HasBoth => Primary > 0 && Secondary > 0;
}

/// <summary>A cell of the activity heatmap; <see cref="Brush"/> null = placeholder before the start date.</summary>
public sealed record HeatCell(Brush? Brush, string? ToolTip);
