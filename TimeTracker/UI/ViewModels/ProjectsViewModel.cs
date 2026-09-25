using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>Zeit je Projekt (über Projekt-Regeln aus Fenstertiteln/Anwendungen) mit Stunden-Export je Tag.</summary>
public sealed partial class ProjectsViewModel : PageViewModel
{
    private readonly StatisticsService _stats;
    private readonly ChartFactory _charts;
    private readonly AppCommands _commands;

    public ProjectsViewModel(StatisticsService stats, ChartFactory charts, AppCommands commands)
    {
        _stats = stats;
        _charts = charts;
        _commands = commands;
        Range = new DateRangeViewModel(() => _stats.Today) { Preset = RangePreset.Week };
        Range.Changed += Refresh;
    }

    public override string Title => "Projekte";
    public override SymbolRegular Icon => SymbolRegular.Briefcase24;
    public override AppPage Page => AppPage.Projects;

    public DateRangeViewModel Range { get; }

    [ObservableProperty] private IReadOnlyList<BarItem> _bars = [];
    [ObservableProperty] private IReadOnlyList<KpiTile> _kpis = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoMatch))]
    private bool _hasRules;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoMatch))]
    private bool _hasData;

    public bool ShowNoMatch => HasRules && !HasData;

    public override void Refresh()
    {
        HasRules = _stats.HasProjectRules;
        var (from, to) = Range.Range;
        var projects = _stats.GetProjects(from, to);
        // "(ohne Projekt)" ist meist der größte Posten und würde die Balken der echten Projekte
        // auf Punktgröße stauchen - er steht deshalb nur als Kennzahl oben.
        var assigned = projects.Where(p => p.Name != ProjectAggregator.Unassigned).ToList();
        var unassignedSeconds = projects.Where(p => p.Name == ProjectAggregator.Unassigned).Sum(p => p.Seconds);
        var assignedSeconds = assigned.Sum(p => p.Seconds);
        var max = Math.Max(1, assigned.Count > 0 ? assigned.Max(p => p.Seconds) : 1);

        HasData = assigned.Count > 0;
        Bars = assigned.Select(p => new BarItem
        {
            Label = p.Name,
            ValueText = Formatting.Duration(p.Seconds),
            ShareText = Formatting.Percent(p.Seconds / (double)Math.Max(1, assignedSeconds)),
            Detail = $"{Hours(p.Seconds)} h",
            Fraction = p.Seconds / (double)max,
            Brush = _charts.Theme.PrimaryBrush,
            Seconds = p.Seconds,
        }).ToList();

        var activeSeconds = Math.Max(1, assignedSeconds + unassignedSeconds);
        Kpis = HasData
            ?
            [
                new KpiTile("Projektzeit", Formatting.DurationShort(assignedSeconds), $"{Hours(assignedSeconds)} h dezimal"),
                new KpiTile("Ohne Projekt", Formatting.DurationShort(unassignedSeconds),
                    $"{Formatting.Percent(unassignedSeconds / (double)activeSeconds)} der aktiven Zeit"),
                new KpiTile("Projekte", Formatting.Number(assigned.Count), $"am meisten: {assigned[0].Name}"),
            ]
            : [];
    }

    /// <summary>Dezimalstunden mit zwei Nachkommastellen, wie für Stundenzettel üblich.</summary>
    private static string Hours(long seconds) => (seconds / 3600.0).ToString("N2", CultureInfo.GetCultureInfo("de-DE"));

    [RelayCommand]
    private void ExportCsv()
    {
        var (from, to) = Range.Range;
        var dialog = new SaveFileDialog
        {
            FileName = $"timetracker-projekte-{Formatting.Iso(from)}_{Formatting.Iso(to)}.csv",
            Filter = "CSV-Datei (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(_commands.MainWindowIfOpen) != true)
            return;

        var csv = new StringBuilder("Datum;Projekt;Stunden;Sekunden;Dauer\r\n");
        foreach (var row in _stats.GetProjectsByDay(from, to))
            csv.Append($"{Formatting.Date(row.Date)};{AppsViewModel.Csv(row.Project)};{Hours(row.Seconds)};{row.Seconds};{Formatting.Duration(row.Seconds)}\r\n");
        try
        {
            File.WriteAllText(dialog.FileName, csv.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex)
        {
            _commands.ShowError($"Export fehlgeschlagen: {ex.Message}");
        }
    }

    [RelayCommand]
    private void EditRules() => _commands.ShowMainWindow(AppPage.Settings);
}
