namespace TimeTracker.Core;

/// <summary>
/// Activity that can be logged after an absence. The time is recorded under a
/// pseudo process name (like an application) - so it flows into categories, limits, goals,
/// projects and reports without special cases. Its category can be changed in the settings
/// like for any application.
/// </summary>
public sealed record ManualActivity(string Label, string Category, string Icon)
{
    public string ProcessName => $"{Label} (logged)";

    public static readonly IReadOnlyList<ManualActivity> All =
    [
        new("Meeting", "Communication", "👥"),
        new("Phone call", "Communication", "📞"),
        new("Offline work", "Office", "📝"),
        new("Learning", "Office", "📚"),
    ];

    public static ManualActivity? FindByProcessName(string processName) =>
        All.FirstOrDefault(a => string.Equals(a.ProcessName, processName, StringComparison.OrdinalIgnoreCase));
}
