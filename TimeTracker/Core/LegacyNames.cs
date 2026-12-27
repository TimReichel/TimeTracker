namespace TimeTracker.Core;

/// <summary>
/// Names that versions up to 2.4 stored in German (the UI used to be German). Settings and
/// database are migrated once to the English names so existing history, limits, goals and
/// overrides keep working.
/// </summary>
public static class LegacyNames
{
    /// <summary>Old built-in category name -> new name.</summary>
    public static readonly IReadOnlyDictionary<string, string> Categories =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Entwicklung"] = "Development",
            ["Kommunikation"] = "Communication",
            ["Büro"] = "Office",
            ["Unterhaltung"] = "Entertainment",
            ["Inaktiv"] = "Idle",
            ["Sonstiges"] = "Other",
        };

    /// <summary>Old pseudo process name (stored in the usage tables) -> new name.</summary>
    public static readonly IReadOnlyDictionary<string, string> ProcessNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["(inaktiv)"] = CategoryMapper.IdleProcessName,
            ["Meeting (automatisch)"] = CategoryMapper.MeetingProcessName,
            ["Meeting (nachgetragen)"] = "Meeting (logged)",
            ["Telefonat (nachgetragen)"] = "Phone call (logged)",
            ["Offline-Arbeit (nachgetragen)"] = "Offline work (logged)",
            ["Lernen (nachgetragen)"] = "Learning (logged)",
        };

    public static string Category(string name) => Categories.TryGetValue(name, out var renamed) ? renamed : name;

    public static string ProcessName(string name) => ProcessNames.TryGetValue(name, out var renamed) ? renamed : name;
}
