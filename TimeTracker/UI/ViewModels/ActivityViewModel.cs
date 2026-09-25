using CommunityToolkit.Mvvm.ComponentModel;
using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>
/// Aktivitätsnachweis: reine Zählwerte (Klicks, Tastenanschläge, Mausweg) - es wird nie erfasst,
/// welche Taste gedrückt oder wohin geklickt wurde. Dazu die aktive Zeit als 26-Wochen-Heatmap.
/// </summary>
public sealed partial class ActivityViewModel : PageViewModel
{
    public const int HeatmapWeeks = 26;

    private readonly StatisticsService _stats;
    private readonly ChartFactory _charts;

    public ActivityViewModel(StatisticsService stats, ChartFactory charts)
    {
        _stats = stats;
        _charts = charts;
    }

    public override string Title => "Aktivität";
    public override SymbolRegular Icon => SymbolRegular.Pulse24;
    public override AppPage Page => AppPage.Activity;

    [ObservableProperty] private IReadOnlyList<KpiTile> _today = [];
    [ObservableProperty] private IReadOnlyList<KpiTile> _week = [];
    [ObservableProperty] private IReadOnlyList<ColumnItem> _keystrokeColumns = [];
    [ObservableProperty] private IReadOnlyList<HeatCell> _heatmap = [];
    [ObservableProperty] private string _heatmapSummary = "";
    [ObservableProperty] private IReadOnlyList<System.Windows.Media.Brush> _heatLegend = [];

    [ObservableProperty] private System.Windows.Media.Brush? _primarySeriesBrush;
    [ObservableProperty] private System.Windows.Media.Brush? _secondarySeriesBrush;

    public override void Refresh()
    {
        PrimarySeriesBrush = _charts.Theme.PrimaryBrush;
        SecondarySeriesBrush = _charts.Theme.SecondaryBrush;
        var today = _stats.Today;

        var days = _stats.GetActivityByDay(today.AddDays(-13), today);
        var todayActivity = days[^1];
        var last7 = days.Skip(7).ToList();
        Today = Tiles(todayActivity.Clicks, todayActivity.Keystrokes, todayActivity.DistanceMeters);
        Week = Tiles(last7.Sum(d => d.Clicks), last7.Sum(d => d.Keystrokes), last7.Sum(d => d.DistanceMeters));

        var maxKeys = Math.Max(1, days.Max(d => d.Keystrokes + d.Clicks));
        KeystrokeColumns = days.Select(d => new ColumnItem
        {
            Label = Formatting.WeekdayShort(d.Date),
            ToolTip = $"{Formatting.DateLong(d.Date)}\nTastenanschläge: {Formatting.Number(d.Keystrokes)}\nKlicks: {Formatting.Number(d.Clicks)}",
            Primary = d.Keystrokes / (double)maxKeys,
            Secondary = d.Clicks / (double)maxKeys,
            IsHighlighted = d.Date == today,
        }).ToList();

        BuildHeatmap(today);
    }

    private static IReadOnlyList<KpiTile> Tiles(long clicks, long keystrokes, double meters) =>
    [
        new("Tastenanschläge", Formatting.Number(keystrokes)),
        new("Mausklicks", Formatting.Number(clicks)),
        new("Mausweg", Formatting.Distance(meters)),
    ];

    private void BuildHeatmap(DateOnly today)
    {
        // Spalten = Wochen (Mo-So), Zeilen = Wochentage; die Liste wird spaltenweise gefüllt.
        var mondayOffset = ((int)today.DayOfWeek + 6) % 7;
        var start = today.AddDays(-mondayOffset - (HeatmapWeeks - 1) * 7);
        var totals = _stats.GetDailyTotals(start, today);
        var max = Math.Max(1, totals.Max(t => t.ActiveSeconds));

        var cells = totals.Select(t =>
        {
            var step = t.ActiveSeconds <= 0 ? 0 : (int)Math.Ceiling(t.ActiveSeconds / (double)max * 5);
            return new HeatCell(_charts.Theme.SequentialBrush(step),
                $"{Formatting.DateLong(t.Date)} {t.Date:yyyy}: {Formatting.Duration(t.ActiveSeconds)}");
        }).ToList();
        // Rest der aktuellen Woche (Zukunft) als leere Platzhalter auffüllen, damit das Raster aufgeht.
        while (cells.Count % 7 != 0)
            cells.Add(new HeatCell(null, null));

        Heatmap = cells;
        HeatLegend = Enumerable.Range(0, 6).Select(_charts.Theme.SequentialBrush).ToList();
        var activeDays = totals.Count(t => t.ActiveSeconds > 0);
        HeatmapSummary = $"{activeDays} Tage mit Aktivität · Spitzenwert {Formatting.DurationShort(max)}";
    }
}
