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

/// <summary>Kategorien im gewählten Zeitraum (inkl. Fenstertitel-Regeln), als Ring und Balken.</summary>
public sealed partial class CategoriesViewModel : PageViewModel
{
    private readonly StatisticsService _stats;
    private readonly ChartFactory _charts;
    private readonly AppCommands _commands;
    private List<CategoryUsage> _current = [];

    public CategoriesViewModel(StatisticsService stats, ChartFactory charts, AppCommands commands)
    {
        _stats = stats;
        _charts = charts;
        _commands = commands;
        Range = new DateRangeViewModel(() => _stats.Today);
        Range.Changed += Refresh;
    }

    public override string Title => "Kategorien";
    public override SymbolRegular Icon => SymbolRegular.DataPie24;
    public override AppPage Page => AppPage.Categories;

    public DateRangeViewModel Range { get; }

    [ObservableProperty] private bool _includeIdle;
    [ObservableProperty] private IReadOnlyList<ChartSlice> _slices = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _bars = [];
    [ObservableProperty] private string _total = "–";
    [ObservableProperty] private string _perDay = "";
    [ObservableProperty] private bool _hasData;

    partial void OnIncludeIdleChanged(bool value) => Refresh();

    public override void Refresh()
    {
        var (from, to) = Range.Range;
        _current = _stats.GetCategories(from, to, IncludeIdle);
        var seconds = _current.Sum(c => c.Seconds);

        HasData = _current.Count > 0;
        Slices = _charts.Slices(_current);
        Bars = _charts.CategoryBars(_current);
        Total = Formatting.DurationShort(seconds);
        PerDay = Range.DayCount > 1 ? $"Ø {Formatting.DurationShort(seconds / Range.DayCount)} pro Tag" : "";
    }

    [RelayCommand]
    private void ExportCsv()
    {
        var (from, to) = Range.Range;
        var dialog = new SaveFileDialog
        {
            FileName = $"timetracker-kategorien-{Formatting.Iso(from)}_{Formatting.Iso(to)}.csv",
            Filter = "CSV-Datei (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(_commands.MainWindowIfOpen) != true)
            return;

        var csv = new StringBuilder("Kategorie;Sekunden;Dauer\r\n");
        foreach (var c in _current)
            csv.Append($"{AppsViewModel.Csv(c.Name)};{c.Seconds};{Formatting.Duration(c.Seconds)}\r\n");
        File.WriteAllText(dialog.FileName, csv.ToString(), new UTF8Encoding(true));
    }

    [RelayCommand]
    private void EditRules() => _commands.ShowMainWindow(AppPage.Settings);
}
