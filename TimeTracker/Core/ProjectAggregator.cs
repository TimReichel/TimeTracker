namespace TimeTracker.Core;

/// <summary>
/// Ordnet erfasste Zeit Projekten zu. Eine Regel passt, wenn der Fenstertitel oder der
/// Anwendungsname ihr Muster enthält; bei mehreren Treffern gewinnt das längste (spezifischste)
/// Muster. Zeit ohne Treffer landet in <see cref="Unassigned"/>; inaktive Zeit zählt nie.
/// </summary>
public static class ProjectAggregator
{
    public const string Unassigned = "(ohne Projekt)";

    public static string? Match(string processName, string? title, IReadOnlyDictionary<string, string> rules)
    {
        foreach (var (pattern, project) in rules.Where(r => !string.IsNullOrWhiteSpace(r.Key)).OrderByDescending(r => r.Key.Length))
        {
            if ((title is not null && title.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                || processName.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return project;
        }
        return null;
    }

    /// <summary>
    /// Wie <see cref="CategoryAggregator"/>: zuerst die Fenstertitel, danach der titellose Rest je
    /// Prozess (dort kann nur noch eine Regel auf den Anwendungsnamen greifen). Absteigend sortiert,
    /// "(ohne Projekt)" immer zuletzt.
    /// </summary>
    public static List<UsageEntry> Aggregate(
        IReadOnlyList<UsageEntry> processTotals,
        IReadOnlyList<ProcessTitleUsage> titleTotals,
        IReadOnlyDictionary<string, string> rules)
    {
        var remainder = processTotals
            .Where(p => p.Name != CategoryMapper.IdleProcessName)
            .ToDictionary(p => p.Name, p => p.Seconds);
        var totals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        void Add(string project, long seconds) => totals[project] = totals.GetValueOrDefault(project) + seconds;

        foreach (var (process, title, seconds) in titleTotals)
        {
            if (process == CategoryMapper.IdleProcessName)
                continue;
            Add(Match(process, title, rules) ?? Unassigned, seconds);
            if (remainder.TryGetValue(process, out var left))
                remainder[process] = Math.Max(0, left - seconds);
        }

        foreach (var (process, seconds) in remainder)
        {
            if (seconds > 0)
                Add(Match(process, null, rules) ?? Unassigned, seconds);
        }

        return totals
            .Where(kv => kv.Value > 0)
            .Select(kv => new UsageEntry(kv.Key, kv.Value))
            .OrderBy(e => e.Name == Unassigned)
            .ThenByDescending(e => e.Seconds)
            .ToList();
    }
}
