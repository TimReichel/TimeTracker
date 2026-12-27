namespace TimeTracker.Core;

/// <summary>
/// Aggregates process usage times into categories, honouring both
/// process-based (<see cref="CategoryMapper.GetCategory"/>) and title-based
/// rules (<see cref="CategoryMapper.MatchTitleRule"/>). Shared by the main window
/// (categories page) and the dashboard (donut/weekly categories) so both views
/// stay consistent.
/// </summary>
public static class CategoryAggregator
{
    /// <summary>
    /// For every recorded window title a matching title rule is looked up first (e.g.
    /// "YouTube" -> Entertainment, even though the process "chrome" otherwise counts as Browser);
    /// only the seconds of a process that could not be attributed to a title (e.g. because
    /// no window title was readable) fall back to the plain process category -
    /// so nothing is counted twice or lost.
    /// </summary>
    public static List<UsageEntry> Aggregate(
        IReadOnlyList<UsageEntry> processTotals,
        IReadOnlyList<ProcessTitleUsage> titleTotals,
        IReadOnlyDictionary<string, string> processOverrides,
        IReadOnlyDictionary<string, string> titleRules)
    {
        var remainderByProcess = processTotals.ToDictionary(e => e.Name, e => e.Seconds);
        var categoryTotals = new Dictionary<string, long>();

        void AddToCategory(string category, long seconds) =>
            categoryTotals[category] = categoryTotals.GetValueOrDefault(category) + seconds;

        foreach (var (processName, windowTitle, seconds) in titleTotals)
        {
            var category = CategoryMapper.MatchTitleRule(windowTitle, titleRules)
                ?? CategoryMapper.GetCategory(processName, processOverrides);
            AddToCategory(category, seconds);

            if (remainderByProcess.TryGetValue(processName, out var remaining))
                remainderByProcess[processName] = Math.Max(0, remaining - seconds);
        }

        foreach (var (processName, seconds) in remainderByProcess)
        {
            if (seconds <= 0)
                continue;
            AddToCategory(CategoryMapper.GetCategory(processName, processOverrides), seconds);
        }

        return categoryTotals
            .Select(kv => new UsageEntry(kv.Key, kv.Value))
            .OrderByDescending(entry => entry.Seconds)
            .ToList();
    }
}
