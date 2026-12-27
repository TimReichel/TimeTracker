namespace TimeTracker.Core;

/// <summary>
/// Maps well-known process names to broad categories so reports can show not only
/// individual applications but also "what do I spend my time on".
/// Unknown processes end up in "Other".
/// </summary>
public static class CategoryMapper
{
    /// <summary>Pseudo process name under which idle time (no input) is recorded.</summary>
    public const string IdleProcessName = "(idle)";

    /// <summary>Pseudo process name for automatically detected meetings (microphone active in Teams, Zoom etc.).</summary>
    public const string MeetingProcessName = "Meeting (auto)";

    public const string IdleCategory = "Idle";
    public const string OtherCategory = "Other";

    /// <summary>The fixed categories for which limits can be set in the UI.</summary>
    public static readonly string[] FixedCategories =
    {
        "Development", "Browser", "Communication", "Office", "System", "Entertainment", "Idle", "Other"
    };

    private static readonly Dictionary<string, string> KnownCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        // Development
        ["devenv"] = "Development",
        ["Code"] = "Development",
        ["rider64"] = "Development",
        ["pycharm64"] = "Development",
        ["idea64"] = "Development",
        ["webstorm64"] = "Development",
        ["WindowsTerminal"] = "Development",
        ["powershell"] = "Development",
        ["pwsh"] = "Development",
        ["cmd"] = "Development",
        ["git-bash"] = "Development",
        ["ClaudeCode"] = "Development",
        ["Postman"] = "Development",
        ["Docker Desktop"] = "Development",
        ["SourceTree"] = "Development",
        ["GitHubDesktop"] = "Development",
        ["TablePlus"] = "Development",
        ["dbeaver"] = "Development",

        // Browser
        ["chrome"] = "Browser",
        ["msedge"] = "Browser",
        ["firefox"] = "Browser",
        ["brave"] = "Browser",
        ["opera"] = "Browser",
        ["vivaldi"] = "Browser",

        // Communication
        ["Teams"] = "Communication",
        ["ms-teams"] = "Communication",
        ["slack"] = "Communication",
        ["Discord"] = "Communication",
        ["OUTLOOK"] = "Communication",
        ["Zoom"] = "Communication",
        ["Thunderbird"] = "Communication",
        ["WhatsApp"] = "Communication",
        ["Telegram"] = "Communication",
        ["Skype"] = "Communication",

        // Office / documents
        ["WINWORD"] = "Office",
        ["EXCEL"] = "Office",
        ["POWERPNT"] = "Office",
        ["AcroRd32"] = "Office",
        ["notepad"] = "Office",
        ["notepad++"] = "Office",
        ["ONENOTE"] = "Office",
        ["Notion"] = "Office",
        ["Obsidian"] = "Office",

        // System
        ["explorer"] = "System",
        ["SearchApp"] = "System",
        ["TextInputHost"] = "System",
        ["SystemSettings"] = "System",
        ["TaskManager"] = "System",

        // Entertainment
        ["Spotify"] = "Entertainment",
        ["vlc"] = "Entertainment",
        ["Steam"] = "Entertainment",
        ["steamwebhelper"] = "Entertainment",
        ["EpicGamesLauncher"] = "Entertainment",
        ["Netflix"] = "Entertainment",

        // Pseudo processes: automatically detected meetings and logged absences
        [MeetingProcessName] = "Communication",
    };

    /// <summary>
    /// Determines the category of a process. User-defined mappings from the settings
    /// take precedence over the built-in defaults.
    /// </summary>
    public static string GetCategory(string processName, IReadOnlyDictionary<string, string>? userOverrides = null)
    {
        if (processName == IdleProcessName)
            return IdleCategory;

        if (userOverrides is not null && userOverrides.TryGetValue(processName, out var overrideCategory))
            return overrideCategory;

        if (KnownCategories.TryGetValue(processName, out var category))
            return category;

        return ManualActivity.FindByProcessName(processName)?.Category ?? OtherCategory;
    }

    /// <summary>Categories that processes can be assigned to and limits set for (without Idle).</summary>
    public static IEnumerable<string> AssignableCategories => FixedCategories.Where(c => c != IdleCategory);

    /// <summary>
    /// Checks whether a window title contains one of the configured text patterns and returns
    /// the matching category (or null if no rule matches). The order for multiple matches
    /// is not guaranteed - prefer specific patterns when in doubt.
    /// </summary>
    public static string? MatchTitleRule(string? title, IReadOnlyDictionary<string, string>? titleRules)
    {
        if (string.IsNullOrEmpty(title) || titleRules is null || titleRules.Count == 0)
            return null;

        foreach (var (pattern, category) in titleRules)
        {
            if (!string.IsNullOrEmpty(pattern) && title.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return category;
        }

        return null;
    }
}
