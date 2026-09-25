using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.UI.Controls;
using TimeTracker.UI.Views;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>Anwendungen im gewählten Zeitraum - mit Suche, Kategorie-Zuordnung und Fenstertiteln.</summary>
public sealed partial class AppsViewModel : PageViewModel
{
    private readonly StatisticsService _stats;
    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly ChartFactory _charts;
    private readonly AppCommands _commands;
    private List<BarItem> _all = [];

    public AppsViewModel(StatisticsService stats, UsageDatabase database, SettingsService settings, ChartFactory charts, AppCommands commands)
    {
        _stats = stats;
        _database = database;
        _settings = settings;
        _charts = charts;
        _commands = commands;
        Range = new DateRangeViewModel(() => _stats.Today);
        Range.Changed += Refresh;
    }

    public override string Title => "Anwendungen";
    public override SymbolRegular Icon => SymbolRegular.AppsList24;
    public override AppPage Page => AppPage.Apps;

    public DateRangeViewModel Range { get; }

    public IEnumerable<string> Categories =>
        CategoryMapper.AssignableCategories.Concat(_settings.Current.CustomCategories).Distinct(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private IReadOnlyList<BarItem> _items = [];
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _hasData;

    [ObservableProperty] private string _search = "";

    partial void OnSearchChanged(string value) => ApplyFilter();

    public override void Refresh()
    {
        var (from, to) = Range.Range;
        var apps = _stats.GetApps(from, to);
        var total = Math.Max(1, apps.Sum(a => a.Seconds));
        _all = _charts.Bars(apps.Select(a => (a.Name, (string?)_stats.GetCategoryOf(a.Name), a.Seconds)), _charts.Theme.PrimaryBrush, withIcons: true)
            .Select(b => new BarItem
            {
                Label = b.Label, Detail = b.Detail, ValueText = b.ValueText, Fraction = b.Fraction, Brush = b.Brush,
                Icon = b.Icon, Seconds = b.Seconds, ShareText = Formatting.Percent(b.Seconds / (double)total),
            })
            .ToList();

        HasData = _all.Count > 0;
        Summary = HasData ? $"{_all.Count} Anwendungen · {Formatting.Duration(apps.Sum(a => a.Seconds))} aktiv" : "";
        OnPropertyChanged(nameof(Categories));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var term = Search.Trim();
        Items = term.Length == 0
            ? _all
            : _all.Where(i => i.Label.Contains(term, StringComparison.OrdinalIgnoreCase)
                              || (i.Detail?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
    }

    [RelayCommand]
    private void ShowTitles(BarItem? item)
    {
        if (item is null)
            return;
        var (from, to) = Range.Range;
        var titles = _database.GetTitlesForProcess(item.Label, from, to);
        if (titles.Count == 0)
        {
            _commands.ShowInfo($"Für „{item.Label}“ wurden in diesem Zeitraum keine Fenstertitel erfasst.");
            return;
        }

        var bars = _charts.Bars(titles.Select(t => (t.WindowTitle, (string?)null, t.Seconds)), _charts.Theme.PrimaryBrush);
        new TitlesWindow(item.Label, Range.Label, bars) { Owner = _commands.MainWindowIfOpen }.ShowDialog();
    }

    public void AssignCategory(BarItem item, string category)
    {
        _settings.Update(s => s.CategoryOverrides[item.Label] = category);
        Refresh();
    }

    [RelayCommand]
    private void Exclude(BarItem? item)
    {
        if (item is null)
            return;
        if (!_commands.Confirm($"„{item.Label}“ ab sofort nicht mehr erfassen? Bereits erfasste Zeit bleibt erhalten; "
                               + "rückgängig machbar unter Einstellungen → Datenschutz."))
            return;
        _settings.Update(s => s.ExcludedProcesses.Add(item.Label));
    }

    [RelayCommand]
    private void ExportCsv()
    {
        var (from, to) = Range.Range;
        var dialog = new SaveFileDialog
        {
            FileName = $"timetracker-anwendungen-{Formatting.Iso(from)}_{Formatting.Iso(to)}.csv",
            Filter = "CSV-Datei (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(_commands.MainWindowIfOpen) != true)
            return;

        var csv = new StringBuilder("Anwendung;Kategorie;Sekunden;Dauer\r\n");
        foreach (var item in _all)
            csv.Append($"{Csv(item.Label)};{Csv(item.Detail ?? "")};{item.Seconds};{item.ValueText}\r\n");
        File.WriteAllText(dialog.FileName, csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    internal static string Csv(string value) =>
        value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}
