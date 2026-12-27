using System.IO;
using System.Text.Json;
using TimeTracker.Core;

namespace TimeTracker.Services;

public enum AppTheme { System, Light, Dark }

/// <summary>Persistent user settings (JSON at %APPDATA%\TimeTracker\settings.json).</summary>
public sealed class AppSettings
{
    /// <summary>Process name -> category; overrides the built-in defaults from <see cref="CategoryMapper"/>.</summary>
    public Dictionary<string, string> CategoryOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Window title substring (case-insensitive) -> category. Takes precedence over the
    /// process category, e.g. "YouTube" in the browser title -> Entertainment.</summary>
    public Dictionary<string, string> TitleCategoryRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Processes that are completely excluded from time tracking.</summary>
    public HashSet<string> ExcludedProcesses { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Category -> daily limit in minutes. 0 or missing = no limit.</summary>
    public Dictionary<string, int> CategoryLimitMinutes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Category -> date of the last limit notification (at most one per day).</summary>
    public Dictionary<string, string> LastLimitNotificationDate { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Category -> minimum goal in minutes per day (e.g. "at least 60 min Learning"). 0 or missing = no goal.</summary>
    public Dictionary<string, int> CategoryGoalMinutes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Category -> date of the last "goal reached" notification (at most one per day).</summary>
    public Dictionary<string, string> LastGoalNotificationDate { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Text pattern -> project. Matches if the window title or the application name contains the
    /// pattern (case-insensitive), e.g. repo name in the VS Code title -> "Client A".</summary>
    public Dictionary<string, string> ProjectRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Only store browser tabs with their title if it contains an entry from
    /// <see cref="BrowserTitleWhitelist"/> - all other tabs count without a title.</summary>
    public bool BrowserTitleFilterEnabled { get; set; }

    /// <summary>Sites whose titles are stored despite the filter (substring, case-insensitive).</summary>
    public List<string> BrowserTitleWhitelist { get; set; } = [.. BrowserTitleFilter.DefaultWhitelist];

    /// <summary>On a match, store only the site name ("YouTube") instead of the full tab title.</summary>
    public bool BrowserTitleSiteNameOnly { get; set; } = true;

    /// <summary>Applies the browser title filter (unchanged if it is switched off).</summary>
    public string? FilterWindowTitle(string processName, string? title) =>
        BrowserTitleFilterEnabled ? BrowserTitleFilter.Apply(processName, title, BrowserTitleWhitelist, BrowserTitleSiteNameOnly) : title;

    public int IdleThresholdMinutes { get; set; } = 2;

    /// <summary>After this many minutes away, ask on return what happened in that time. 0 = never ask.</summary>
    public int AwayPromptMinutes { get; set; } = 15;

    /// <summary>While a call runs in a meeting app (microphone in use), the time counts as a meeting -
    /// even if another window is in front or there is no input.</summary>
    public bool MeetingDetectionEnabled { get; set; } = true;

    /// <summary>Applications whose microphone use counts as a meeting (substring of the program name).</summary>
    public List<string> MeetingApps { get; set; } = [.. DefaultMeetingApps];

    /// <summary>Deliberately without Discord/TeamSpeak: their microphone is mostly used for voice chat while gaming,
    /// not in meetings. Anyone using Discord for calls can add it themselves.
    /// "CiscoCollabHost"/"atmgr" are the Webex processes.</summary>
    public static readonly string[] DefaultMeetingApps =
        ["Teams", "Zoom", "Webex", "CiscoCollabHost", "atmgr", "Skype", "Slack", "GoToMeeting"];

    /// <summary>During a focus session, show a subtle hint once per application if it belongs to a
    /// distracting category.</summary>
    public bool FocusDistractionHintEnabled { get; set; } = true;

    public HashSet<string> FocusDistractionCategories { get; set; } = new(["Entertainment"], StringComparer.OrdinalIgnoreCase);

    public bool DailySummaryEnabled { get; set; } = true;

    /// <summary>Download and install new GitHub releases automatically.</summary>
    public bool AutoUpdateEnabled { get; set; } = true;
    public int DailySummaryHour { get; set; } = 20;
    public string? LastDailySummaryDate { get; set; }

    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;

    public AppTheme Theme { get; set; } = AppTheme.System;

    public string? LastAutoBackupDate { get; set; }
    public string? LastWeeklyReportDate { get; set; }

    /// <summary>Client ID of your own Spotify app (developer.spotify.com/dashboard).</summary>
    public string? SpotifyClientId { get; set; }

    /// <summary>Refresh token after a successful login (PKCE - no client secret needed or stored).</summary>
    public string? SpotifyRefreshToken { get; set; }

    /// <summary>Manual Wrapped release date (yyyy-MM-dd). Replaces the automatic estimate
    /// for its year; null = automatic (Wednesday after US Thanksgiving).</summary>
    public string? SpotifyWrappedDate { get; set; }

    /// <summary>Replaces null collections (e.g. from a hand-edited export file with
    /// "Field": null) with empty instances and clamps numbers to valid ranges.</summary>
    public void Normalize()
    {
        CategoryOverrides = new(CategoryOverrides ?? [], StringComparer.OrdinalIgnoreCase);
        TitleCategoryRules = new(TitleCategoryRules ?? [], StringComparer.OrdinalIgnoreCase);
        ExcludedProcesses = new(ExcludedProcesses ?? [], StringComparer.OrdinalIgnoreCase);
        CategoryLimitMinutes = new(CategoryLimitMinutes ?? [], StringComparer.OrdinalIgnoreCase);
        LastLimitNotificationDate = new(LastLimitNotificationDate ?? [], StringComparer.OrdinalIgnoreCase);
        CategoryGoalMinutes = new(CategoryGoalMinutes ?? [], StringComparer.OrdinalIgnoreCase);
        LastGoalNotificationDate = new(LastGoalNotificationDate ?? [], StringComparer.OrdinalIgnoreCase);
        ProjectRules = new(ProjectRules ?? [], StringComparer.OrdinalIgnoreCase);
        FocusDistractionCategories = new(FocusDistractionCategories ?? [], StringComparer.OrdinalIgnoreCase);
        MigrateLegacyNames();
        MeetingApps = (MeetingApps ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        BrowserTitleWhitelist = (BrowserTitleWhitelist ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        IdleThresholdMinutes = Math.Clamp(IdleThresholdMinutes, 1, 120);
        AwayPromptMinutes = Math.Clamp(AwayPromptMinutes, 0, 480);
        DailySummaryHour = Math.Clamp(DailySummaryHour, 0, 23);
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 240);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 120);
    }

    /// <summary>Renames the German category and pseudo process names of versions up to 2.4
    /// (see <see cref="LegacyNames"/>). Idempotent, so it also covers imported old exports.</summary>
    private void MigrateLegacyNames()
    {
        CategoryOverrides = RenameKeys(CategoryOverrides, LegacyNames.ProcessName);
        foreach (var key in CategoryOverrides.Keys.ToList())
            CategoryOverrides[key] = LegacyNames.Category(CategoryOverrides[key]);
        foreach (var key in TitleCategoryRules.Keys.ToList())
            TitleCategoryRules[key] = LegacyNames.Category(TitleCategoryRules[key]);
        CategoryLimitMinutes = RenameKeys(CategoryLimitMinutes, LegacyNames.Category);
        CategoryGoalMinutes = RenameKeys(CategoryGoalMinutes, LegacyNames.Category);
        LastLimitNotificationDate = RenameKeys(LastLimitNotificationDate, LegacyNames.Category);
        LastGoalNotificationDate = RenameKeys(LastGoalNotificationDate, LegacyNames.Category);
        FocusDistractionCategories = new(FocusDistractionCategories.Select(LegacyNames.Category), StringComparer.OrdinalIgnoreCase);
        ExcludedProcesses = new(ExcludedProcesses.Select(LegacyNames.ProcessName), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Renames dictionary keys; if old and new key both exist, the new one wins.</summary>
    private static Dictionary<string, T> RenameKeys<T>(Dictionary<string, T> source, Func<string, string> rename)
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source.Where(e => rename(e.Key) == e.Key))
            result[key] = value;
        foreach (var (key, value) in source.Where(e => rename(e.Key) != e.Key))
            result.TryAdd(rename(key), value);
        return result;
    }

    /// <summary>All category names freely assigned by the user (for colours and selection lists).</summary>
    public IEnumerable<string> CustomCategories =>
        CategoryOverrides.Values.Concat(TitleCategoryRules.Values)
            .Where(c => !CategoryMapper.FixedCategories.Contains(c, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Loads and saves <see cref="AppSettings"/>. Writes go through <see cref="Update"/>:
/// under a lock and atomically (temporary file first, then rename) so that a crash or
/// two simultaneous saves never leave a half-written settings.json behind.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly object _lock = new();

    public AppSettings Current { get; private set; }

    /// <summary>After every save (also after an import).</summary>
    public event Action? Changed;

    public SettingsService(string filePath)
    {
        _filePath = filePath;
        Current = Load();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath)) ?? new AppSettings();
                settings.Normalize();
                return settings;
            }
        }
        catch
        {
            // Corrupt file -> continue with defaults instead of crashing.
        }
        return new AppSettings();
    }

    /// <summary>Changes the settings and saves them immediately.</summary>
    public void Update(Action<AppSettings> change)
    {
        lock (_lock)
        {
            change(Current);
            WriteToDisk();
        }
        Changed?.Invoke();
    }

    public void Save() => Update(_ => { });

    private void WriteToDisk()
    {
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(Current, JsonOptions));
        File.Move(tempPath, _filePath, overwrite: true);
    }

    public string ExportToJson()
    {
        lock (_lock)
            return JsonSerializer.Serialize(Current, JsonOptions);
    }

    /// <summary>Applies previously exported settings. The Spotify login (refresh token) is
    /// kept - it belongs to this PC, not in an export file.</summary>
    public void ImportFromJson(string json)
    {
        var imported = JsonSerializer.Deserialize<AppSettings>(json)
            ?? throw new InvalidOperationException("The file does not contain valid TimeTracker settings.");
        imported.Normalize();
        lock (_lock)
        {
            imported.SpotifyRefreshToken = Current.SpotifyRefreshToken;
            Current = imported;
            WriteToDisk();
        }
        Changed?.Invoke();
    }

    /// <summary>Shared "is a periodic task due?" check (backup, weekly report).</summary>
    public static bool IsDue(string? lastRunDate, DateOnly today, int intervalDays)
    {
        if (lastRunDate is null || !DateOnly.TryParse(lastRunDate, out var lastRun))
            return true;
        return today.DayNumber - lastRun.DayNumber >= intervalDays;
    }
}
