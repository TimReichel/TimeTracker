using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>
/// Schreibt die Zeitleiste mit: Solange dasselbe Fenster (Prozess + Titel) aktiv bleibt, wird der
/// laufende Abschnitt nur verlängert, statt bei jedem 5-s-Poll eine neue Zeile anzulegen. Ein Wechsel,
/// eine Lücke (Pause, Standby, ausgeschlossene Anwendung) oder Mitternacht beginnt einen neuen Abschnitt.
/// Thread-sicher, weil die Polls ihre Datenbankzugriffe im Hintergrund erledigen.
/// </summary>
public sealed class SessionRecorder
{
    /// <summary>Größere Abstände zwischen zwei Polls gelten als Lücke in der Zeitleiste.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(20);

    private readonly UsageDatabase _database;
    private readonly object _lock = new();
    private (long Id, string Process, string? Title, DateTime End)? _current;

    public SessionRecorder(UsageDatabase database) => _database = database;

    /// <param name="end">Zeitpunkt des Polls.</param>
    /// <param name="seconds">Seit dem letzten Poll verbuchte Sekunden.</param>
    public void Record(DateTime end, int seconds, string processName, string? windowTitle)
    {
        if (seconds <= 0)
            return;

        lock (_lock)
        {
            var start = end.AddSeconds(-seconds);
            // Ein Poll über Mitternacht zählt (wie die Tagessummen) ganz zum neuen Tag.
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

            // Direkt an den vorigen Abschnitt anschließen, damit die Zeitleiste keine
            // Mini-Lücken durch Rundung bekommt - aber nie über Mitternacht zurück.
            if (_current is { } previous && start - previous.End is var gap && gap > TimeSpan.Zero && gap <= MaxGap
                && previous.End.Date == end.Date)
                start = previous.End;

            var id = _database.StartSession(start, end, processName, windowTitle);
            _current = (id, processName, windowTitle, end);
        }
    }

    /// <summary>Beim nächsten Poll neu beginnen (z. B. nach dem Pausieren).</summary>
    public void Break()
    {
        lock (_lock)
            _current = null;
    }
}
