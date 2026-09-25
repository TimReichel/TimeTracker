namespace TimeTracker.Core;

/// <summary>
/// Ordnet bekannte Prozessnamen groben Kategorien zu, damit der Report nicht nur
/// einzelne Anwendungen, sondern auch "wofür verbringe ich meine Zeit" zeigen kann.
/// Unbekannte Prozesse landen in "Sonstiges".
/// </summary>
public static class CategoryMapper
{
    /// <summary>Pseudo-Prozessname, unter dem Idle-Zeit (keine Eingabe) verbucht wird.</summary>
    public const string IdleProcessName = "(inaktiv)";

    /// <summary>Pseudo-Prozessname für automatisch erkannte Meetings (Mikrofon in Teams, Zoom und Co. aktiv).</summary>
    public const string MeetingProcessName = "Meeting (automatisch)";

    public const string IdleCategory = "Inaktiv";
    public const string OtherCategory = "Sonstiges";

    /// <summary>Die festen Kategorien, für die im UI Limits gesetzt werden können.</summary>
    public static readonly string[] FixedCategories =
    {
        "Entwicklung", "Browser", "Kommunikation", "Büro", "System", "Unterhaltung", "Inaktiv", "Sonstiges"
    };

    private static readonly Dictionary<string, string> KnownCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        // Entwicklung
        ["devenv"] = "Entwicklung",
        ["Code"] = "Entwicklung",
        ["rider64"] = "Entwicklung",
        ["pycharm64"] = "Entwicklung",
        ["idea64"] = "Entwicklung",
        ["webstorm64"] = "Entwicklung",
        ["WindowsTerminal"] = "Entwicklung",
        ["powershell"] = "Entwicklung",
        ["pwsh"] = "Entwicklung",
        ["cmd"] = "Entwicklung",
        ["git-bash"] = "Entwicklung",
        ["ClaudeCode"] = "Entwicklung",
        ["Postman"] = "Entwicklung",
        ["Docker Desktop"] = "Entwicklung",
        ["SourceTree"] = "Entwicklung",
        ["GitHubDesktop"] = "Entwicklung",
        ["TablePlus"] = "Entwicklung",
        ["dbeaver"] = "Entwicklung",

        // Browser
        ["chrome"] = "Browser",
        ["msedge"] = "Browser",
        ["firefox"] = "Browser",
        ["brave"] = "Browser",
        ["opera"] = "Browser",
        ["vivaldi"] = "Browser",

        // Kommunikation
        ["Teams"] = "Kommunikation",
        ["ms-teams"] = "Kommunikation",
        ["slack"] = "Kommunikation",
        ["Discord"] = "Kommunikation",
        ["OUTLOOK"] = "Kommunikation",
        ["Zoom"] = "Kommunikation",
        ["Thunderbird"] = "Kommunikation",
        ["WhatsApp"] = "Kommunikation",
        ["Telegram"] = "Kommunikation",
        ["Skype"] = "Kommunikation",

        // Büro / Dokumente
        ["WINWORD"] = "Büro",
        ["EXCEL"] = "Büro",
        ["POWERPNT"] = "Büro",
        ["AcroRd32"] = "Büro",
        ["notepad"] = "Büro",
        ["notepad++"] = "Büro",
        ["ONENOTE"] = "Büro",
        ["Notion"] = "Büro",
        ["Obsidian"] = "Büro",

        // System
        ["explorer"] = "System",
        ["SearchApp"] = "System",
        ["TextInputHost"] = "System",
        ["SystemSettings"] = "System",
        ["TaskManager"] = "System",

        // Unterhaltung
        ["Spotify"] = "Unterhaltung",
        ["vlc"] = "Unterhaltung",
        ["Steam"] = "Unterhaltung",
        ["steamwebhelper"] = "Unterhaltung",
        ["EpicGamesLauncher"] = "Unterhaltung",
        ["Netflix"] = "Unterhaltung",

        // Pseudo-Prozesse: automatisch erkannte Meetings und nachgetragene Abwesenheiten
        [MeetingProcessName] = "Kommunikation",
    };

    /// <summary>
    /// Ermittelt die Kategorie eines Prozesses. Eigene Zuordnungen aus den Nutzereinstellungen
    /// haben Vorrang vor den eingebauten Defaults.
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

    /// <summary>Kategorien, denen man Prozesse zuordnen bzw. Limits setzen kann (ohne Inaktiv).</summary>
    public static IEnumerable<string> AssignableCategories => FixedCategories.Where(c => c != IdleCategory);

    /// <summary>
    /// Prüft, ob ein Fenstertitel eines der konfigurierten Textmuster enthält, und liefert
    /// die zugehörige Kategorie (oder null, wenn keine Regel passt). Reihenfolge bei mehreren
    /// Treffern ist nicht garantiert - im Zweifel möglichst spezifische Muster verwenden.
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
