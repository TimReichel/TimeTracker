using System.Globalization;

namespace TimeTracker.Core;

/// <summary>Hörzeit eines Jahrzehnts (z. B. "2000er").</summary>
public record DecadeShare(string Label, int StartYear, long Seconds);

/// <summary>
/// Musik-Profil eines Zeitraums: Hör-Alter, Jahrzehnte und Genres, jeweils nach Hörzeit gewichtet.
/// <paramref name="DatedSeconds"/> bzw. <paramref name="GenreSeconds"/> = Hörzeit, für die ein
/// Erscheinungsjahr bzw. Genres bekannt sind (Grundlage der Anteile).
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
/// Reine Rechenfunktionen fürs Musik-Profil (ohne DB/API, daher gut testbar).
/// </summary>
public static class MusicProfileCalculator
{
    /// <summary>
    /// Eigene Schätzung, angelehnt an das "Hör-Alter" aus Spotify Wrapped (nicht Spotifys Formel):
    /// Musik prägt einen am stärksten etwa zwischen 11 und 21 ("Reminiszenz-Hügel"). Wer vor allem
    /// Musik aus dem Jahr X hört, "hört wie jemand", der in X ungefähr 16 war.
    /// Hör-Alter = Bezugsjahr − Median-Erscheinungsjahr + 16.
    /// </summary>
    public const int ReminiscenceAge = 16;

    /// <summary>Unter diesem Anteil datierter Hörzeit gilt das Hör-Alter als vorläufig.</summary>
    public const double ProvisionalShare = 0.25;

    /// <summary>Anteil als Text; winzige Anteile als "&lt; 1 %" statt irreführender "0 %".</summary>
    public static string ShareText(double share) => share is > 0 and < 0.01 ? "< 1 %" : Formatting.Percent(share);

    /// <summary>Jahr aus Spotifys release_date ("1997", "1997-05" oder "1997-05-12").</summary>
    public static int? ParseReleaseYear(string? releaseDate)
    {
        if (string.IsNullOrWhiteSpace(releaseDate) || releaseDate.Length < 4)
            return null;
        return int.TryParse(releaseDate.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
               && year is >= 1900 and <= 2100
            ? year
            : null;
    }

    /// <summary>Median der Erscheinungsjahre, gewichtet nach Hörzeit (die Hälfte der Hörzeit liegt davor).</summary>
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
            .Select(g => new DecadeShare($"{g.Key}er", g.Key, g.Sum(y => y.Seconds)))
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
