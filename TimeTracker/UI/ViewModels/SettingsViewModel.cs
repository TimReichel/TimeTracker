using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;
using TimeTracker.Services.Updates;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

public sealed partial class LimitRow(string category, double? minutes, Action onChanged) : ObservableObject
{
    public string Category { get; } = category;

    [ObservableProperty] private double? _minutes = minutes;

    partial void OnMinutesChanged(double? value) => onChanged();
}

public sealed partial class ProcessCategoryRow(string processName, string category, Action<ProcessCategoryRow> onChanged) : ObservableObject
{
    public string ProcessName { get; } = processName;

    [ObservableProperty] private string _category = category;

    partial void OnCategoryChanged(string value) => onChanged(this);
}

public sealed partial class TitleRuleRow(string pattern, string category, Action onChanged) : ObservableObject
{
    [ObservableProperty] private string _pattern = pattern;
    [ObservableProperty] private string _category = category;

    partial void OnPatternChanged(string value) => onChanged();
    partial void OnCategoryChanged(string value) => onChanged();
}

public sealed partial class CategoryToggleRow(string category, bool isChecked, Action onChanged) : ObservableObject
{
    public string Category { get; } = category;

    [ObservableProperty] private bool _isChecked = isChecked;

    partial void OnIsCheckedChanged(bool value) => onChanged();
}

/// <summary>
/// All settings on one page; changes are saved immediately (no "Save" button
/// that you could forget).
/// </summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly SettingsService _settings;
    private readonly UsageDatabase _database;
    private readonly SpotifyAuthService _spotifyAuth;
    private readonly ThemeService _theme;
    private readonly AppCommands _commands;
    private readonly AppPaths _paths;
    private readonly UpdateService _updates;
    private bool _loading;

    public SettingsViewModel(
        SettingsService settings, UsageDatabase database, SpotifyAuthService spotifyAuth,
        ThemeService theme, AppCommands commands, AppPaths paths, UpdateService updates)
    {
        _updates = updates;
        _settings = settings;
        _database = database;
        _spotifyAuth = spotifyAuth;
        _theme = theme;
        _commands = commands;
        _paths = paths;
    }

    public override string Title => "Settings";
    public override SymbolRegular Icon => SymbolRegular.Settings24;
    public override AppPage Page => AppPage.Settings;

    public string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
    public string DataFolder => _paths.Root;
    public string SpotifyRedirectUri => SpotifyAuthService.RedirectUri;

    public ObservableCollection<LimitRow> Limits { get; } = [];
    public ObservableCollection<LimitRow> Goals { get; } = [];
    public ObservableCollection<TitleRuleRow> ProjectRules { get; } = [];
    public ObservableCollection<CategoryToggleRow> DistractionCategories { get; } = [];
    public ObservableCollection<ProcessCategoryRow> Processes { get; } = [];
    public ObservableCollection<TitleRuleRow> TitleRules { get; } = [];
    public ObservableCollection<string> Excluded { get; } = [];

    public IEnumerable<string> Categories =>
        CategoryMapper.AssignableCategories.Concat(_settings.Current.CustomCategories).Distinct(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty] private bool _autostart;
    [ObservableProperty] private bool _autoUpdateEnabled;
    [ObservableProperty] private string _updateStatus = DefaultUpdateStatus;
    [ObservableProperty] private int _themeIndex;
    [ObservableProperty] private double? _idleMinutes;
    [ObservableProperty] private bool _dailySummaryEnabled;
    [ObservableProperty] private double? _dailySummaryHour;
    [ObservableProperty] private double? _focusMinutes;
    [ObservableProperty] private double? _breakMinutes;
    [ObservableProperty] private double? _awayPromptMinutes;
    [ObservableProperty] private bool _meetingDetectionEnabled;
    [ObservableProperty] private string _meetingApps = "";
    [ObservableProperty] private bool _focusDistractionHintEnabled;
    [ObservableProperty] private bool _browserTitleFilterEnabled;
    [ObservableProperty] private string _browserTitleWhitelist = "";
    [ObservableProperty] private bool _browserTitleSiteNameOnly;
    [ObservableProperty] private string _spotifyClientId = "";
    [ObservableProperty] private bool _spotifyConnected;
    [ObservableProperty] private DateTime? _spotifyWrappedDate;
    [ObservableProperty] private string _spotifyWrappedInfo = "";
    [ObservableProperty] private double? _retentionDays = 365;
    [ObservableProperty] private string _processFilter = "";
    [ObservableProperty] private IEnumerable<ProcessCategoryRow> _filteredProcesses = [];

    public override void Refresh()
    {
        _loading = true;
        try
        {
            var s = _settings.Current;
            Autostart = AutostartManager.IsEnabled();
            AutoUpdateEnabled = s.AutoUpdateEnabled;
            ThemeIndex = (int)s.Theme;
            IdleMinutes = s.IdleThresholdMinutes;
            DailySummaryEnabled = s.DailySummaryEnabled;
            DailySummaryHour = s.DailySummaryHour;
            FocusMinutes = s.FocusMinutes;
            BreakMinutes = s.BreakMinutes;
            SpotifyClientId = s.SpotifyClientId ?? "";
            AwayPromptMinutes = s.AwayPromptMinutes;
            MeetingDetectionEnabled = s.MeetingDetectionEnabled;
            MeetingApps = string.Join(", ", s.MeetingApps);
            FocusDistractionHintEnabled = s.FocusDistractionHintEnabled;
            BrowserTitleFilterEnabled = s.BrowserTitleFilterEnabled;
            BrowserTitleWhitelist = string.Join(", ", s.BrowserTitleWhitelist);
            BrowserTitleSiteNameOnly = s.BrowserTitleSiteNameOnly;
            SpotifyConnected = _spotifyAuth.IsConnected;
            SpotifyWrappedDate = DateOnly.TryParse(s.SpotifyWrappedDate, CultureInfo.InvariantCulture, out var wrapped)
                ? wrapped.ToDateTime(TimeOnly.MinValue) : null;
            UpdateSpotifyWrappedInfo();

            Limits.Clear();
            foreach (var category in CategoryMapper.AssignableCategories.Where(c => c != CategoryMapper.OtherCategory)
                         .Concat(s.CustomCategories).Distinct(StringComparer.OrdinalIgnoreCase))
                Limits.Add(new LimitRow(category, s.CategoryLimitMinutes.GetValueOrDefault(category), SaveLimits));

            Goals.Clear();
            foreach (var category in CategoryMapper.AssignableCategories.Where(c => c != CategoryMapper.OtherCategory)
                         .Concat(s.CustomCategories).Distinct(StringComparer.OrdinalIgnoreCase))
                Goals.Add(new LimitRow(category, s.CategoryGoalMinutes.GetValueOrDefault(category), SaveGoals));

            DistractionCategories.Clear();
            foreach (var category in CategoryMapper.AssignableCategories.Concat(s.CustomCategories).Distinct(StringComparer.OrdinalIgnoreCase))
                DistractionCategories.Add(new CategoryToggleRow(category, s.FocusDistractionCategories.Contains(category), SaveDistractionCategories));

            ProjectRules.Clear();
            foreach (var (pattern, project) in s.ProjectRules.OrderBy(r => r.Value, StringComparer.OrdinalIgnoreCase))
                ProjectRules.Add(new TitleRuleRow(pattern, project, SaveProjectRules));

            Processes.Clear();
            foreach (var process in _database.GetDistinctProcessNames())
                Processes.Add(new ProcessCategoryRow(process, CategoryMapper.GetCategory(process, s.CategoryOverrides), SaveProcessCategory));
            ApplyProcessFilter();

            TitleRules.Clear();
            foreach (var (pattern, category) in s.TitleCategoryRules)
                TitleRules.Add(new TitleRuleRow(pattern, category, SaveTitleRules));

            Excluded.Clear();
            foreach (var process in s.ExcludedProcesses.Order(StringComparer.OrdinalIgnoreCase))
                Excluded.Add(process);

            OnPropertyChanged(nameof(Categories));
        }
        finally
        {
            _loading = false;
        }
    }

    // ------------------------------------------------------------------ General

    partial void OnAutostartChanged(bool value)
    {
        if (_loading || value == AutostartManager.IsEnabled())
            return;

        if (value && IsRunningFromBuildOutput()
            && !_commands.Confirm("This TimeTracker.exe is in a bin\\Debug or bin\\Release folder. Autostart "
                                  + "points exactly at this file and breaks after a rebuild. Better: \"dotnet publish\" "
                                  + "into a fixed folder.\n\nUse this path anyway?"))
        {
            SetWithoutSaving(() => Autostart = false);
            return;
        }

        try
        {
            AutostartManager.SetEnabled(value);
        }
        catch (Exception ex)
        {
            _commands.ShowError($"Autostart could not be changed: {ex.Message}");
            SetWithoutSaving(() => Autostart = AutostartManager.IsEnabled());
        }
    }

    private const string DefaultUpdateStatus =
        "Checks GitHub for new releases every few hours, verifies the download and restarts TimeTracker "
        + "when you are not using it (no focus timer, not paused, window closed).";

    partial void OnAutoUpdateEnabledChanged(bool value) => Save(s => s.AutoUpdateEnabled = value);

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        UpdateStatus = "Checking for updates …";
        UpdateStatus = await _updates.CheckNowAsync();
    }

    private static bool IsRunningFromBuildOutput()
    {
        var path = Environment.ProcessPath ?? "";
        return (path.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase)
                || path.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase))
               && !path.Contains(@"\publish\", StringComparison.OrdinalIgnoreCase);
    }

    partial void OnThemeIndexChanged(int value)
    {
        if (_loading || value < 0)
            return;
        _settings.Update(s => s.Theme = (AppTheme)value);
        _theme.Apply();
        if (_commands.MainWindowIfOpen is { } window)
            _theme.Watch(window);
    }

    partial void OnIdleMinutesChanged(double? value) => Save(s => s.IdleThresholdMinutes = (int)(value ?? 2));
    partial void OnDailySummaryEnabledChanged(bool value) => Save(s => s.DailySummaryEnabled = value);
    partial void OnDailySummaryHourChanged(double? value) => Save(s => s.DailySummaryHour = (int)(value ?? 20));
    partial void OnFocusMinutesChanged(double? value) => Save(s => s.FocusMinutes = (int)(value ?? 25));
    partial void OnBreakMinutesChanged(double? value) => Save(s => s.BreakMinutes = (int)(value ?? 5));
    partial void OnAwayPromptMinutesChanged(double? value) => Save(s => s.AwayPromptMinutes = (int)(value ?? 0));
    partial void OnMeetingDetectionEnabledChanged(bool value) => Save(s => s.MeetingDetectionEnabled = value);
    partial void OnFocusDistractionHintEnabledChanged(bool value) => Save(s => s.FocusDistractionHintEnabled = value);

    partial void OnMeetingAppsChanged(string value) => Save(s =>
        s.MeetingApps = value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList());

    [RelayCommand]
    private void ResetMeetingApps() => MeetingApps = string.Join(", ", AppSettings.DefaultMeetingApps);

    partial void OnSpotifyClientIdChanged(string value) =>
        Save(s => s.SpotifyClientId = string.IsNullOrWhiteSpace(value) ? null : value.Trim());

    partial void OnSpotifyWrappedDateChanged(DateTime? value)
    {
        Save(s => s.SpotifyWrappedDate = value is { } date
            ? DateOnly.FromDateTime(date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null);
        UpdateSpotifyWrappedInfo();
    }

    [RelayCommand]
    private void ResetSpotifyWrappedDate() => SpotifyWrappedDate = null;

    private void UpdateSpotifyWrappedInfo()
    {
        var start = SpotifyWrapped.CurrentPeriodStart(DateOnly.FromDateTime(DateTime.Now),
            SpotifyWrappedDate is { } manual ? DateOnly.FromDateTime(manual) : null);
        SpotifyWrappedInfo = SpotifyWrappedDate is null
            ? $"Automatic: Wrapped {start.Year} on {Formatting.Date(start)} (Wednesday after US Thanksgiving)"
            : $"Statistics count since {Formatting.Date(start)}";
    }

    private void Save(Action<AppSettings> change)
    {
        if (_loading)
            return;
        _settings.Update(s =>
        {
            change(s);
            s.Normalize();
        });
    }

    private void SetWithoutSaving(Action set)
    {
        _loading = true;
        try { set(); } finally { _loading = false; }
    }

    // ------------------------------------------------------------------ Categories & limits

    private void SaveLimits() => Save(s =>
    {
        foreach (var row in Limits)
            s.CategoryLimitMinutes[row.Category] = Math.Max(0, (int)(row.Minutes ?? 0));
    });

    private void SaveGoals() => Save(s =>
    {
        foreach (var row in Goals)
            s.CategoryGoalMinutes[row.Category] = Math.Max(0, (int)(row.Minutes ?? 0));
    });

    private void SaveDistractionCategories() => Save(s =>
        s.FocusDistractionCategories = new(DistractionCategories.Where(c => c.IsChecked).Select(c => c.Category), StringComparer.OrdinalIgnoreCase));

    private void SaveProjectRules() => Save(s =>
    {
        s.ProjectRules.Clear();
        foreach (var rule in ProjectRules.Where(r => !string.IsNullOrWhiteSpace(r.Pattern) && !string.IsNullOrWhiteSpace(r.Category)))
            s.ProjectRules[rule.Pattern.Trim()] = rule.Category.Trim();
    });

    [RelayCommand]
    private void AddProjectRule() => ProjectRules.Add(new TitleRuleRow("", "", SaveProjectRules));

    [RelayCommand]
    private void RemoveProjectRule(TitleRuleRow? rule)
    {
        if (rule is null)
            return;
        ProjectRules.Remove(rule);
        SaveProjectRules();
    }

    private void SaveProcessCategory(ProcessCategoryRow row)
    {
        if (string.IsNullOrWhiteSpace(row.Category))
            return;
        Save(s => s.CategoryOverrides[row.ProcessName] = row.Category.Trim());
    }

    partial void OnProcessFilterChanged(string value) => ApplyProcessFilter();

    private void ApplyProcessFilter()
    {
        var term = ProcessFilter.Trim();
        FilteredProcesses = term.Length == 0
            ? Processes.ToList()
            : Processes.Where(p => p.ProcessName.Contains(term, StringComparison.OrdinalIgnoreCase)
                                   || p.Category.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void SaveTitleRules() => Save(s =>
    {
        s.TitleCategoryRules.Clear();
        foreach (var rule in TitleRules.Where(r => !string.IsNullOrWhiteSpace(r.Pattern) && !string.IsNullOrWhiteSpace(r.Category)))
            s.TitleCategoryRules[rule.Pattern.Trim()] = rule.Category.Trim();
    });

    [RelayCommand]
    private void AddTitleRule() => TitleRules.Add(new TitleRuleRow("", "Entertainment", SaveTitleRules));

    [RelayCommand]
    private void RemoveTitleRule(TitleRuleRow? rule)
    {
        if (rule is null)
            return;
        TitleRules.Remove(rule);
        SaveTitleRules();
    }

    // ------------------------------------------------------------------ Privacy

    partial void OnBrowserTitleFilterEnabledChanged(bool value) => Save(s => s.BrowserTitleFilterEnabled = value);
    partial void OnBrowserTitleSiteNameOnlyChanged(bool value) => Save(s => s.BrowserTitleSiteNameOnly = value);

    partial void OnBrowserTitleWhitelistChanged(string value) => Save(s =>
        s.BrowserTitleWhitelist = value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList());

    [RelayCommand]
    private void ResetBrowserTitleWhitelist() => BrowserTitleWhitelist = string.Join(", ", BrowserTitleFilter.DefaultWhitelist);

    /// <summary>Applies the browser title filter to all data already stored.</summary>
    [RelayCommand]
    private void CleanBrowserTitles()
    {
        var s = _settings.Current;
        var whitelist = s.BrowserTitleWhitelist.ToList();
        var siteNameOnly = s.BrowserTitleSiteNameOnly;
        var kept = whitelist.Count == 0 ? "none" : string.Join(", ", whitelist);
        var mode = siteNameOnly ? "as site name only" : "with full title";
        if (!_commands.Confirm($"All browser titles stored so far will be cleaned up: only tabs with {kept} are kept ({mode}), "
                               + "all other tab names are removed permanently. The tracked time is kept.\n\n"
                               + "Older database backups are not affected. Continue?"))
            return;

        try
        {
            var changed = _database.RewriteWindowTitles(BrowserTitleFilter.BrowserProcesses,
                (process, title) => BrowserTitleFilter.Apply(process, title, whitelist, siteNameOnly));
            _commands.ShowInfo(changed == 0
                ? "No browser titles to clean up."
                : $"{Formatting.Number(changed)} entries cleaned up.");
        }
        catch (Exception ex)
        {
            _commands.ShowError($"Cleanup failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void RemoveExcluded(string? process)
    {
        if (process is null)
            return;
        _settings.Update(s => s.ExcludedProcesses.Remove(process));
        Excluded.Remove(process);
    }

    // ------------------------------------------------------------------ Spotify

    [RelayCommand]
    private async Task ConnectSpotifyAsync()
    {
        await _commands.ConnectSpotifyAsync();
        SpotifyConnected = _spotifyAuth.IsConnected;
    }

    [RelayCommand]
    private void DisconnectSpotify()
    {
        _commands.DisconnectSpotify();
        SpotifyConnected = false;
    }

    [RelayCommand]
    private static void OpenSpotifyDeveloper() => AppCommands.OpenExternal("https://developer.spotify.com/dashboard");

    // ------------------------------------------------------------------ Data

    [RelayCommand]
    private void Backup() => _commands.BackupDatabaseInteractive();

    [RelayCommand]
    private void OpenBackupFolder() => _commands.OpenBackupFolder();

    [RelayCommand]
    private void OpenDataFolder() => AppCommands.OpenExternal(_paths.Root);

    [RelayCommand]
    private void WeeklyReport() => _commands.CreateWeeklyReport();

    [RelayCommand]
    private void Purge()
    {
        var days = (int)(RetentionDays ?? 0);
        if (days <= 0)
            return;

        var cutoff = DateOnly.FromDateTime(DateTime.Now).AddDays(-days);
        if (!_commands.Confirm($"All tracked data before {Formatting.Date(cutoff)} will be deleted permanently. Continue?"))
            return;

        var deleted = _database.DeleteDataOlderThan(cutoff);
        _commands.ShowInfo($"{Formatting.Number(deleted)} entries deleted.");
    }

    [RelayCommand]
    private void ExportSettings()
    {
        var dialog = new SaveFileDialog
        {
            FileName = $"timetracker-settings-{DateTime.Now:yyyy-MM-dd}.json",
            Filter = "JSON file (*.json)|*.json",
        };
        if (dialog.ShowDialog(_commands.MainWindowIfOpen) != true)
            return;

        try
        {
            File.WriteAllText(dialog.FileName, _settings.ExportToJson());
        }
        catch (Exception ex)
        {
            _commands.ShowError($"Export failed: {ex.Message}");
        }
    }

    [RelayCommand]
    private void ImportSettings()
    {
        var dialog = new OpenFileDialog { Filter = "JSON file (*.json)|*.json" };
        if (dialog.ShowDialog(_commands.MainWindowIfOpen) != true)
            return;
        if (!_commands.Confirm("The imported settings replace the current ones (categories, limits, rules, timers). Continue?"))
            return;

        try
        {
            _settings.ImportFromJson(File.ReadAllText(dialog.FileName));
            _theme.Apply();
            Refresh();
        }
        catch (Exception ex)
        {
            _commands.ShowError($"Import failed: {ex.Message}");
        }
    }
}
