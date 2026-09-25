using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Dashboard;

/// <summary>
/// Baut die JSON-Daten fürs Browser-Dashboard. Ein einziger Snapshot pro Aktualisierung statt früher
/// 14 Einzel-Endpunkte - weniger Requests, und alle Karten zeigen garantiert denselben Stand.
/// Getrennt vom HTTP-Teil, damit die Daten ohne laufenden Server testbar sind.
/// </summary>
public sealed class DashboardApi
{
    private const int HeatmapDays = 26 * 7;
    private const int MaxRangeDays = 366;

    private readonly StatisticsService _stats;
    private readonly SpotifyAuthService? _spotifyAuth;
    private readonly SpotifyTrackingService? _spotifyTracking;
    private readonly TrackingService? _tracking;

    public DashboardApi(
        StatisticsService stats,
        SpotifyAuthService? spotifyAuth = null,
        SpotifyTrackingService? spotifyTracking = null,
        TrackingService? tracking = null)
    {
        _stats = stats;
        _spotifyAuth = spotifyAuth;
        _spotifyTracking = spotifyTracking;
        _tracking = tracking;
    }

    public object BuildSnapshot()
    {
        var today = _stats.Today;
        var weekStart = today.AddDays(-6);

        var trend = _stats.GetDailyTotals(today.AddDays(-13), today);
        var thisWeek = trend.Skip(7).ToList();
        var lastWeek = trend.Take(7).ToList();
        var todayTotals = thisWeek[^1];
        var previousDays = thisWeek.Take(6).Where(d => d.ActiveSeconds > 0).ToList();

        var categoriesToday = _stats.GetCategories(today, today);
        var weekActivity = _stats.GetActivityByDay(weekStart, today);

        return new
        {
            generatedAt = DateTime.Now.ToString("HH:mm:ss"),
            today = Formatting.Iso(today),
            todayLabel = Formatting.DateLong(today),
            status = new
            {
                activeToday = todayTotals.ActiveSeconds,
                idleToday = todayTotals.IdleSeconds,
                // Ø der bisherigen Tage dieser Woche mit Daten - ohne heute, der Tag läuft ja noch.
                avgPreviousDays = previousDays.Count > 0 ? (long)previousDays.Average(d => d.ActiveSeconds) : 0,
                thisWeek = thisWeek.Sum(d => d.ActiveSeconds),
                lastWeek = lastWeek.Sum(d => d.ActiveSeconds),
                paused = _tracking?.IsPaused ?? false,
                currentApp = _tracking?.CurrentWindow?.ProcessName,
            },
            categoriesToday = Categories(categoriesToday),
            categoriesWeek = Categories(_stats.GetCategories(weekStart, today, includeIdle: false)),
            appsToday = _stats.GetApps(today, today).Take(10)
                .Select(a => new { name = a.Name, seconds = a.Seconds, category = _stats.GetCategoryOf(a.Name) }),
            trend = thisWeek.Select(d => new
            {
                date = Formatting.Iso(d.Date),
                label = Formatting.WeekdayShort(d.Date),
                active = d.ActiveSeconds,
                idle = d.IdleSeconds,
            }),
            limits = _stats.GetLimitStatus(today)
                .Select(l => new { category = l.Category, used = l.UsedSeconds, limitMinutes = l.LimitMinutes }),
            streak = new { days = _stats.GetLimitStreak(), hasLimits = _stats.HasLimits },
            activity = new
            {
                today = Activity(weekActivity[^1]),
                week = new
                {
                    clicks = weekActivity.Sum(a => a.Clicks),
                    keystrokes = weekActivity.Sum(a => a.Keystrokes),
                    distanceMeters = weekActivity.Sum(a => a.DistanceMeters),
                },
                days = weekActivity.Select(a => new { date = Formatting.Iso(a.Date), label = Formatting.WeekdayShort(a.Date), keystrokes = a.Keystrokes, clicks = a.Clicks }),
            },
            heatmap = _stats.GetDailyTotals(today.AddDays(-(HeatmapDays - 1)), today)
                .Select(d => new { date = Formatting.Iso(d.Date), active = d.ActiveSeconds }),
            achievements = _stats.GetAchievements()
                .Select(a => new { icon = a.Icon, label = a.Label, description = a.Description, unlocked = a.Unlocked }),
            spotify = BuildSpotify(weekStart, today),
        };
    }

    public object BuildNowPlaying()
    {
        var now = _spotifyTracking?.NowPlaying;
        return new { playing = now is not null, track = now?.Track, artist = now?.Artist };
    }

    public object BuildRange(string? fromText, string? toText)
    {
        if (!DateOnly.TryParse(fromText, out var from) || !DateOnly.TryParse(toText, out var to) || from > to)
            return new { error = "Ungültiger Zeitraum." };
        if (to.DayNumber - from.DayNumber >= MaxRangeDays)
            return new { error = $"Zeitraum zu groß (max. {MaxRangeDays} Tage)." };

        return new
        {
            categories = Categories(_stats.GetCategories(from, to, includeIdle: false)),
            apps = _stats.GetApps(from, to).Take(15).Select(a => new { name = a.Name, seconds = a.Seconds }),
        };
    }

    private object BuildSpotify(DateOnly weekStart, DateOnly today)
    {
        var connected = _spotifyAuth?.IsConnected ?? false;
        var summary = _stats.GetSpotifySummary(weekStart, today);
        var allTime = _stats.GetSpotifyAllTime();

        return new
        {
            connected,
            week = new
            {
                trackCount = summary.TrackCount,
                seconds = summary.Seconds,
                tracks = Tracks(_stats.GetTopTracks(weekStart, today, 10)),
                artists = _stats.GetTopArtists(weekStart, today, 10).Select(a => new { name = a.Name, seconds = a.Seconds }),
            },
            allTime = new
            {
                seconds = allTime.TotalSeconds,
                trackCount = allTime.TrackCount,
                artistCount = allTime.ArtistCount,
                dayCount = allTime.DayCount,
                avgPerDay = allTime.DayCount > 0 ? allTime.TotalSeconds / allTime.DayCount : 0,
                firstDate = allTime.FirstDate is { } f ? Formatting.Date(f) : null,
                tracks = Tracks(_stats.GetTopTracks(DateOnly.MinValue, today, 10)),
                artists = _stats.GetTopArtists(DateOnly.MinValue, today, 10).Select(a => new { name = a.Name, seconds = a.Seconds }),
            },
        };
    }

    private static IEnumerable<object> Categories(IEnumerable<CategoryUsage> categories) =>
        categories.Select(c => new { name = c.Name, seconds = c.Seconds, color = new { light = c.ColorLight, dark = c.ColorDark } });

    private static IEnumerable<object> Tracks(IEnumerable<SpotifyTrackEntry> tracks) =>
        tracks.Select(t => new { name = t.TrackName, artist = t.ArtistName, seconds = t.Seconds });

    private static object Activity(DailyActivity a) =>
        new { clicks = a.Clicks, keystrokes = a.Keystrokes, distanceMeters = a.DistanceMeters };
}
