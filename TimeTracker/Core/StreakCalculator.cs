namespace TimeTracker.Core;

/// <summary>
/// Calculates how many days in a row all daily category limits were kept. Pure logic
/// without database access (previously one SQL query per day, up to 365 of them) - the caller loads the
/// period in one go and passes in the category totals per day.
/// </summary>
public static class StreakCalculator
{
    public const int MaxDays = 365;

    /// <summary>
    /// Today only counts once the day is over - hence backwards from yesterday. Days without data
    /// do not break the streak (holiday, PC off), but three empty days in a row count as
    /// "before tracking started" and end the search.
    /// </summary>
    public static int Compute(
        IReadOnlyDictionary<DateOnly, Dictionary<string, long>> categorySecondsByDay,
        IReadOnlyDictionary<string, int> limitMinutes,
        DateOnly today)
    {
        var activeLimits = limitMinutes.Where(kv => kv.Value > 0).ToList();
        if (activeLimits.Count == 0)
            return 0;

        var streak = 0;
        var consecutiveEmptyDays = 0;
        for (var date = today.AddDays(-1); streak < MaxDays; date = date.AddDays(-1))
        {
            if (!categorySecondsByDay.TryGetValue(date, out var secondsByCategory))
            {
                if (++consecutiveEmptyDays >= 3)
                    break;
                continue;
            }
            consecutiveEmptyDays = 0;

            var exceeded = activeLimits.Any(limit =>
                secondsByCategory.TryGetValue(limit.Key, out var seconds) && seconds >= limit.Value * 60L);
            if (exceeded)
                break;

            streak++;
        }

        return streak;
    }

    /// <summary>
    /// Days in a row on which all minimum goals were reached. Unlike limits, today already counts
    /// once the goals are reached; a today that has not reached them yet does not break the streak
    /// (the day is still running). Days without data are skipped as with limits.
    /// </summary>
    public static int ComputeGoals(
        IReadOnlyDictionary<DateOnly, Dictionary<string, long>> categorySecondsByDay,
        IReadOnlyDictionary<string, int> goalMinutes,
        DateOnly today)
    {
        var activeGoals = goalMinutes.Where(kv => kv.Value > 0).ToList();
        if (activeGoals.Count == 0)
            return 0;

        bool AllMet(Dictionary<string, long> seconds) =>
            activeGoals.All(goal => seconds.TryGetValue(goal.Key, out var s) && s >= goal.Value * 60L);

        var streak = categorySecondsByDay.TryGetValue(today, out var todaySeconds) && AllMet(todaySeconds) ? 1 : 0;
        var consecutiveEmptyDays = 0;
        for (var date = today.AddDays(-1); streak < MaxDays; date = date.AddDays(-1))
        {
            if (!categorySecondsByDay.TryGetValue(date, out var secondsByCategory))
            {
                if (++consecutiveEmptyDays >= 3)
                    break;
                continue;
            }
            consecutiveEmptyDays = 0;

            if (!AllMet(secondsByCategory))
                break;
            streak++;
        }

        return streak;
    }
}
