namespace TimeTracker.Core;

/// <summary>A timeline block: consecutive spans of the same application and category.</summary>
public sealed record TimelineBlock(
    DateTime Start, DateTime End, string ProcessName, string Category, string? Title, long Seconds)
{
    public bool IsIdle => ProcessName == CategoryMapper.IdleProcessName;
}

/// <summary>
/// Merges the fine-grained spans from the database (a new one on every title change) into
/// readable blocks and provides the hourly distribution for analyses.
/// </summary>
public static class TimelineBuilder
{
    /// <summary>Gaps up to this length (e.g. a quick switch to an Explorer window) do not split a block.</summary>
    public static readonly TimeSpan MergeGap = TimeSpan.FromSeconds(60);

    /// <param name="categoryOf">Category of a span (process + title, incl. title rules).</param>
    public static List<TimelineBlock> Build(IEnumerable<SessionEntry> sessions, Func<string, string?, string> categoryOf)
    {
        var blocks = new List<TimelineBlock>();
        // Title with the most time per block - more representative than the first one.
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

            // Sum of the spans instead of end minus start: short interruptions inside the block do not count.
            seconds += session.Seconds;
            if (session.WindowTitle is { } title)
                titleSeconds[title] = titleSeconds.GetValueOrDefault(title) + session.Seconds;
        }

        Flush();
        return blocks;
    }

    /// <summary>Seconds per hour of the day (0-23); spans crossing an hour boundary are split.</summary>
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
