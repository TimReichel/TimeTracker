using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Dashboard;

/// <summary>
/// Builds the JSON data for the browser dashboard. A single snapshot per refresh instead of the former
/// 14 separate endpoints - fewer requests, and all cards are guaranteed to show the same state.
/// Separate from the HTTP part so the data can be tested without a running server.
/// </summary>
public sealed class DashboardApi
{
    private const int HeatmapDays = 26 * 7;
    private const int MaxRangeDays = 366;

    private readonly StatisticsService _stats;
    private readonly SpotifyAuthService? _spotifyAuth;
    private readonly SpotifyTrackingService? _spotifyTracking;
    private readonly TrackingService? _tracking;
    private readonly ReviewService? _review;

    public DashboardApi(
        StatisticsService stats,
        SpotifyAuthService? spotifyAuth = null,
        SpotifyTrackingService? spotifyTracking = null,
        TrackingService? tracking = null,
        ReviewService? review = null)
    {
        _stats = stats;
        _spotifyAuth = spotifyAuth;
        _spotifyTracking = spotifyTracking;
        _tracking = tracking;
        _review = review;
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
                // Average of the previous days of this week with data - without today, the day is still running.
                avgPreviousDays = previousDays.Count > 0 ? (long)previousDays.Average(d => d.ActiveSeconds) : 0,
                thisWeek = thisWeek.Sum(d => d.ActiveSeconds),
                lastWeek = lastWeek.Sum(d => d.ActiveSeconds),
                paused = _tracking?.IsPaused ?? false,
                currentApp = _tracking?.CurrentWindow?.ProcessName,
                meeting = _tracking?.CurrentMeetingApp,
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
            goals = _stats.GetGoalStatus(today)
                .Select(g => new { category = g.Category, used = g.UsedSeconds, goalMinutes = g.GoalMinutes }),
            goalStreak = new { days = _stats.GetGoalStreak(), hasGoals = _stats.HasGoals },
            projectsWeek = new
            {
                hasRules = _stats.HasProjectRules,
                items = _stats.HasProjectRules
                    ? _stats.GetProjects(weekStart, today).Select(p => new { name = p.Name, seconds = p.Seconds })
                    : [],
            },
            timeline = Timeline(today, categoriesToday),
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

    public object BuildReview(string? periodText, string? offsetText)
    {
        if (_review is null)
            return new { error = "Review not available." };

        var period = periodText == "year" ? ReviewPeriod.Year : ReviewPeriod.Month;
        _ = int.TryParse(offsetText, out var offset);
        var r = _review.Build(period, Math.Clamp(offset, -120, 0));

        return new
        {
            period = period == ReviewPeriod.Year ? "year" : "month",
            label = r.Label,
            from = Formatting.Iso(r.From),
            to = Formatting.Iso(r.To),
            canGoForward = r.CanGoForward,
            activeSeconds = r.ActiveSeconds,
            previousActiveSeconds = r.PreviousActiveSeconds,
            activeDays = r.ActiveDays,
            avgPerActiveDay = r.ActiveDays > 0 ? r.ActiveSeconds / r.ActiveDays : 0,
            busiestDay = r.BusiestDay is { } day ? new { date = Formatting.Iso(day.Date), seconds = day.Seconds } : null,
            longestStreak = r.LongestStreak,
            topApps = r.TopApps.Select(a => new { name = a.Name, seconds = a.Seconds, category = _stats.GetCategoryOf(a.Name) }),
            categories = Categories(r.Categories),
            projects = r.Projects.Select(p => new { name = p.Name, seconds = p.Seconds }),
            hours = r.Hours,
            productiveHour = r.ProductiveHour,
            activity = new { clicks = r.Activity.Clicks, keystrokes = r.Activity.Keystrokes, distanceMeters = r.Activity.DistanceMeters },
            music = new
            {
                seconds = r.MusicSeconds,
                trackCount = r.TrackCount,
                topTrack = r.TopTrack is { } t ? new { name = t.TrackName, artist = t.ArtistName, seconds = t.Seconds } : null,
                topArtist = r.TopArtist is { } a2 ? new { name = a2.Name, seconds = a2.Seconds } : null,
            },
            goalDays = r.GoalDays,
            hasGoals = _stats.HasGoals,
        };
    }

    public object BuildRange(string? fromText, string? toText)
    {
        if (!DateOnly.TryParse(fromText, out var from) || !DateOnly.TryParse(toText, out var to) || from > to)
            return new { error = "Invalid period." };
        if (to.DayNumber - from.DayNumber >= MaxRangeDays)
            return new { error = $"Period too long (max. {MaxRangeDays} days)." };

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
        // "allTime" counts from the latest Spotify Wrapped release (field name kept for compatibility).
        var wrappedStart = _stats.SpotifyWrappedStart;
        var allTime = _stats.GetSpotifySinceWrapped();

        return new
        {
            connected,
            week = new
            {
                trackCount = summary.TrackCount,
                seconds = summary.Seconds,
                tracks = Tracks(_stats.GetTopTracks(weekStart, today, 10)),
                artists = _stats.GetTopArtists(weekStart, today, 10).Select(a => new { name = a.Name, seconds = a.Seconds }),
                profile = Profile(_stats.GetMusicProfile(weekStart, today), 10),
            },
            allTime = new
            {
                seconds = allTime.TotalSeconds,
                trackCount = allTime.TrackCount,
                artistCount = allTime.ArtistCount,
                dayCount = allTime.DayCount,
                avgPerDay = allTime.DayCount > 0 ? allTime.TotalSeconds / allTime.DayCount : 0,
                firstDate = allTime.FirstDate is { } f ? Formatting.Date(f) : null,
                wrappedYear = wrappedStart.Year,
                wrappedDate = Formatting.Date(wrappedStart),
                tracks = Tracks(_stats.GetTopTracks(wrappedStart, today, 10)),
                artists = _stats.GetTopArtists(wrappedStart, today, 10).Select(a => new { name = a.Name, seconds = a.Seconds }),
                profile = Profile(_stats.GetMusicProfile(wrappedStart, today), 10),
                overallAge = _stats.GetMusicProfile(DateOnly.MinValue, today).ListeningAge,
            },
            meta = MetaProgress(),
            reminiscenceAge = MusicProfileCalculator.ReminiscenceAge,
        };
    }

    /// <summary>Weekly snapshot (Monday-Sunday); offset 0 = this week, -1 = last week, etc.</summary>
    public object BuildSpotifyWeek(string? offsetText)
    {
        var offset = int.TryParse(offsetText, out var o) ? Math.Clamp(o, -520, 0) : 0;
        var (from, to) = _stats.SpotifyWeek(offset);
        var stats = _stats.GetSpotifyStats(from, to);
        return new
        {
            offset,
            week = System.Globalization.ISOWeek.GetWeekOfYear(from.ToDateTime(TimeOnly.MinValue)),
            from = Formatting.Date(from),
            to = Formatting.Date(from.AddDays(6)),
            running = offset == 0,
            seconds = stats.TotalSeconds,
            trackCount = stats.TrackCount,
            artistCount = stats.ArtistCount,
            tracks = Tracks(_stats.GetTopTracks(from, to, 5)),
            artists = _stats.GetTopArtists(from, to, 5).Select(a => new { name = a.Name, seconds = a.Seconds }),
            profile = Profile(_stats.GetMusicProfile(from, to), 5),
        };
    }

    private object MetaProgress()
    {
        var (resolved, total) = _stats.GetSpotifyMetaProgress();
        return new { resolved, total };
    }

    private static object Profile(MusicProfile p, int genreCount) => new
    {
        listeningAge = p.ListeningAge,
        medianYear = p.MedianReleaseYear,
        averageYear = p.AverageReleaseYear,
        datedShare = p.DatedShare,
        provisional = p.DatedShare < MusicProfileCalculator.ProvisionalShare,
        genreSeconds = p.GenreSeconds,
        genres = p.Genres.Take(genreCount).Select(g => new { name = Formatting.GenreName(g.Name), seconds = g.Seconds }),
        decades = p.Decades.Select(d => new { name = d.Label, seconds = d.Seconds }),
        datedSeconds = p.DatedSeconds,
    };

    /// <summary>Today's timeline: blocks in minutes since midnight, coloured like the category.</summary>
    private object Timeline(DateOnly today, List<CategoryUsage> categoriesToday)
    {
        var colors = categoriesToday.ToDictionary(c => c.Name, c => new { light = c.ColorLight, dark = c.ColorDark });
        var midnight = today.ToDateTime(TimeOnly.MinValue);
        return _stats.GetTimeline(today).Select(b => new
        {
            start = (b.Start - midnight).TotalMinutes,
            end = (b.End - midnight).TotalMinutes,
            label = $"{b.Start:HH:mm}–{b.End:HH:mm}",
            process = b.ProcessName,
            category = b.Category,
            title = b.Title,
            seconds = b.Seconds,
            idle = b.IsIdle,
            color = colors.GetValueOrDefault(b.Category) ?? Swatch(b.Category),
        });
    }

    private static object Swatch(string category)
    {
        var swatch = CategoryPalette.For(category);
        return new { light = swatch.Light, dark = swatch.Dark };
    }

    private static IEnumerable<object> Categories(IEnumerable<CategoryUsage> categories) =>
        categories.Select(c => new { name = c.Name, seconds = c.Seconds, color = new { light = c.ColorLight, dark = c.ColorDark } });

    private static IEnumerable<object> Tracks(IEnumerable<SpotifyTrackEntry> tracks) =>
        tracks.Select(t => new { name = t.TrackName, artist = t.ArtistName, seconds = t.Seconds });

    private static object Activity(DailyActivity a) =>
        new { clicks = a.Clicks, keystrokes = a.Keystrokes, distanceMeters = a.DistanceMeters };
}
