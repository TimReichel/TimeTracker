namespace TimeTracker.Core;

/// <summary>Ein Name (Prozess, Kategorie oder Künstler) mit aufsummierter Zeit.</summary>
public record UsageEntry(string Name, long Seconds);

public record TitleUsageEntry(string WindowTitle, long Seconds);

public record ProcessTitleUsage(string ProcessName, string WindowTitle, long Seconds);

public record DailyProcessUsage(DateOnly Date, string ProcessName, long Seconds);

public record DailyTitleUsage(DateOnly Date, string ProcessName, string WindowTitle, long Seconds);

public record DailyTotal(DateOnly Date, long ActiveSeconds, long IdleSeconds);

public record ActivityTotals(long Clicks, long Keystrokes, double DistanceMeters);

public record DailyActivity(DateOnly Date, long Clicks, long Keystrokes, double DistanceMeters);

public record SpotifyTrackEntry(string TrackName, string ArtistName, long Seconds);

/// <summary>Kennzahlen für das Spotify-Tracking (gesamt oder für einen Zeitraum).
/// <paramref name="FirstDate"/>/<paramref name="LastDate"/> sind null, solange noch nichts erfasst wurde.</summary>
public record SpotifyAllTimeStats(
    long TotalSeconds, int TrackCount, int ArtistCount, int DayCount, DateOnly? FirstDate, DateOnly? LastDate);

public record ActiveWindowInfo(string? ProcessName, string? Title);

/// <summary>Ein zusammenhängender Zeitabschnitt in einem Fenster (für die Zeitleiste). Zeiten lokal.</summary>
public record SessionEntry(long Id, DateTime Start, DateTime End, string ProcessName, string? WindowTitle)
{
    public long Seconds => (long)Math.Max(0, (End - Start).TotalSeconds);
}
