namespace TimeTracker.Core;

/// <summary>Ein Block der Zeitleiste: aufeinanderfolgende Abschnitte derselben Anwendung und Kategorie.</summary>
public sealed record TimelineBlock(
    DateTime Start, DateTime End, string ProcessName, string Category, string? Title, long Seconds)
{
    public bool IsIdle => ProcessName == CategoryMapper.IdleProcessName;
}

/// <summary>
/// Fasst die fein aufgelösten Abschnitte aus der Datenbank (ein neuer bei jedem Titelwechsel) zu
/// lesbaren Blöcken zusammen und liefert die Stundenverteilung für Auswertungen.
/// </summary>
public static class TimelineBuilder
{
    /// <summary>Lücken bis zu dieser Länge (z. B. ein kurzer Wechsel ins Explorer-Fenster) trennen keinen Block.</summary>
    public static readonly TimeSpan MergeGap = TimeSpan.FromSeconds(60);

    /// <param name="categoryOf">Kategorie eines Abschnitts (Prozess + Titel, inkl. Titel-Regeln).</param>
    public static List<TimelineBlock> Build(IEnumerable<SessionEntry> sessions, Func<string, string?, string> categoryOf)
    {
        var blocks = new List<TimelineBlock>();
        // Titel mit der meisten Zeit je Block - repräsentativer als der erste.
        var titleSeconds = new Dictionary<string, long>();

        DateTime start = default, end = default;
        string? process = null, category = null;
        long seconds = 0;

        void Flush()
        {
            if (process is null)
                return;
            var title = titleSeconds.Count > 0 ? titleSeconds.MaxBy(kv => kv.Value).Key : null;
            blocks.Add(new TimelineBlock(start, end, process, category!, title, seconds));
            titleSeconds.Clear();
        }

        foreach (var session in sessions.Where(s => s.End > s.Start).OrderBy(s => s.Start))
        {
            var sessionCategory = categoryOf(session.ProcessName, session.WindowTitle);
            var continues = process is not null
                            && session.ProcessName == process
                            && sessionCategory == category
                            && session.Start - end <= MergeGap
                            && session.Start.Date == start.Date;
            if (!continues)
            {
                Flush();
                start = session.Start;
                end = session.End;
                process = session.ProcessName;
                category = sessionCategory;
                seconds = 0;
            }
            else if (session.End > end)
            {
                end = session.End;
            }

            // Summe der Abschnitte statt Ende minus Anfang: kurze Unterbrechungen im Block zählen nicht mit.
            seconds += session.Seconds;
            if (session.WindowTitle is { } title)
                titleSeconds[title] = titleSeconds.GetValueOrDefault(title) + session.Seconds;
        }

        Flush();
        return blocks;
    }

    /// <summary>Sekunden je Stunde des Tages (0-23); Abschnitte über eine Stundengrenze werden aufgeteilt.</summary>
    public static long[] HourlySeconds(IEnumerable<SessionEntry> sessions, Func<SessionEntry, bool>? include = null)
    {
        var hours = new long[24];
        foreach (var session in sessions)
        {
            if (session.End <= session.Start || (include is not null && !include(session)))
                continue;

            var cursor = session.Start;
            while (cursor < session.End)
            {
                var hourEnd = cursor.Date.AddHours(cursor.Hour + 1);
                var sliceEnd = hourEnd < session.End ? hourEnd : session.End;
                hours[cursor.Hour] += (long)(sliceEnd - cursor).TotalSeconds;
                cursor = sliceEnd;
            }
        }
        return hours;
    }
}
