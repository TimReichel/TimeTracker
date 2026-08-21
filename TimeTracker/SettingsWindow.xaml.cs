using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using TimeTracker.Services;

namespace TimeTracker;

public sealed class LimitRow : INotifyPropertyChanged
{
    public required string Category { get; init; }

    private int _limitMinutes;
    public int LimitMinutes
    {
        get => _limitMinutes;
        set { _limitMinutes = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LimitMinutes))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class ProcessCategoryRow : INotifyPropertyChanged
{
    public required string ProcessName { get; init; }

    private string _category = "Sonstiges";
    public string Category
    {
        get => _category;
        set { _category = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Category))); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class TitleRuleRow
{
    public string Pattern { get; set; } = "";
    public string Category { get; set; } = "";
}

public sealed class SettingsViewModel
{
    public ObservableCollection<LimitRow> LimitRows { get; } = new();
    public ObservableCollection<ProcessCategoryRow> ProcessRows { get; } = new();
    public ObservableCollection<TitleRuleRow> TitleRuleRows { get; } = new();
}

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly UsageDatabase _database;
    private readonly SettingsViewModel _viewModel = new();

    public SettingsWindow(SettingsService settingsService, UsageDatabase database)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _database = database;
        DataContext = _viewModel;

        PopulateFromSettings();
    }

    /// <summary>Füllt die Grids/Felder aus den aktuellen Settings. Auch nach einem Import erneut aufgerufen.</summary>
    private void PopulateFromSettings()
    {
        var settings = _settingsService.Current;

        _viewModel.LimitRows.Clear();
        _viewModel.ProcessRows.Clear();
        _viewModel.TitleRuleRows.Clear();

        // Nur die "echten" Kategorien anzeigen, für die ein Limit sinnvoll ist (nicht Inaktiv/Sonstiges).
        foreach (var category in CategoryMapper.FixedCategories.Where(c => c is not "Inaktiv" and not "Sonstiges"))
        {
            settings.CategoryLimitMinutes.TryGetValue(category, out var minutes);
            _viewModel.LimitRows.Add(new LimitRow { Category = category, LimitMinutes = minutes });
        }

        foreach (var processName in _database.GetDistinctProcessNames())
        {
            var category = CategoryMapper.GetCategory(processName, settings.CategoryOverrides);
            _viewModel.ProcessRows.Add(new ProcessCategoryRow { ProcessName = processName, Category = category });
        }

        foreach (var (pattern, category) in settings.TitleCategoryRules)
        {
            _viewModel.TitleRuleRows.Add(new TitleRuleRow { Pattern = pattern, Category = category });
        }

        IdleThresholdTextBox.Text = settings.IdleThresholdMinutes.ToString();
        DailySummaryEnabledCheckBox.IsChecked = settings.DailySummaryEnabled;
        DailySummaryHourTextBox.Text = settings.DailySummaryHour.ToString();

        ExcludedProcessesListBox.ItemsSource = null;
        ExcludedProcessesListBox.ItemsSource = settings.ExcludedProcesses.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

        SpotifyClientIdTextBox.Text = settings.SpotifyClientId ?? "";
    }

    private void RemoveExcludedButton_Click(object sender, RoutedEventArgs e)
    {
        if (ExcludedProcessesListBox.SelectedItem is not string processName)
            return;

        _settingsService.Current.ExcludedProcesses.Remove(processName);
        _settingsService.Save();
        ExcludedProcessesListBox.ItemsSource = _settingsService.Current.ExcludedProcesses
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void ProcessFilterTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var filter = ProcessFilterTextBox.Text.Trim();
        var view = CollectionViewSource.GetDefaultView(_viewModel.ProcessRows);
        view.Filter = filter.Length == 0
            ? null
            : item => item is ProcessCategoryRow row
                      && row.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var settings = _settingsService.Current;

        foreach (var row in _viewModel.LimitRows)
        {
            settings.CategoryLimitMinutes[row.Category] = row.LimitMinutes;
        }

        foreach (var row in _viewModel.ProcessRows)
        {
            settings.CategoryOverrides[row.ProcessName] = row.Category;
        }

        if (int.TryParse(IdleThresholdTextBox.Text, out var idleMinutes) && idleMinutes > 0)
            settings.IdleThresholdMinutes = idleMinutes;

        settings.DailySummaryEnabled = DailySummaryEnabledCheckBox.IsChecked == true;
        if (int.TryParse(DailySummaryHourTextBox.Text, out var summaryHour) && summaryHour is >= 0 and <= 23)
            settings.DailySummaryHour = summaryHour;

        settings.TitleCategoryRules.Clear();
        foreach (var row in _viewModel.TitleRuleRows)
        {
            if (!string.IsNullOrWhiteSpace(row.Pattern) && !string.IsNullOrWhiteSpace(row.Category))
                settings.TitleCategoryRules[row.Pattern.Trim()] = row.Category.Trim();
        }

        settings.SpotifyClientId = string.IsNullOrWhiteSpace(SpotifyClientIdTextBox.Text)
            ? null
            : SpotifyClientIdTextBox.Text.Trim();

        _settingsService.Save();
        MessageBox.Show(this, "Einstellungen gespeichert.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void PurgeButton_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(RetentionDaysTextBox.Text, out var days) || days <= 0)
        {
            MessageBox.Show(this, "Bitte eine gültige Anzahl Tage angeben.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cutoff = DateOnly.FromDateTime(DateTime.Now).AddDays(-days);
        var confirm = MessageBox.Show(
            this,
            $"Alle Daten vor dem {cutoff:dd.MM.yyyy} werden unwiderruflich gelöscht. Fortfahren?",
            "TimeTracker", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
            return;

        var deleted = _database.DeleteDataOlderThan(cutoff);
        MessageBox.Show(this, $"{deleted} Einträge gelöscht.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ExportSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"timetracker-einstellungen-{DateTime.Now:yyyy-MM-dd}.json",
            Filter = "JSON-Datei (*.json)|*.json",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            System.IO.File.WriteAllText(dialog.FileName, _settingsService.ExportToJson());
            MessageBox.Show(this, "Einstellungen exportiert.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Export fehlgeschlagen: {ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "JSON-Datei (*.json)|*.json"
        };
        if (dialog.ShowDialog() != true)
            return;

        var confirm = MessageBox.Show(
            this,
            "Die importierten Einstellungen ersetzen die aktuellen (Kategorien, Limits, Titel-Regeln, Idle-Schwellwert). Fortfahren?",
            "TimeTracker", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
            return;

        try
        {
            var json = System.IO.File.ReadAllText(dialog.FileName);
            _settingsService.ImportFromJson(json);
            PopulateFromSettings();
            MessageBox.Show(this, "Einstellungen importiert.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Import fehlgeschlagen: {ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
