using System.Globalization;

namespace TimeTracker.Core;

/// <summary>Listening time of a decade (e.g. "2000s").</summary>
public record DecadeShare(string Label, int StartYear, long Seconds);

/// <summary>
/// Music profile of a period: listening age, decades and genres, each weighted by listening time.
/// <paramref name="DatedSeconds"/> / <paramref name="GenreSeconds"/> = listening time for which a
/// release year / genres are known (basis of the shares).
/// </summary>
public record MusicProfile(
    long TotalSeconds,
    long DatedSeconds,
    int? MedianReleaseYear,
    int? AverageReleaseYear,
    int? ListeningAge,
    IReadOnlyList<DecadeShare> Decades,
    long GenreSeconds,
    IReadOnlyList<UsageEntry> Genres)
{
    public double DatedShare => TotalSeconds > 0 ? (double)DatedSeconds / TotalSeconds : 0;
    public double GenreShare => TotalSeconds > 0 ? (double)GenreSeconds / TotalSeconds : 0;
}

/// <summary>
/// Pure calculation functions for the music profile (no DB/API, hence easy to test).
/// </summary>
public static class MusicProfileCalculator
{
    /// <summary>
    /// Our own estimate, inspired by the "listening age" from Spotify Wrapped (not Spotify's formula):
    /// music shapes you most roughly between 11 and 21 (the "reminiscence bump"). Someone who mostly
    /// listens to music from year X "listens like someone" who was about 16 in X.
    /// Listening age = reference year - median release year + 16.
    /// </summary>
    public const int ReminiscenceAge = 16;

    /// <summary>Below this share of dated listening time the listening age counts as provisional.</summary>
    public const double ProvisionalShare = 0.25;

    /// <summary>Share as text; tiny shares as "&lt; 1%" instead of a misleading "0%".</summary>
    public static string ShareText(double share) => share is > 0 and < 0.01 ? "< 1%" : Formatting.Percent(share);

    /// <summary>Year from Spotify's release_date ("1997", "1997-05" or "1997-05-12").</summary>
    public static int? ParseReleaseYear(string? releaseDate)
    {
        if (string.IsNullOrWhiteSpace(releaseDate) || releaseDate.Length < 4)
            return null;
        return int.TryParse(releaseDate.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
               && year is >= 1900 and <= 2100
            ? year
            : null;
    }

    /// <summary>Median of the release years, weighted by listening time (half of the listening time lies before it).</summary>
    public static int? WeightedMedianYear(IReadOnlyCollection<(int Year, long Seconds)> years)
    {
        var total = years.Sum(y => y.Seconds);
        if (total <= 0)
            return null;

        long running = 0;
        foreach (var (year, seconds) in years.Where(y => y.Seconds > 0).OrderBy(y => y.Year))
        {
            running += seconds;
            if (running * 2 >= total)
                return year;
        }
        return null;
    }

    public static int? WeightedAverageYear(IReadOnlyCollection<(int Year, long Seconds)> years)
    {
        var total = years.Sum(y => y.Seconds);
        return total > 0 ? (int)Math.Round(years.Sum(y => (double)y.Year * y.Seconds) / total) : null;
    }

    public static int? ListeningAge(int? medianYear, int referenceYear) =>
        medianYear is { } year ? Math.Clamp(referenceYear - year + ReminiscenceAge, ReminiscenceAge, 120) : null;

    public static List<DecadeShare> Decades(IEnumerable<(int Year, long Seconds)> years) =>
        years.GroupBy(y => y.Year / 10 * 10)
            .Select(g => new DecadeShare($"{g.Key}s", g.Key, g.Sum(y => y.Seconds)))
            .Where(d => d.Seconds > 0)
            .OrderByDescending(d => d.Seconds)
            .ToList();

    public static MusicProfile Build(
        long totalSeconds, IReadOnlyCollection<(int Year, long Seconds)> years,
        long genreSeconds, IReadOnlyList<UsageEntry> genres, int referenceYear)
    {
        var median = WeightedMedianYear(years);
        return new MusicProfile(
            totalSeconds,
            years.Sum(y => y.Seconds),
            median,
            WeightedAverageYear(years),
            ListeningAge(median, referenceYear),
            Decades(years),
            genreSeconds,
            genres);
    }
}
