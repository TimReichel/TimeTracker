using System.Globalization;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services;

public enum ReviewPeriod { Month, Year }

public sealed record ReviewDay(DateOnly Date, long Seconds);

public sealed record Review(
    ReviewPeriod Period,
    string Label,
    DateOnly From,
    DateOnly To,
    long ActiveSeconds,
    long PreviousActiveSeconds,
    int ActiveDays,
    ReviewDay? BusiestDay,
    int LongestStreak,
    IReadOnlyList<UsageEntry> TopApps,
    IReadOnlyList<CategoryUsage> Categories,
    IReadOnlyList<UsageEntry> Projects,
    long[] Hours,
    int? ProductiveHour,
    ActivityTotals Activity,
    SpotifyTrackEntry? TopTrack,
    UsageEntry? TopArtist,
    long MusicSeconds,
    int TrackCount,
    int GoalDays,
    bool CanGoForward);

/// <summary>
/// Monats- bzw. Jahresrückblick im Stil von "Spotify Wrapped": die großen Zahlen eines Zeitraums
/// in einem Objekt. Laufende Zeiträume enden heute; die Stundenverteilung gibt es erst ab Beginn der
/// Zeitleisten-Aufzeichnung (vorher ist sie leer).
/// </summary>
public sealed class ReviewService
{
    /// <summary>Ab so viel aktiver Zeit zählt ein Tag für die "Tage in Folge"-Serie.</summary>
    private const long ActiveDayThresholdSeconds = 15 * 60;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly StatisticsService _stats;
    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;

    public ReviewService(StatisticsService stats, UsageDatabase database, SettingsService settings)
    {
        _stats = stats;
        _database = database;
        _settings = settings;
    }

    /// <param name="offset">0 = aktueller Monat/aktuelles Jahr, -1 = davor usw.</param>
    public Review Build(ReviewPeriod period, int offset)
    {
        var today = _stats.Today;
        offset = Math.Min(offset, 0);
        var (from, to, label, previousFrom, previousTo) = Bounds(period, offset, today);
        var end = to > today ? today : to;

        var days = _stats.GetDailyTotals(from, end);
        var activeDays = days.Count(d => d.ActiveSeconds > 0);
        var busiest = days.Where(d => d.ActiveSeconds > 0).MaxBy(d => d.ActiveSeconds);

        var hours = _stats.GetHourlyActive(from, end, "Unterhaltung");
        int? productiveHour = hours.Any(h => h > 0) ? Array.IndexOf(hours, hours.Max()) : null;

        var tracks = _database.GetSpotifyTracksForRange(from, end);
        var artists = _database.GetSpotifyArtistsForRange(from, end);

        var goals = _settings.Current.CategoryGoalMinutes.Where(kv => kv.Value > 0).ToList();
        var goalDays = goals.Count == 0 ? 0 : _stats.GetCategorySecondsByDay(from, end).Values
            .Count(used => goals.All(g => used.GetValueOrDefault(g.Key) >= g.Value * 60L));

        return new Review(
            period, label, from, end,
            ActiveSeconds: days.Sum(d => d.ActiveSeconds),
            PreviousActiveSeconds: _stats.GetDailyTotals(previousFrom, previousTo).Sum(d => d.ActiveSeconds),
            ActiveDays: activeDays,
            BusiestDay: busiest is null ? null : new ReviewDay(busiest.Date, busiest.ActiveSeconds),
            LongestStreak: LongestStreak(days),
            TopApps: _stats.GetApps(from, end).Take(5).ToList(),
            Categories: _stats.GetCategories(from, end, includeIdle: false),
            Projects: _stats.HasProjectRules ? _stats.GetProjects(from, end).Take(5).ToList() : [],
            Hours: hours,
            ProductiveHour: productiveHour,
            Activity: _stats.GetActivity(from, end),
            TopTrack: tracks.FirstOrDefault(),
            TopArtist: artists.FirstOrDefault(),
            MusicSeconds: tracks.Sum(t => t.Seconds),
            TrackCount: tracks.Count,
            GoalDays: goalDays,
            CanGoForward: offset < 0);
    }

    internal static (DateOnly From, DateOnly To, string Label, DateOnly PreviousFrom, DateOnly PreviousTo) Bounds(
        ReviewPeriod period, int offset, DateOnly today)
    {
        if (period == ReviewPeriod.Year)
        {
            var year = today.Year + offset;
            return (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), year.ToString(CultureInfo.InvariantCulture),
                new DateOnly(year - 1, 1, 1), new DateOnly(year - 1, 12, 31));
        }

        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(offset);
        var previous = first.AddMonths(-1);
        return (first, first.AddMonths(1).AddDays(-1), first.ToString("MMMM yyyy", German),
            previous, first.AddDays(-1));
    }

    /// <summary>Längste Folge von Tagen mit mindestens 15 Minuten aktiver Zeit.</summary>
    internal static int LongestStreak(IEnumerable<DailyTotal> days)
    {
        int longest = 0, current = 0;
        foreach (var day in days.OrderBy(d => d.Date))
        {
            current = day.ActiveSeconds >= ActiveDayThresholdSeconds ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }
        return longest;
    }
}
