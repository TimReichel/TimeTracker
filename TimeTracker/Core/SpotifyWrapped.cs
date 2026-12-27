namespace TimeTracker.Core;

/// <summary>
/// Release dates of Spotify Wrapped. The Spotify statistics count from the latest release
/// so you can see how far along you are in the current Wrapped year.
/// </summary>
public static class SpotifyWrapped
{
    /// <summary>
    /// Estimated release date: for years Spotify has published Wrapped on the Wednesday after
    /// US Thanksgiving (4th Thursday in November) - 2022: Nov 30, 2023: Nov 29,
    /// 2024: Dec 4, 2025: Dec 3. A manually set date replaces the estimate for its year.
    /// </summary>
    public static DateOnly ReleaseDate(int year, DateOnly? manualDate = null)
    {
        if (manualDate is { } manual && manual.Year == year)
            return manual;

        var novemberFirst = new DateOnly(year, 11, 1);
        var firstThursday = novemberFirst.AddDays(((int)DayOfWeek.Thursday - (int)novemberFirst.DayOfWeek + 7) % 7);
        var thanksgiving = firstThursday.AddDays(21);
        return thanksgiving.AddDays(6); // following Wednesday
    }

    /// <summary>Latest Wrapped release on or before <paramref name="today"/> - start of the current period.</summary>
    public static DateOnly CurrentPeriodStart(DateOnly today, DateOnly? manualDate = null)
    {
        var thisYear = ReleaseDate(today.Year, manualDate);
        return thisYear <= today ? thisYear : ReleaseDate(today.Year - 1, manualDate);
    }
}
