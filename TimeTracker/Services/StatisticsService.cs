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

        var streak = 0;
        if (HasLimits)
        {
            var from = today.AddDays(-StreakCalculator.MaxDays - 3);
            var yesterday = today.AddDays(-1);
            var usageByDay = _database.GetUsageByDay(from, yesterday).ToLookup(u => u.Date);
            var titlesByDay = _database.GetTitlesByDay(from, yesterday).ToLookup(t => t.Date);

            var categoriesByDay = usageByDay.ToDictionary(
                day => day.Key,
                day => Aggregate(
                        day.Select(u => new UsageEntry(u.ProcessName, u.Seconds)).ToList(),
                        titlesByDay[day.Key].Select(t => new ProcessTitleUsage(t.ProcessName, t.WindowTitle, t.Seconds)).ToList())
                    .ToDictionary(c => c.Name, c => c.Seconds, StringComparer.OrdinalIgnoreCase));

            streak = StreakCalculator.Compute(categoriesByDay, _settings.Current.CategoryLimitMinutes, today);
        }

        lock (_cacheLock)
            _streakCache = (today, streak);
        return streak;
    }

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
        var trackedDays = _database.GetFirstTrackedDate() is { } first ? today.DayNumber - first.DayNumber + 1 : 0;

        IReadOnlyList<Achievement> items =
        [
            new("⏱", "10 Stunden", "10 Stunden aktive Zeit erfasst", activeHours >= 10),
            new("🏆", "100 Stunden", "100 Stunden aktive Zeit erfasst", activeHours >= 100),
            new("📅", "30 Tage", "Seit 30 Tagen dabei", trackedDays >= 30),
            new("🔥", "7-Tage-Serie", "7 Tage in Folge alle Limits eingehalten", streak >= 7),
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
