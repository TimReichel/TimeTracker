namespace TimeTracker.Core;

/// <summary>A finished absence: when, and how much of it was recorded as idle per day.</summary>
public sealed record AwayPeriod(DateTime Start, DateTime End, IReadOnlyDictionary<DateOnly, long> IdleSecondsByDate)
{
    public long TotalSeconds => IdleSecondsByDate.Values.Sum();
}

/// <summary>
/// While the user is idle, collects the seconds recorded as "(idle)" - split by
/// day in case the absence spans midnight. When the absence ends this becomes an
/// <see cref="AwayPeriod"/> that can be reassigned exactly (no more and no less).
/// </summary>
public sealed class AwayTracker
{
    private readonly Dictionary<DateOnly, long> _secondsByDate = [];
    private DateTime? _start;
    private DateTime _end;

    public bool IsAway => _start is not null;

    /// <summary>An idle poll: <paramref name="seconds"/> up to <paramref name="now"/> were recorded as idle.</summary>
    public void AddIdle(DateTime now, int seconds)
    {
        _start ??= now.AddSeconds(-seconds);
        _end = now;
        var date = DateOnly.FromDateTime(now);
        _secondsByDate[date] = _secondsByDate.GetValueOrDefault(date) + seconds;
    }

    /// <summary>The absence ends (input detected). Returns it if it lasted at least
    /// <paramref name="minimum"/>, otherwise null. A minimum of 0 means "never report".</summary>
    public AwayPeriod? End(TimeSpan minimum)
    {
        if (_start is not { } start)
            return null;

        var period = new AwayPeriod(start, _end, new Dictionary<DateOnly, long>(_secondsByDate));
        Reset();
        return minimum > TimeSpan.Zero && period.TotalSeconds >= minimum.TotalSeconds ? period : null;
    }

    /// <summary>Discard, e.g. when tracking is paused.</summary>
    public void Reset()
    {
        _start = null;
        _secondsByDate.Clear();
    }
}
