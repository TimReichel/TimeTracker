using System.Windows;
using System.Windows.Media;

namespace TimeTracker.UI.Controls;

/// <summary>Ein Segment im <see cref="DonutChart"/> bzw. ein Legendeneintrag.</summary>
public sealed record ChartSlice(string Label, double Value, Brush Brush, string ValueText, string ShareText);

/// <summary>
/// Eine Zeile in einer Balkenliste. Die Balkenlänge läuft über zwei Stern-Spalten (Fill/Rest) statt
/// über eine skalierte Breite - so bleiben die abgerundeten Enden unverzerrt.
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

/// <summary>Eine Säule, optional gestapelt (primär unten, sekundär darüber), Höhe relativ zum Maximum.</summary>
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

    /// <summary>Kleiner Mindestabstand zwischen gestapelten Segmenten nur, wenn beide sichtbar sind.</summary>
    public bool HasBoth => Primary > 0 && Secondary > 0;
}

/// <summary>Eine Zelle der Aktivitäts-Heatmap; <see cref="Brush"/> null = Platzhalter vor dem Startdatum.</summary>
public sealed record HeatCell(Brush? Brush, string? ToolTip);
