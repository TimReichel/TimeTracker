using System.Windows.Media;
using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.UI.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>Wandelt Auswertungsdaten in Diagramm-Elemente um (gemeinsam für alle Seiten).</summary>
public sealed class ChartFactory
{
    private readonly ThemeService _theme;

    public ChartFactory(ThemeService theme) => _theme = theme;

    public ThemeService Theme => _theme;

    public List<ChartSlice> Slices(IReadOnlyList<CategoryUsage> categories)
    {
        var total = Math.Max(1, categories.Sum(c => c.Seconds));
        return categories.Select(c => new ChartSlice(
            c.Name, c.Seconds, _theme.CategoryBrush(c), Formatting.Duration(c.Seconds),
            Formatting.Percent(c.Seconds / (double)total))).ToList();
    }

    public List<BarItem> CategoryBars(IReadOnlyList<CategoryUsage> categories)
    {
        var max = Math.Max(1, categories.Count > 0 ? categories.Max(c => c.Seconds) : 1);
        var total = Math.Max(1, categories.Sum(c => c.Seconds));
        return categories.Select(c => new BarItem
        {
            Label = c.Name,
            ValueText = Formatting.Duration(c.Seconds),
            ShareText = Formatting.Percent(c.Seconds / (double)total),
            Fraction = c.Seconds / (double)max,
            Brush = _theme.CategoryBrush(c),
            Seconds = c.Seconds,
        }).ToList();
    }

    /// <param name="shareOf">Wenn gesetzt: Anteil je Zeile an dieser Gesamtzeit anzeigen (z. B. Genres an der Hörzeit).</param>
    public List<BarItem> Bars(IEnumerable<(string Label, string? Detail, long Seconds)> rows, Brush brush, bool withIcons = false, long? shareOf = null)
    {
        var list = rows.ToList();
        var max = Math.Max(1, list.Count > 0 ? list.Max(r => r.Seconds) : 1);
        return list.Select(r => new BarItem
        {
            Label = r.Label,
            Detail = r.Detail,
            ValueText = Formatting.Duration(r.Seconds),
            Fraction = r.Seconds / (double)max,
            Brush = brush,
            Icon = withIcons ? ProcessIconCache.GetIcon(r.Label) : null,
            ShareText = shareOf > 0 ? Formatting.Percent(Math.Min(1, r.Seconds / (double)shareOf.Value)) : null,
            Seconds = r.Seconds,
        }).ToList();
    }

    /// <summary>Tagessäulen aktiv (unten, Primärfarbe) + inaktiv (oben, grau).</summary>
    public List<ColumnItem> DayColumns(IReadOnlyList<DailyTotal> days, DateOnly today)
    {
        var max = Math.Max(1, days.Count > 0 ? days.Max(d => d.ActiveSeconds + d.IdleSeconds) : 1);
        return days.Select(d => new ColumnItem
        {
            Label = Formatting.WeekdayShort(d.Date),
            ToolTip = $"{Formatting.DateLong(d.Date)}\nAktiv: {Formatting.Duration(d.ActiveSeconds)}\nInaktiv: {Formatting.Duration(d.IdleSeconds)}",
            Primary = d.ActiveSeconds / (double)max,
            Secondary = d.IdleSeconds / (double)max,
            IsHighlighted = d.Date == today,
        }).ToList();
    }
}
