namespace TimeTracker.Core;

/// <summary>
/// Assigns recorded time to projects. A rule matches if the window title or the
/// application name contains its pattern; with several matches the longest (most specific)
/// pattern wins. Time without a match ends up in <see cref="Unassigned"/>; idle time never counts.
/// </summary>
public static class ProjectAggregator
{
    public const string Unassigned = "(no project)";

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
    /// Like <see cref="CategoryAggregator"/>: window titles first, then the untitled remainder per
    /// process (where only a rule on the application name can match). Sorted descending,
    /// "(no project)" always last.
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
