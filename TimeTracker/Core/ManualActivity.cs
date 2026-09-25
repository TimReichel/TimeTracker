namespace TimeTracker.Core;

/// <summary>
/// Tätigkeit, die nach einer Abwesenheit nachgetragen werden kann. Die Zeit wird unter einem
/// Pseudo-Prozessnamen verbucht (wie eine Anwendung) - so wirkt sie ohne Sonderfälle in
/// Kategorien, Limits, Zielen, Projekten und Berichten. Die Kategorie lässt sich wie bei jeder
/// Anwendung in den Einstellungen umstellen.
/// </summary>
public sealed record ManualActivity(string Label, string Category, string Icon)
{
    public string ProcessName => $"{Label} (nachgetragen)";

    public static readonly IReadOnlyList<ManualActivity> All =
    [
        new("Meeting", "Kommunikation", "👥"),
        new("Telefonat", "Kommunikation", "📞"),
        new("Offline-Arbeit", "Büro", "📝"),
        new("Lernen", "Büro", "📚"),
    ];

    public static ManualActivity? FindByProcessName(string processName) =>
        All.FirstOrDefault(a => string.Equals(a.ProcessName, processName, StringComparison.OrdinalIgnoreCase));
}
