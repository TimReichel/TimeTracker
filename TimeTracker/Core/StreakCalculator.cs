namespace TimeTracker.Core;

/// <summary>
/// Berechnet, wie viele Tage in Folge alle Kategorie-Tageslimits eingehalten wurden. Reine Logik
/// ohne Datenbankzugriff (vorher eine SQL-Abfrage pro Tag, bis zu 365 Stück) - der Aufrufer lädt den
/// Zeitraum gesammelt und reicht die Kategorie-Summen je Tag herein.
/// </summary>
public static class StreakCalculator
{
    public const int MaxDays = 365;

    /// <summary>
    /// Heute zählt erst, wenn der Tag vorbei ist - daher ab gestern rückwärts. Tage ohne Daten
    /// brechen die Serie nicht (Urlaub, PC aus), drei leere Tage in Folge gelten aber als
    /// "vor Trackingbeginn" und beenden die Suche.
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
}
