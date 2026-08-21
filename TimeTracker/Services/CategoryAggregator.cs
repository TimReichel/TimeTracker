namespace TimeTracker.Services;

/// <summary>
/// Fasst Prozess-Nutzungszeiten zu Kategorien zusammen, unter Berücksichtigung sowohl
/// prozessbasierter (<see cref="CategoryMapper.GetCategory"/>) als auch titelbasierter
/// Regeln (<see cref="CategoryMapper.MatchTitleRule"/>). Gemeinsam genutzt von MainWindow
/// (Kategorien-Tab) und DashboardServer (Donut/Wochen-Kategorien), damit beide Ansichten
/// konsistent sind.
/// </summary>
public static class CategoryAggregator
{
    /// <summary>
    /// Für jeden erfassten Fenstertitel wird zuerst eine passende Titel-Regel gesucht (z. B.
    /// "YouTube" -> Unterhaltung, auch wenn der Prozess "chrome" sonst als Browser zählt);
    /// nur die Sekunden eines Prozesses, die keinem Titel zugeordnet werden konnten (z. B. weil
    /// gerade kein Fenstertitel lesbar war), fallen auf die reine Prozess-Kategorie zurück -
    /// so wird nichts doppelt gezählt oder verloren.
    /// </summary>
    public static List<UsageEntry> Aggregate(
        IReadOnlyList<UsageEntry> processTotals,
        IReadOnlyList<(string ProcessName, string WindowTitle, long Seconds)> titleTotals,
        IReadOnlyDictionary<string, string> processOverrides,
        IReadOnlyDictionary<string, string> titleRules)
    {
        var remainderByProcess = processTotals.ToDictionary(e => e.ProcessName, e => e.Seconds);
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
