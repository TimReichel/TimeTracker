using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>A row of the block list below the chart.</summary>
public sealed record TimelineRow(
    TimelineBlock Block, string TimeText, string DurationText, Brush Brush, ImageSource? Icon)
{
    public string Process => Block.IsIdle ? "Idle" : Block.ProcessName;
    public string? Title => Block.Title;
    public string Category => Block.IsIdle ? "no input" : Block.Category;
    public bool IsIdle => Block.IsIdle;
}

public sealed record LegendItem(string Label, Brush Brush);

/// <summary>The day as a timeline: what ran when, where the breaks were - idle blocks can be assigned afterwards.</summary>
public sealed partial class TimelineViewModel : PageViewModel
{
    /// <summary>Blocks under one minute are hidden in the list by default (always visible in the chart).</summary>
    private const long ShortBlockSeconds = 60;

    private readonly StatisticsService _stats;
    private readonly SettingsService _settings;
    private readonly ChartFactory _charts;
    private readonly AppCommands _commands;
    private List<TimelineRow> _allRows = [];

    public TimelineViewModel(StatisticsService stats, SettingsService settings, ChartFactory charts, AppCommands commands)
    {
        _stats = stats;
        _settings = settings;
        _charts = charts;
        _commands = commands;
    }

    public override string Title => "Timeline";
    public override SymbolRegular Icon => SymbolRegular.Timeline24;
    public override AppPage Page => AppPage.Timeline;
    public override bool AutoRefresh => Offset == 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(TodayCommand))]
    private int _offset;

    [ObservableProperty] private string _dateLabel = "";
    [ObservableProperty] private IReadOnlyList<TimelineSegment> _segments = [];
    [ObservableProperty] private IReadOnlyList<LegendItem> _legend = [];
    [ObservableProperty] private IReadOnlyList<KpiTile> _kpis = [];
    [ObservableProperty] private IReadOnlyList<TimelineRow> _rows = [];
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private bool _showShortBlocks;
    [ObservableProperty] private string _hiddenInfo = "";

    private DateOnly Date => _stats.Today.AddDays(Offset);

    partial void OnShowShortBlocksChanged(bool value) => ApplyFilter();

    public override void Refresh()
    {
        var date = Date;
        var today = _stats.Today;
        DateLabel = date == today ? $"Today, {Formatting.DateLong(date)}"
            : date == today.AddDays(-1) ? $"Yesterday, {Formatting.DateLong(date)}"
            : $"{Formatting.DateLong(date)}, {date.Year}";

        var blocks = _stats.GetTimeline(date);
        var custom = _settings.Current.CustomCategories.ToList();
        Brush BrushFor(TimelineBlock b) => b.IsIdle ? _charts.Theme.IdleBrush : _charts.Theme.CategoryBrush(b.Category, custom);

        HasData = blocks.Count > 0;
        Segments = blocks.Select(b => new TimelineSegment(
            b.Start.TimeOfDay.TotalMinutes,
            b.End.Date > b.Start.Date ? 24 * 60 : b.End.TimeOfDay.TotalMinutes,
            BrushFor(b),
            $"{b.Start:HH:mm}–{b.End:HH:mm} · {Formatting.Duration(b.Seconds)}\n{(b.IsIdle ? "Idle" : b.ProcessName)} · {b.Category}"
            + (b.Title is { } title ? $"\n{Truncate(title, 90)}" : ""))).ToList();

        Legend = blocks.Select(b => b.Category).Distinct()
            .Select(c => new LegendItem(c, c == CategoryMapper.IdleCategory ? _charts.Theme.IdleBrush : _charts.Theme.CategoryBrush(c, custom)))
            .ToList();

        var active = blocks.Where(b => !b.IsIdle).ToList();
        Kpis = active.Count == 0 ? [] :
        [
            new KpiTile("First activity", $"{active[0].Start:HH:mm}"),
            new KpiTile("Last activity", $"{active[^1].End:HH:mm}",
                $"span {Formatting.DurationShort((long)(active[^1].End - active[0].Start).TotalSeconds)}"),
            new KpiTile("Longest block", Formatting.DurationShort(active.Max(b => b.Seconds)),
                active.MaxBy(b => b.Seconds)!.ProcessName),
            new KpiTile("Blocks", Formatting.Number(active.Count), "contiguous spans"),
        ];

        _allRows = blocks.Select(b => new TimelineRow(
            b, $"{b.Start:HH:mm}–{b.End:HH:mm}", Formatting.Duration(b.Seconds), BrushFor(b),
            b.IsIdle ? null : ProcessIconCache.GetIcon(b.ProcessName))).ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Rows = ShowShortBlocks ? _allRows : _allRows.Where(r => r.Block.Seconds >= ShortBlockSeconds).ToList();
        var hidden = _allRows.Count - Rows.Count;
        HiddenInfo = hidden > 0 ? $"{hidden} short entries (under 1 min) hidden" : "";
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    [RelayCommand]
    private void Previous()
    {
        Offset--;
        Refresh();
    }

    private bool CanGoForward() => Offset < 0;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Next()
    {
        Offset++;
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Today()
    {
        Offset = 0;
        Refresh();
    }

    [RelayCommand]
    private void AssignIdle(TimelineRow? row)
    {
        if (row is not { IsIdle: true } || row.Block.Seconds <= 0)
            return;

        var block = row.Block;
        var period = new AwayPeriod(block.Start, block.End,
            new Dictionary<DateOnly, long> { [DateOnly.FromDateTime(block.Start)] = block.Seconds });
        if (_commands.AssignIdleBlock(period))
            Refresh();
    }
}
