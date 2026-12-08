using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <param name="Hero">Violette Hauptfläche (Design "Command Center") - höchstens eine je Seite.</param>
public sealed record KpiTile(string Label, string Value, string? Detail = null, bool? DetailPositive = null, bool Hero = false);

public sealed record LimitRowItem(string Category, string Text, double Fraction, bool Exceeded, System.Windows.Media.Brush Brush);

public sealed record GoalRowItem(string Category, string Text, double Fraction, bool Met, System.Windows.Media.Brush Brush);

/// <summary>Startseite: der heutige Tag auf einen Blick, plus Fokus-Timer und Limits.</summary>
public sealed partial class OverviewViewModel : PageViewModel
{
    private readonly StatisticsService _stats;
    private readonly SettingsService _settings;
    private readonly FocusTimerService _focus;
    private readonly ChartFactory _charts;
    private readonly AppCommands _commands;

    public OverviewViewModel(
        StatisticsService stats, SettingsService settings, FocusTimerService focus, ChartFactory charts, AppCommands commands)
    {
        _stats = stats;
        _settings = settings;
        _focus = focus;
        _charts = charts;
        _commands = commands;
        _focus.ProgressChanged += UpdateFocus;
        UpdateFocus();
    }

    public override string Title => "Übersicht";
    public override SymbolRegular Icon => SymbolRegular.Home24;
    public override AppPage Page => AppPage.Overview;
    public override bool AutoRefresh => true;

    [ObservableProperty] private string _dateLabel = "";
    [ObservableProperty] private string _activeTotal = "–";
    [ObservableProperty] private IReadOnlyList<KpiTile> _kpis = [];
    [ObservableProperty] private IReadOnlyList<ChartSlice> _categorySlices = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _topApps = [];
    [ObservableProperty] private IReadOnlyList<ColumnItem> _weekColumns = [];
    [ObservableProperty] private IReadOnlyList<LimitRowItem> _limits = [];
    [ObservableProperty] private IReadOnlyList<GoalRowItem> _goals = [];
    [ObservableProperty] private string _goalStreakText = "";
    [ObservableProperty] private IReadOnlyList<Achievement> _achievements = [];
    [ObservableProperty] private bool _hasData;

    [ObservableProperty] private bool _focusRunning;
    [ObservableProperty] private string _focusTitle = "";
    [ObservableProperty] private string _focusRemaining = "";
    [ObservableProperty] private double _focusProgress;

    public string FocusStartText => $"Fokus {_settings.Current.FocusMinutes} Min.";
    public string BreakStartText => $"Pause {_settings.Current.BreakMinutes} Min.";

    [ObservableProperty] private System.Windows.Media.Brush? _primarySeriesBrush;
    [ObservableProperty] private System.Windows.Media.Brush? _secondarySeriesBrush;

    public override void Refresh()
    {
        PrimarySeriesBrush = _charts.Theme.PrimaryBrush;
        SecondarySeriesBrush = _charts.Theme.IdleBrush;
        var today = _stats.Today;
        var week = _stats.GetDailyTotals(today.AddDays(-6), today);
        var todayTotals = week[^1];
        var previous = week.Take(6).Where(d => d.ActiveSeconds > 0).ToList();
        var categories = _stats.GetCategories(today, today);
        var activeCategories = categories.Where(c => c.Name != CategoryMapper.IdleCategory).ToList();

        DateLabel = Formatting.DateLong(today);
        ActiveTotal = Formatting.DurationShort(todayTotals.ActiveSeconds);
        HasData = todayTotals.ActiveSeconds + todayTotals.IdleSeconds > 0;

        var kpis = new List<KpiTile>();
        if (previous.Count > 0)
        {
            var avg = previous.Average(d => d.ActiveSeconds);
            var delta = avg > 0 ? (todayTotals.ActiveSeconds - avg) / avg : 0;
            kpis.Add(new KpiTile("Aktiv heute", Formatting.DurationShort(todayTotals.ActiveSeconds),
                $"{(delta >= 0 ? "+" : "−")}{Formatting.Percent(Math.Abs(delta))} ggü. Ø {Formatting.DurationShort((long)avg)}", delta >= 0, Hero: true));
        }
        else
        {
            kpis.Add(new KpiTile("Aktiv heute", Formatting.DurationShort(todayTotals.ActiveSeconds), Hero: true));
        }

        var trackedToday = todayTotals.ActiveSeconds + todayTotals.IdleSeconds;
        kpis.Add(new KpiTile("Anteil aktiv", trackedToday > 0 ? Formatting.Percent(todayTotals.ActiveSeconds / (double)trackedToday) : "–",
            $"{Formatting.DurationShort(todayTotals.IdleSeconds)} inaktiv"));
        kpis.Add(new KpiTile("Diese 7 Tage", Formatting.DurationShort(week.Sum(d => d.ActiveSeconds)), "aktive Zeit"));
        kpis.Add(_stats.HasLimits
            ? new KpiTile("Limit-Serie", $"{_stats.GetLimitStreak()} Tage", "alle Limits eingehalten")
            : new KpiTile("Top-Kategorie", activeCategories.FirstOrDefault()?.Name ?? "–",
                activeCategories.Count > 0 ? Formatting.DurationShort(activeCategories[0].Seconds) : null));
        Kpis = kpis;

        CategorySlices = _charts.Slices(categories);
        TopApps = _charts.Bars(
            _stats.GetApps(today, today).Take(8).Select(a => (a.Name, (string?)_stats.GetCategoryOf(a.Name), a.Seconds)),
            _charts.Theme.PrimaryBrush, withIcons: true);
        WeekColumns = _charts.DayColumns(week, today);

        Limits = _stats.GetLimitStatus(today).Select(l => new LimitRowItem(
            l.Category,
            $"{Formatting.DurationShort(l.UsedSeconds)} / {Formatting.DurationShort(l.LimitMinutes * 60L)}",
            Math.Min(l.Fraction, 1),
            l.IsExceeded,
            _charts.Theme.CategoryBrush(l.Category, _settings.Current.CustomCategories))).ToList();

        Goals = _stats.GetGoalStatus(today).Select(g => new GoalRowItem(
            g.Category,
            g.IsMet
                ? $"{Formatting.DurationShort(g.UsedSeconds)} – geschafft"
                : $"{Formatting.DurationShort(g.UsedSeconds)} / {Formatting.DurationShort(g.GoalMinutes * 60L)}",
            Math.Min(g.Fraction, 1),
            g.IsMet,
            _charts.Theme.CategoryBrush(g.Category, _settings.Current.CustomCategories))).ToList();
        var goalStreak = _stats.GetGoalStreak();
        GoalStreakText = goalStreak > 0 ? $"🎯 {goalStreak} {(goalStreak == 1 ? "Tag" : "Tage")} in Folge" : "";

        Achievements = _stats.GetAchievements();
        OnPropertyChanged(nameof(FocusStartText));
        OnPropertyChanged(nameof(BreakStartText));
    }

    private void UpdateFocus()
    {
        FocusRunning = _focus.IsRunning;
        if (_focus.Remaining is { } remaining && remaining > TimeSpan.Zero)
        {
            FocusTitle = _focus.IsBreak ? "Pause läuft" : "Fokus läuft";
            FocusRemaining = $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}";
            FocusProgress = _focus.Duration.TotalSeconds > 0 ? 100 * (1 - remaining.TotalSeconds / _focus.Duration.TotalSeconds) : 0;
        }
        else
        {
            FocusTitle = "Fokus-Timer";
            FocusRemaining = "";
            FocusProgress = 0;
        }
    }

    [RelayCommand]
    private void StartFocus() => _focus.StartFocus(_settings.Current.FocusMinutes);

    [RelayCommand]
    private void StartBreak() => _focus.StartBreak(_settings.Current.BreakMinutes);

    [RelayCommand]
    private void StopFocus() => _focus.Stop();

    [RelayCommand]
    private void OpenDashboard() => _commands.OpenDashboard();

    [RelayCommand]
    private void OpenLimits() => _commands.ShowMainWindow(AppPage.Settings);

    [RelayCommand]
    private void OpenTimeline() => _commands.ShowMainWindow(AppPage.Timeline);

    [RelayCommand]
    private void OpenReview() => _commands.OpenReview();
}
