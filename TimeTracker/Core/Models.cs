namespace TimeTracker.Core;

/// <summary>A name (process, category or artist) with accumulated time.</summary>
public record UsageEntry(string Name, long Seconds);

public record TitleUsageEntry(string WindowTitle, long Seconds);

public record ProcessTitleUsage(string ProcessName, string WindowTitle, long Seconds);

public record DailyProcessUsage(DateOnly Date, string ProcessName, long Seconds);

public record DailyTitleUsage(DateOnly Date, string ProcessName, string WindowTitle, long Seconds);

public record DailyTotal(DateOnly Date, long ActiveSeconds, long IdleSeconds);

public record ActivityTotals(long Clicks, long Keystrokes, double DistanceMeters);

public record DailyActivity(DateOnly Date, long Clicks, long Keystrokes, double DistanceMeters);

public record SpotifyTrackEntry(string TrackName, string ArtistName, long Seconds);

/// <summary>Key figures for Spotify tracking (overall or for a period).
/// <paramref name="FirstDate"/>/<paramref name="LastDate"/> are null as long as nothing has been recorded.</summary>
public record SpotifyAllTimeStats(
    long TotalSeconds, int TrackCount, int ArtistCount, int DayCount, DateOnly? FirstDate, DateOnly? LastDate);

public record ActiveWindowInfo(string? ProcessName, string? Title);

/// <summary>A contiguous time span in one window (for the timeline). Local times.</summary>
public record SessionEntry(long Id, DateTime Start, DateTime End, string ProcessName, string? WindowTitle)
{
    public long Seconds => (long)Math.Max(0, (End - Start).TotalSeconds);
}
