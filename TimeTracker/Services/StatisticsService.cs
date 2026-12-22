using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>Kategorie mit Zeit und fester Farbe (hell/dunkel) - identisch in WPF und Dashboard.</summary>
public sealed record CategoryUsage(string Name, long Seconds, string ColorLight, string ColorDark);

/// <summary>Verbrauch einer Kategorie gegenüber ihrem Tageslimit.</summary>
public sealed record LimitStatus(string Category, long UsedSeconds, int LimitMinutes)
{
    public double Fraction => LimitMinutes <= 0 ? 0 : UsedSeconds / (LimitMinutes * 60.0);
    public bool IsExceeded => UsedSeconds >= LimitMinutes * 60L;
}

/// <summary>Stand einer Kategorie gegenüber ihrem Tagesziel (Mindestzeit).</summary>
public sealed record GoalStatus(string Category, long UsedSeconds, int GoalMinutes)
{
    public double Fraction => GoalMinutes <= 0 ? 0 : UsedSeconds / (GoalMinutes * 60.0);
    public bool IsMet => UsedSeconds >= GoalMinutes * 60L;
}

/// <summary>Zeit eines Projekts an einem Tag (für den Stunden-Export).</summary>
public sealed record DailyProjectUsage(DateOnly Date, string Project, long Seconds);

public sealed record Achievement(string Icon, string Label, string Description, bool Unlocked);

/// <summary>
/// Alle Auswertungen an einer Stelle. Früher rechneten Report-Fenster, Dashboard und Tracking
/// jeweils selbst (und leicht unterschiedlich: Titel-Regeln wirkten z. B. nicht auf die Limit-Serie).
/// </summary>
public sealed class StatisticsService
{
    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly TimeProvider _clock;

    // Limit-Serie und Abzeichen ändern sich höchstens einmal pro Tag (bzw. bei geänderten
    // Einstellungen) - nicht bei jedem Dashboard-Refresh über die komplette Historie rechnen.
    private readonly object _cacheLock = new();
    private (DateOnly Date, int Streak)? _streakCache;
    private (DateOnly Date, IReadOnlyList<Achievement> Items)? _achievementCache;
    private (DateOnly Date, Dictionary<DateOnly, Dictionary<string, long>> Days)? _pastDaysCache;

    public StatisticsService(UsageDatabase database, SettingsService settings, TimeProvider clock)
    {
        _database = database;
        _settings = settings;
        _clock = clock;
        _settings.Changed += InvalidateCaches;
    }

    public DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

    public void InvalidateCaches()
    {
        lock (_cacheLock)
        {
            _streakCache = null;
            _achievementCache = null;
            _pastDaysCache = null;
        }
    }

    // ------------------------------------------------------------------ Zeit

    /// <summary>Kategorien im Zeitraum inkl. Titel-Regeln, absteigend, mit Farben.</summary>
    public List<CategoryUsage> GetCategories(DateOnly from, DateOnly to, bool includeIdle = true)
    {
        var settings = _settings.Current;
        var custom = settings.CustomCategories.ToList();
        return Aggregate(_database.GetUsageForRange(from, to), _database.GetAllTitlesForRange(from, to))
            .Where(c => includeIdle || c.Name != CategoryMapper.IdleCategory)
            .Select(c =>
            {
                var swatch = CategoryPalette.For(c.Name, custom);
                return new CategoryUsage(c.Name, c.Seconds, swatch.Light, swatch.Dark);
            })
            .ToList();
    }

    public List<UsageEntry> GetApps(DateOnly from, DateOnly to, bool includeIdle = false) =>
        _database.GetUsageForRange(from, to)
            .Where(e => includeIdle || e.Name != CategoryMapper.IdleProcessName)
            .ToList();

    public string GetCategoryOf(string processName) =>
        CategoryMapper.GetCategory(processName, _settings.Current.CategoryOverrides);

    /// <summary>Aktiv/inaktiv je Tag, lückenlos (Tage ohne Daten mit 0).</summary>
    public List<DailyTotal> GetDailyTotals(DateOnly from, DateOnly to)
    {
        var totals = _database.GetDailyTotals(from, to).ToDictionary(t => t.Date);
        return EachDay(from, to).Select(d => totals.GetValueOrDefault(d) ?? new DailyTotal(d, 0, 0)).ToList();
    }

    public List<DailyActivity> GetActivityByDay(DateOnly from, DateOnly to)
    {
        var byDay = _database.GetActivityByDay(from, to).ToDictionary(a => a.Date);
        return EachDay(from, to).Select(d => byDay.GetValueOrDefault(d) ?? new DailyActivity(d, 0, 0, 0)).ToList();
    }

    public ActivityTotals GetActivity(DateOnly from, DateOnly to) => _database.GetActivityForRange(from, to);

    // ------------------------------------------------------------------ Limits

    /// <summary>Alle Kategorien mit gesetztem Limit und ihrem heutigen Verbrauch (nach Auslastung sortiert).</summary>
    public List<LimitStatus> GetLimitStatus(DateOnly date)
    {
        var limits = _settings.Current.CategoryLimitMinutes.Where(kv => kv.Value > 0).ToList();
        if (limits.Count == 0)
            return [];

        var used = GetCategories(date, date).ToDictionary(c => c.Name, c => c.Seconds, StringComparer.OrdinalIgnoreCase);
        return limits
            .Select(l => new LimitStatus(l.Key, used.GetValueOrDefault(l.Key), l.Value))
            .OrderByDescending(l => l.Fraction)
            .ToList();
    }

    public bool HasLimits => _settings.Current.CategoryLimitMinutes.Any(kv => kv.Value > 0);

    /// <summary>Tage in Folge (bis gestern), an denen alle Limits eingehalten wurden.</summary>
    public int GetLimitStreak()
    {
        var today = Today;
        lock (_cacheLock)
        {
            if (_streakCache is { } cached && cached.Date == today)
                return cached.Streak;
        }

        var streak = HasLimits
            ? StreakCalculator.Compute(GetPastCategoriesByDay(today), _settings.Current.CategoryLimitMinutes, today)
            : 0;

        lock (_cacheLock)
            _streakCache = (today, streak);
        return streak;
    }

    /// <summary>
    /// Kategorie-Summen je Tag für bis zu ein Jahr vor heute (ohne heute) - Grundlage der Serien.
    /// Ändert sich höchstens einmal pro Tag oder mit den Einstellungen, daher zwischengespeichert.
    /// </summary>
    private Dictionary<DateOnly, Dictionary<string, long>> GetPastCategoriesByDay(DateOnly today)
    {
        lock (_cacheLock)
        {
            if (_pastDaysCache is { } cached && cached.Date == today)
                return cached.Days;
        }

        var days = GetCategorySecondsByDay(today.AddDays(-StreakCalculator.MaxDays - 3), today.AddDays(-1));
        lock (_cacheLock)
            _pastDaysCache = (today, days);
        return days;
    }

    /// <summary>Kategorie-Summen (inkl. Titel-Regeln) je Tag mit Daten.</summary>
    public Dictionary<DateOnly, Dictionary<string, long>> GetCategorySecondsByDay(DateOnly from, DateOnly to)
    {
        var usageByDay = _database.GetUsageByDay(from, to).ToLookup(u => u.Date);
        var titlesByDay = _database.GetTitlesByDay(from, to).ToLookup(t => t.Date);
        return usageByDay.ToDictionary(
            day => day.Key,
            day => Aggregate(
                    day.Select(u => new UsageEntry(u.ProcessName, u.Seconds)).ToList(),
                    titlesByDay[day.Key].Select(t => new ProcessTitleUsage(t.ProcessName, t.WindowTitle, t.Seconds)).ToList())
                .ToDictionary(c => c.Name, c => c.Seconds, StringComparer.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ Ziele

    public bool HasGoals => _settings.Current.CategoryGoalMinutes.Any(kv => kv.Value > 0);

    /// <summary>Alle Kategorien mit Tagesziel und ihrem Stand (noch offene zuerst, dann nach Fortschritt).</summary>
    public List<GoalStatus> GetGoalStatus(DateOnly date)
    {
        var goals = _settings.Current.CategoryGoalMinutes.Where(kv => kv.Value > 0).ToList();
        if (goals.Count == 0)
            return [];

        var used = GetCategories(date, date).ToDictionary(c => c.Name, c => c.Seconds, StringComparer.OrdinalIgnoreCase);
        return goals
            .Select(g => new GoalStatus(g.Key, used.GetValueOrDefault(g.Key), g.Value))
            .OrderBy(g => g.IsMet)
            .ThenByDescending(g => g.Fraction)
            .ToList();
    }

    /// <summary>Tage in Folge, an denen alle Tagesziele erreicht wurden (heute zählt, sobald erreicht).</summary>
    public int GetGoalStreak()
    {
        if (!HasGoals)
            return 0;

        var today = Today;
        var days = new Dictionary<DateOnly, Dictionary<string, long>>(GetPastCategoriesByDay(today))
        {
            [today] = GetCategories(today, today).ToDictionary(c => c.Name, c => c.Seconds, StringComparer.OrdinalIgnoreCase),
        };
        return StreakCalculator.ComputeGoals(days, _settings.Current.CategoryGoalMinutes, today);
    }

    // ------------------------------------------------------------------ Projekte

    public bool HasProjectRules => _settings.Current.ProjectRules.Count > 0;

    /// <summary>Zeit je Projekt im Zeitraum, absteigend; "(ohne Projekt)" zuletzt.</summary>
    public List<UsageEntry> GetProjects(DateOnly from, DateOnly to) =>
        ProjectAggregator.Aggregate(_database.GetUsageForRange(from, to), _database.GetAllTitlesForRange(from, to),
            _settings.Current.ProjectRules);

    /// <summary>Zeit je Tag und Projekt, aufsteigend nach Datum - für den Stunden-Export.</summary>
    public List<DailyProjectUsage> GetProjectsByDay(DateOnly from, DateOnly to)
    {
        var rules = _settings.Current.ProjectRules;
        var usageByDay = _database.GetUsageByDay(from, to).ToLookup(u => u.Date);
        var titlesByDay = _database.GetTitlesByDay(from, to).ToLookup(t => t.Date);
        return usageByDay
            .OrderBy(day => day.Key)
            .SelectMany(day => ProjectAggregator.Aggregate(
                    day.Select(u => new UsageEntry(u.ProcessName, u.Seconds)).ToList(),
                    titlesByDay[day.Key].Select(t => new ProcessTitleUsage(t.ProcessName, t.WindowTitle, t.Seconds)).ToList(),
                    rules)
                .Select(p => new DailyProjectUsage(day.Key, p.Name, p.Seconds)))
            .ToList();
    }

    // ------------------------------------------------------------------ Zeitleiste

    /// <summary>Kategorie eines einzelnen Fensters: Titel-Regel vor Prozess-Kategorie (wie überall).</summary>
    public string CategoryOf(string processName, string? title)
    {
        var settings = _settings.Current;
        return processName == CategoryMapper.IdleProcessName
            ? CategoryMapper.IdleCategory
            : CategoryMapper.MatchTitleRule(title, settings.TitleCategoryRules)
              ?? CategoryMapper.GetCategory(processName, settings.CategoryOverrides);
    }

    public List<TimelineBlock> GetTimeline(DateOnly date) =>
        TimelineBuilder.Build(_database.GetSessions(date, date), CategoryOf);

    /// <summary>Aktive Sekunden je Uhrzeit (0-23) im Zeitraum, ohne die angegebenen Kategorien.</summary>
    public long[] GetHourlyActive(DateOnly from, DateOnly to, params string[] excludedCategories) =>
        TimelineBuilder.HourlySeconds(_database.GetSessions(from, to), session =>
            session.ProcessName != CategoryMapper.IdleProcessName
            && !excludedCategories.Contains(CategoryOf(session.ProcessName, session.WindowTitle), StringComparer.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ Abzeichen

    public IReadOnlyList<Achievement> GetAchievements()
    {
        var today = Today;
        lock (_cacheLock)
        {
            if (_achievementCache is { } cached && cached.Date == today)
                return cached.Items;
        }

        var activeHours = _database.GetTotalActiveSeconds() / 3600.0;
        var tracks = _database.GetSpotifyAllTimeStats().TrackCount;
        var streak = GetLimitStreak();
        var goalStreak = GetGoalStreak();
        var trackedDays = _database.GetFirstTrackedDate() is { } first ? today.DayNumber - first.DayNumber + 1 : 0;

        IReadOnlyList<Achievement> items =
        [
            new("⏱", "10 Stunden", "10 Stunden aktive Zeit erfasst", activeHours >= 10),
            new("🏆", "100 Stunden", "100 Stunden aktive Zeit erfasst", activeHours >= 100),
            new("📅", "30 Tage", "Seit 30 Tagen dabei", trackedDays >= 30),
            new("🔥", "7-Tage-Serie", "7 Tage in Folge alle Limits eingehalten", streak >= 7),
            new("🎯", "Ziel-Serie", "7 Tage in Folge alle Tagesziele erreicht", goalStreak >= 7),
            new("🎵", "50 Songs", "50 verschiedene Songs gehört", tracks >= 50),
        ];

        lock (_cacheLock)
            _achievementCache = (today, items);
        return items;
    }

    // ------------------------------------------------------------------ Spotify

    public List<SpotifyTrackEntry> GetTopTracks(DateOnly from, DateOnly to, int count) =>
        _database.GetSpotifyTracksForRange(from, to).Take(count).ToList();

    public List<UsageEntry> GetTopArtists(DateOnly from, DateOnly to, int count) =>
        _database.GetSpotifyArtistsForRange(from, to).Take(count).ToList();

    public (int TrackCount, long Seconds) GetSpotifySummary(DateOnly from, DateOnly to)
    {
        var tracks = _database.GetSpotifyTracksForRange(from, to);
        return (tracks.Count, tracks.Sum(t => t.Seconds));
    }

    public SpotifyAllTimeStats GetSpotifyAllTime() => _database.GetSpotifyAllTimeStats();

    /// <summary>Beginn des aktuellen Wrapped-Zeitraums (letzter Spotify-Wrapped-Release).</summary>
    public DateOnly SpotifyWrappedStart => SpotifyWrapped.CurrentPeriodStart(Today,
        DateOnly.TryParse(_settings.Current.SpotifyWrappedDate, System.Globalization.CultureInfo.InvariantCulture, out var manual) ? manual : null);

    /// <summary>Musik-Profil (Hör-Alter, Jahrzehnte, Genres) für einen Zeitraum; Bezugsjahr = Jahr des Zeitraum-Endes.</summary>
    public MusicProfile GetMusicProfile(DateOnly from, DateOnly to) => MusicProfileCalculator.Build(
        _database.GetSpotifyStatsForRange(from, to).TotalSeconds,
        _database.GetSpotifyReleaseYears(from, to),
        _database.GetSpotifyGenreCoveredSeconds(from, to),
        _database.GetSpotifyGenres(from, to),
        to.Year);

    public SpotifyAllTimeStats GetSpotifyStats(DateOnly from, DateOnly to) => _database.GetSpotifyStatsForRange(from, to);

    public (int Resolved, int Total) GetSpotifyMetaProgress() => _database.GetSpotifyMetaProgress();

    /// <summary>Montag der Woche mit <paramref name="offset"/> Wochen Abstand zur aktuellen (0 = diese Woche).</summary>
    public (DateOnly From, DateOnly To) SpotifyWeek(int offset)
    {
        var today = Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)).AddDays(7 * Math.Min(offset, 0));
        var sunday = monday.AddDays(6);
        return (monday, sunday > today ? today : sunday);
    }

    /// <summary>Spotify-Kennzahlen seit dem letzten Wrapped-Release bis heute.</summary>
    public SpotifyAllTimeStats GetSpotifySinceWrapped() => _database.GetSpotifyStatsForRange(SpotifyWrappedStart, Today);

    // ------------------------------------------------------------------ Helfer

    private List<UsageEntry> Aggregate(IReadOnlyList<UsageEntry> usage, IReadOnlyList<ProcessTitleUsage> titles)
    {
        var settings = _settings.Current;
        return CategoryAggregator.Aggregate(usage, titles, settings.CategoryOverrides, settings.TitleCategoryRules);
    }

    private static IEnumerable<DateOnly> EachDay(DateOnly from, DateOnly to)
    {
        for (var d = from; d <= to; d = d.AddDays(1))
            yield return d;
    }
}
