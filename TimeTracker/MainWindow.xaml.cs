using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using TimeTracker.Services;

namespace TimeTracker;

/// <summary>
/// Ein Eintrag für die Anzeige in der Report-Tabelle (aufbereitete Dauer, plus
/// Prozentanteil relativ zum größten Eintrag der jeweiligen Liste für die Balkenanzeige).
/// </summary>
public sealed class DisplayEntry
{
    public required string ProcessName { get; init; }
    public required string FormattedDuration { get; init; }
    public required long Seconds { get; init; }
    public double PercentOfMax { get; init; }

    /// <summary>Programm-Icon, sofern der Prozess noch läuft und ProcessName ein echter
    /// Prozessname ist (nicht bei Kategorie-Zeilen). Siehe <see cref="ProcessIconCache"/>.</summary>
    public System.Windows.Media.ImageSource? Icon { get; init; }
}

/// <summary>
/// Datenkontext des Report-Fensters: die Listen für die vier Tabs.
/// </summary>
public sealed class ReportViewModel : System.ComponentModel.INotifyPropertyChanged
{
    public ObservableCollection<DisplayEntry> TodayEntries { get; } = new();
    public ObservableCollection<DisplayEntry> WeekEntries { get; } = new();
    public ObservableCollection<DisplayEntry> CategoryEntries { get; } = new();
    public ObservableCollection<DisplayEntry> HistoryEntries { get; } = new();

    private string _weekRangeText = "";
    public string WeekRangeText
    {
        get => _weekRangeText;
        set { _weekRangeText = value; OnPropertyChanged(nameof(WeekRangeText)); }
    }

    private string _activityClicksText = "–";
    public string ActivityClicksText
    {
        get => _activityClicksText;
        set { _activityClicksText = value; OnPropertyChanged(nameof(ActivityClicksText)); }
    }

    private string _activityKeystrokesText = "–";
    public string ActivityKeystrokesText
    {
        get => _activityKeystrokesText;
        set { _activityKeystrokesText = value; OnPropertyChanged(nameof(ActivityKeystrokesText)); }
    }

    private string _activityDistanceText = "–";
    public string ActivityDistanceText
    {
        get => _activityDistanceText;
        set { _activityDistanceText = value; OnPropertyChanged(nameof(ActivityDistanceText)); }
    }

    private string _activityWeekClicksText = "–";
    public string ActivityWeekClicksText
    {
        get => _activityWeekClicksText;
        set { _activityWeekClicksText = value; OnPropertyChanged(nameof(ActivityWeekClicksText)); }
    }

    private string _activityWeekKeystrokesText = "–";
    public string ActivityWeekKeystrokesText
    {
        get => _activityWeekKeystrokesText;
        set { _activityWeekKeystrokesText = value; OnPropertyChanged(nameof(ActivityWeekKeystrokesText)); }
    }

    private string _activityWeekDistanceText = "–";
    public string ActivityWeekDistanceText
    {
        get => _activityWeekDistanceText;
        set { _activityWeekDistanceText = value; OnPropertyChanged(nameof(ActivityWeekDistanceText)); }
    }

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}

public partial class MainWindow : Window
{
    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly ReportViewModel _viewModel = new();

    /// <summary>Verschiebung der angezeigten Woche in Wochen relativ zur aktuellen (0 = diese Woche).</summary>
    private int _weekOffset;

    public MainWindow(UsageDatabase database, SettingsService settings)
    {
        InitializeComponent();
        _database = database;
        _settings = settings;
        DataContext = _viewModel;

        var today = DateOnly.FromDateTime(DateTime.Now);
        FromDatePicker.SelectedDate = today.AddDays(-6).ToDateTime(TimeOnly.MinValue);
        ToDatePicker.SelectedDate = today.ToDateTime(TimeOnly.MinValue);

        LoadUsage();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => LoadUsage();

    private void PrevWeekButton_Click(object sender, RoutedEventArgs e)
    {
        _weekOffset--;
        LoadUsage();
    }

    private void NextWeekButton_Click(object sender, RoutedEventArgs e)
    {
        if (_weekOffset >= 0)
            return; // nicht in die Zukunft blättern

        _weekOffset++;
        LoadUsage();
    }

    private void ShowHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (FromDatePicker.SelectedDate is not { } from || ToDatePicker.SelectedDate is not { } to)
        {
            MessageBox.Show(this, "Bitte Start- und Enddatum wählen.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var fromDate = DateOnly.FromDateTime(from);
        var toDate = DateOnly.FromDateTime(to);
        if (fromDate > toDate)
        {
            MessageBox.Show(this, "Das Startdatum muss vor dem Enddatum liegen.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Fill(_viewModel.HistoryEntries, _database.GetUsageForRange(fromDate, toDate), showIcons: true);
    }

    private void TodayGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (TodayGrid.SelectedItem is not DisplayEntry entry)
            return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var titles = _database.GetTitlesForProcess(today, entry.ProcessName);
        if (titles.Count == 0)
            return; // z. B. der Idle-Eintrag hat keine Fenstertitel

        var window = new TitlesWindow(entry.ProcessName, today, titles) { Owner = this };
        window.ShowDialog();
    }

    private void TodayGrid_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject) is not { Item: DisplayEntry entry })
            return;
        if (entry.ProcessName == CategoryMapper.IdleProcessName)
            return; // für den Idle-Pseudo-Eintrag ergeben Kategorie-Zuordnung/Ausschluss keinen Sinn

        TodayGrid.SelectedItem = entry;

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = entry.ProcessName, IsEnabled = false, FontWeight = FontWeights.Bold });
        menu.Items.Add(new Separator());

        var assignMenu = new MenuItem { Header = "Kategorie zuweisen" };
        foreach (var category in CategoryMapper.FixedCategories.Where(c => c is not "Inaktiv"))
        {
            var item = new MenuItem { Header = category };
            item.Click += (_, _) => AssignCategory(entry.ProcessName, category);
            assignMenu.Items.Add(item);
        }
        menu.Items.Add(assignMenu);

        var excludeItem = new MenuItem { Header = "Nicht mehr tracken …" };
        excludeItem.Click += (_, _) => ExcludeProcess(entry.ProcessName);
        menu.Items.Add(excludeItem);

        menu.IsOpen = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void AssignCategory(string processName, string category)
    {
        _settings.Current.CategoryOverrides[processName] = category;
        _settings.Save();
        LoadUsage();
    }

    private void ExcludeProcess(string processName)
    {
        var confirm = MessageBox.Show(
            this,
            $"'{processName}' wird ab sofort nicht mehr getrackt (bereits erfasste Zeit bleibt erhalten). "
            + "Rückgängig machbar über die Einstellungen (Ausschlussliste unten). Fortfahren?",
            "TimeTracker", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
            return;

        _settings.Current.ExcludedProcesses.Add(processName);
        _settings.Save();
        MessageBox.Show(this, $"'{processName}' wird nicht mehr getrackt.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ExportCsvButton_Click(object sender, RoutedEventArgs e)
    {
        var isActivityTab = Tabs.SelectedIndex == 4;
        var (entries, suggestedName) = GetCurrentTabData();

        var dialog = new SaveFileDialog
        {
            FileName = suggestedName + ".csv",
            Filter = "CSV-Datei (*.csv)|*.csv",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true)
            return;

        var csv = new StringBuilder();
        if (isActivityTab)
        {
            csv.AppendLine("Zeitraum;Mausklicks;Tastenanschläge;Mausdistanz");
            csv.AppendLine($"Heute;{_viewModel.ActivityClicksText};{_viewModel.ActivityKeystrokesText};{_viewModel.ActivityDistanceText}");
            csv.AppendLine($"Letzte 7 Tage;{_viewModel.ActivityWeekClicksText};{_viewModel.ActivityWeekKeystrokesText};{_viewModel.ActivityWeekDistanceText}");
        }
        else
        {
            csv.AppendLine("Name;Sekunden;Formatiert");
            foreach (var entry in entries)
            {
                csv.AppendLine($"{entry.ProcessName};{entry.Seconds};{entry.FormattedDuration}");
            }
        }

        File.WriteAllText(dialog.FileName, csv.ToString(), Encoding.UTF8);
        MessageBox.Show(this, "Export abgeschlossen.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ExportImageButton_Click(object sender, RoutedEventArgs e)
    {
        if (Tabs.SelectedContent is not FrameworkElement content)
            return;

        var (_, suggestedName) = GetCurrentTabData();

        var dialog = new SaveFileDialog
        {
            FileName = suggestedName + ".png",
            Filter = "PNG-Bild (*.png)|*.png",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true)
            return;

        var width = (int)content.ActualWidth;
        var height = (int)content.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            MessageBox.Show(this, "Der Tab hat noch keine sichtbare Größe.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var renderTarget = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        renderTarget.Render(content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(renderTarget));
        using var stream = File.Create(dialog.FileName);
        encoder.Save(stream);

        MessageBox.Show(this, "Bild exportiert.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private (IReadOnlyList<DisplayEntry> Entries, string SuggestedName) GetCurrentTabData()
    {
        return Tabs.SelectedIndex switch
        {
            0 => (_viewModel.TodayEntries, "timetracker-heute"),
            1 => (_viewModel.WeekEntries, "timetracker-woche"),
            2 => (_viewModel.CategoryEntries, "timetracker-kategorien"),
            3 => (_viewModel.HistoryEntries, "timetracker-verlauf"),
            _ => (Array.Empty<DisplayEntry>(), "timetracker-aktivitaet"),
        };
    }

    private void LoadUsage()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);

        // Rollierendes 7-Tage-Fenster inkl. heute, um _weekOffset Wochen verschoben.
        var weekEnd = today.AddDays(_weekOffset * 7);
        var weekStart = weekEnd.AddDays(-6);

        var todayUsage = _database.GetUsageForDate(today);
        var weekUsage = _database.GetUsageForRange(weekStart, weekEnd);
        var todayTitles = _database.GetAllTitlesForRange(today, today);
        var categoryUsage = CategoryAggregator.Aggregate(
            todayUsage, todayTitles, _settings.Current.CategoryOverrides, _settings.Current.TitleCategoryRules);

        Fill(_viewModel.TodayEntries, todayUsage, showIcons: true);
        Fill(_viewModel.WeekEntries, weekUsage, showIcons: true);
        Fill(_viewModel.CategoryEntries, categoryUsage);

        _viewModel.WeekRangeText = _weekOffset == 0
            ? $"Diese Woche ({weekStart:dd.MM.} – {weekEnd:dd.MM.})"
            : $"{weekStart:dd.MM.yyyy} – {weekEnd:dd.MM.yyyy}";

        // Aktivität immer für die rollierenden letzten 7 Tage (unabhängig von der ggf.
        // verschobenen "Diese Woche"-Ansicht), damit der Wert stabil "letzte Woche" bedeutet.
        LoadActivity(today, today.AddDays(-6), today);
    }

    private void LoadActivity(DateOnly today, DateOnly rollingWeekStart, DateOnly rollingWeekEnd)
    {
        var todayTotals = _database.GetActivityForRange(today, today);
        _viewModel.ActivityClicksText = todayTotals.Clicks.ToString("N0");
        _viewModel.ActivityKeystrokesText = todayTotals.Keystrokes.ToString("N0");
        _viewModel.ActivityDistanceText = FormatDistance(todayTotals.DistanceMeters);

        var weekTotals = _database.GetActivityForRange(rollingWeekStart, rollingWeekEnd);
        _viewModel.ActivityWeekClicksText = weekTotals.Clicks.ToString("N0");
        _viewModel.ActivityWeekKeystrokesText = weekTotals.Keystrokes.ToString("N0");
        _viewModel.ActivityWeekDistanceText = FormatDistance(weekTotals.DistanceMeters);
    }

    private static string FormatDistance(double meters) =>
        meters >= 1000 ? $"{meters / 1000:N2} km" : $"{meters:N0} m";

    private static void Fill(
        ObservableCollection<DisplayEntry> target, IReadOnlyList<UsageEntry> source, bool showIcons = false)
    {
        target.Clear();
        var max = source.Count > 0 ? source.Max(e => e.Seconds) : 0;

        foreach (var entry in source)
        {
            target.Add(new DisplayEntry
            {
                ProcessName = entry.ProcessName,
                FormattedDuration = FormatDuration(entry.Seconds),
                Seconds = entry.Seconds,
                PercentOfMax = max > 0 ? entry.Seconds * 100.0 / max : 0,
                Icon = showIcons ? ProcessIconCache.GetIcon(entry.ProcessName) : null
            });
        }
    }

    private static string FormatDuration(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(totalSeconds);
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} Std. {time.Minutes} Min."
            : $"{time.Minutes} Min. {time.Seconds} Sek.";
    }
}
