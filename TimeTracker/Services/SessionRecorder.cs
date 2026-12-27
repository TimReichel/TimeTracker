using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>
/// Records the timeline: as long as the same window (process + title) stays active, the
/// current span is only extended instead of creating a new row on every 5 s poll. A switch,
/// a gap (pause, standby, excluded application) or midnight starts a new span.
/// Thread-safe because the polls do their database access in the background.
/// </summary>
public sealed class SessionRecorder
{
    /// <summary>Larger intervals between two polls count as a gap in the timeline.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(20);

    private readonly UsageDatabase _database;
    private readonly object _lock = new();
    private (long Id, string Process, string? Title, DateTime End)? _current;

    public SessionRecorder(UsageDatabase database) => _database = database;

    /// <param name="end">Time of the poll.</param>
    /// <param name="seconds">Seconds recorded since the last poll.</param>
    public void Record(DateTime end, int seconds, string processName, string? windowTitle)
    {
        if (seconds <= 0)
            return;

        lock (_lock)
        {
            var start = end.AddSeconds(-seconds);
            // A poll across midnight counts entirely towards the new day (like the daily totals).
            if (start.Date != end.Date)
                start = end.Date;

            if (_current is { } current
                && current.Process == processName
                && current.Title == windowTitle
                && start - current.End <= MaxGap
                && current.End.Date == end.Date)
            {
                _database.ExtendSession(current.Id, end);
                _current = current with { End = end };
                return;
            }

            // Attach directly to the previous span so the timeline gets no
            // tiny gaps from rounding - but never back across midnight.
            if (_current is { } previous && start - previous.End is var gap && gap > TimeSpan.Zero && gap <= MaxGap
                && previous.End.Date == end.Date)
                start = previous.End;

            var id = _database.StartSession(start, end, processName, windowTitle);
            _current = (id, processName, windowTitle, end);
        }
    }

    /// <summary>Start afresh on the next poll (e.g. after pausing).</summary>
    public void Break()
    {
        lock (_lock)
            _current = null;
    }
}
