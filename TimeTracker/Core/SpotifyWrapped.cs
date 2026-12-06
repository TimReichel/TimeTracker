namespace TimeTracker.Core;

/// <summary>
/// Release-Termine von Spotify Wrapped. Die Spotify-Statistik zählt ab dem letzten Release,
/// damit man sieht, wie weit man im laufenden Wrapped-Jahr schon ist.
/// </summary>
public static class SpotifyWrapped
{
    /// <summary>
    /// Geschätzter Release-Termin: Spotify veröffentlicht Wrapped seit Jahren am Mittwoch nach
    /// dem US-Thanksgiving (4. Donnerstag im November) – 2022: 30.11., 2023: 29.11.,
    /// 2024: 4.12., 2025: 3.12. Ein manuell gesetzter Stichtag ersetzt die Schätzung für sein Jahr.
    /// </summary>
    public static DateOnly ReleaseDate(int year, DateOnly? manualDate = null)
    {
        if (manualDate is { } manual && manual.Year == year)
            return manual;

        var novemberFirst = new DateOnly(year, 11, 1);
        var firstThursday = novemberFirst.AddDays(((int)DayOfWeek.Thursday - (int)novemberFirst.DayOfWeek + 7) % 7);
        var thanksgiving = firstThursday.AddDays(21);
        return thanksgiving.AddDays(6); // folgender Mittwoch
    }

    /// <summary>Letzter Wrapped-Release am oder vor <paramref name="today"/> – Beginn des aktuellen Zeitraums.</summary>
    public static DateOnly CurrentPeriodStart(DateOnly today, DateOnly? manualDate = null)
    {
        var thisYear = ReleaseDate(today.Year, manualDate);
        return thisYear <= today ? thisYear : ReleaseDate(today.Year - 1, manualDate);
    }
}
