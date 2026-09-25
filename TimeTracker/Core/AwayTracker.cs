namespace TimeTracker.Core;

/// <summary>Eine abgeschlossene Abwesenheit: wann, und wie viel davon je Tag als inaktiv verbucht wurde.</summary>
public sealed record AwayPeriod(DateTime Start, DateTime End, IReadOnlyDictionary<DateOnly, long> IdleSecondsByDate)
{
    public long TotalSeconds => IdleSecondsByDate.Values.Sum();
}

/// <summary>
/// Sammelt, während der Nutzer inaktiv ist, die als "(inaktiv)" verbuchten Sekunden - getrennt nach
/// Tag, falls die Abwesenheit über Mitternacht geht. Beim Ende der Abwesenheit entsteht daraus eine
/// <see cref="AwayPeriod"/>, die sich exakt wieder umbuchen lässt (nicht mehr und nicht weniger).
/// </summary>
public sealed class AwayTracker
{
    private readonly Dictionary<DateOnly, long> _secondsByDate = [];
    private DateTime? _start;
    private DateTime _end;

    public bool IsAway => _start is not null;

    /// <summary>Ein inaktiver Poll: <paramref name="seconds"/> bis <paramref name="now"/> wurden als inaktiv verbucht.</summary>
    public void AddIdle(DateTime now, int seconds)
    {
        _start ??= now.AddSeconds(-seconds);
        _end = now;
        var date = DateOnly.FromDateTime(now);
        _secondsByDate[date] = _secondsByDate.GetValueOrDefault(date) + seconds;
    }

    /// <summary>Die Abwesenheit endet (Eingabe erkannt). Liefert sie, wenn sie mindestens
    /// <paramref name="minimum"/> lang war, sonst null. Ein Minimum von 0 heißt "nie melden".</summary>
    public AwayPeriod? End(TimeSpan minimum)
    {
        if (_start is not { } start)
            return null;

        var period = new AwayPeriod(start, _end, new Dictionary<DateOnly, long>(_secondsByDate));
        Reset();
        return minimum > TimeSpan.Zero && period.TotalSeconds >= minimum.TotalSeconds ? period : null;
    }

    /// <summary>Verwerfen, z. B. wenn die Erfassung pausiert wird.</summary>
    public void Reset()
    {
        _start = null;
        _secondsByDate.Clear();
    }
}
