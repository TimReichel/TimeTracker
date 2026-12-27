using Microsoft.Data.Sqlite;
using TimeTracker.Core;

namespace TimeTracker.Data;

/// <summary>
/// Local SQLite database with all tracking data (summed up per day). Thread-safe in the
/// sense that every call opens its own connection - Microsoft.Data.Sqlite connections
/// must not be shared across threads, and the tracking poll, the Spotify polling
/// and the dashboard access it in parallel.
/// </summary>
public sealed class UsageDatabase
{
    /// <summary>Schema version in PRAGMA user_version - for migrations.
    /// 4: German pseudo process names (up to v2.4) renamed to English.</summary>
    private const int SchemaVersion = 4;

    private readonly string _connectionString;

    /// <param name="dbPath">Path to the .db file (tests: a temporary file, not ":memory:" - every
    /// method opens a new connection, an in-memory DB would be empty afterwards).</param>
    public UsageDatabase(string dbPath)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        Initialize();
    }

    private void Initialize()
    {
        // WAL: writers do not block readers - important with frequent small writes (every 5 s)
        // in parallel with dashboard queries and backups.
        Execute("PRAGMA journal_mode=WAL;");
        var version = Scalar("PRAGMA user_version;");
        Execute("""
            CREATE TABLE IF NOT EXISTS usage (
                date TEXT NOT NULL,
                process_name TEXT NOT NULL,
                seconds INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (date, process_name)
            );
            CREATE TABLE IF NOT EXISTS usage_titles (
                date TEXT NOT NULL,
                process_name TEXT NOT NULL,
                window_title TEXT NOT NULL,
                seconds INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (date, process_name, window_title)
            );
            CREATE TABLE IF NOT EXISTS activity (
                date TEXT NOT NULL PRIMARY KEY,
                clicks INTEGER NOT NULL DEFAULT 0,
                keystrokes INTEGER NOT NULL DEFAULT 0,
                distance_meters REAL NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS spotify_listen (
                date TEXT NOT NULL,
                track_name TEXT NOT NULL,
                artist_name TEXT NOT NULL,
                seconds INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (date, track_name, artist_name)
            );
            -- Since schema 2: contiguous spans for the timeline (local time, ISO text).
            CREATE TABLE IF NOT EXISTS sessions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                date TEXT NOT NULL,
                start TEXT NOT NULL,
                end TEXT NOT NULL,
                process_name TEXT NOT NULL,
                window_title TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_sessions_date ON sessions (date, start);
            -- Since schema 3: Spotify metadata for the music profile (listening age, genres). Same key as
            -- spotify_listen so the queries can join easily. source: playback = from the
            -- "currently playing" request (reliable), search = found later via search (approximate),
            -- notfound = search without a suitable match (do not retry).
            CREATE TABLE IF NOT EXISTS spotify_track_meta (
                track_name TEXT NOT NULL,
                artist_name TEXT NOT NULL,
                track_id TEXT,
                release_year INTEGER,
                artist_id TEXT,
                source TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                PRIMARY KEY (track_name, artist_name)
            );
            CREATE TABLE IF NOT EXISTS spotify_artist_meta (
                artist_id TEXT NOT NULL PRIMARY KEY,
                artist_name TEXT NOT NULL,
                fetched_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS spotify_artist_genre (
                artist_id TEXT NOT NULL,
                genre TEXT NOT NULL,
                PRIMARY KEY (artist_id, genre)
            );
            """);
        if (version < 4)
            RenameLegacyProcessNames();
        Execute($"PRAGMA user_version = {SchemaVersion};");
    }

    /// <summary>Renames the German pseudo process names of older versions; rows that clash with an
    /// existing English row are merged (seconds added up). No-op on a fresh database.</summary>
    private void RenameLegacyProcessNames()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var (oldName, newName) in LegacyNames.ProcessNames)
        {
            var p = new (string Name, object Value)[] { ("$old", oldName), ("$new", newName) };
            RunNonQuery(connection, transaction, """
                INSERT INTO usage (date, process_name, seconds)
                SELECT date, $new, seconds FROM usage WHERE process_name = $old
                ON CONFLICT (date, process_name) DO UPDATE SET seconds = seconds + excluded.seconds;
                DELETE FROM usage WHERE process_name = $old;
                INSERT INTO usage_titles (date, process_name, window_title, seconds)
                SELECT date, $new, window_title, seconds FROM usage_titles WHERE process_name = $old
                ON CONFLICT (date, process_name, window_title) DO UPDATE SET seconds = seconds + excluded.seconds;
                DELETE FROM usage_titles WHERE process_name = $old;
                UPDATE sessions SET process_name = $new WHERE process_name = $old;
                """, p);
        }
        transaction.Commit();
    }

    // ------------------------------------------------------------------ Application time

    public void AddSeconds(string processName, int seconds, DateOnly date) => Execute("""
        INSERT INTO usage (date, process_name, seconds) VALUES ($date, $process, $seconds)
        ON CONFLICT (date, process_name) DO UPDATE SET seconds = seconds + excluded.seconds;
        """, ("$date", Formatting.Iso(date)), ("$process", processName), ("$seconds", seconds));

    public List<UsageEntry> GetUsageForDate(DateOnly date) => GetUsageForRange(date, date);

    /// <summary>Time per process over a period (both ends inclusive), descending.</summary>
    public List<UsageEntry> GetUsageForRange(DateOnly from, DateOnly to) => Query("""
        SELECT process_name, SUM(seconds) AS total FROM usage
        WHERE date BETWEEN $from AND $to
        GROUP BY process_name ORDER BY total DESC;
        """, r => new UsageEntry(r.GetString(0), r.GetInt64(1)), Range(from, to));

    /// <summary>Time per day and process - one query instead of one per day (e.g. for the limit streak).</summary>
    public List<DailyProcessUsage> GetUsageByDay(DateOnly from, DateOnly to) => Query("""
        SELECT date, process_name, seconds FROM usage
        WHERE date BETWEEN $from AND $to;
        """, r => new DailyProcessUsage(DateOnly.Parse(r.GetString(0)), r.GetString(1), r.GetInt64(2)), Range(from, to));

    /// <summary>Active and idle time per day, ascending by date (only days with data).</summary>
    public List<DailyTotal> GetDailyTotals(DateOnly from, DateOnly to) => Query("""
        SELECT date,
               SUM(CASE WHEN process_name != $idle THEN seconds ELSE 0 END),
               SUM(CASE WHEN process_name  = $idle THEN seconds ELSE 0 END)
        FROM usage WHERE date BETWEEN $from AND $to
        GROUP BY date ORDER BY date;
        """, r => new DailyTotal(DateOnly.Parse(r.GetString(0)), r.GetInt64(1), r.GetInt64(2)),
        [.. Range(from, to), ("$idle", CategoryMapper.IdleProcessName)]);

    public long GetTotalActiveSeconds() => Scalar(
        "SELECT COALESCE(SUM(seconds), 0) FROM usage WHERE process_name != $idle;",
        ("$idle", CategoryMapper.IdleProcessName));

    public DateOnly? GetFirstTrackedDate()
    {
        var first = Query("SELECT MIN(date) FROM usage;", r => r.IsDBNull(0) ? null : r.GetString(0)).FirstOrDefault();
        return first is null ? null : DateOnly.Parse(first);
    }

    /// <summary>All process names ever tracked (for category mapping).</summary>
    public List<string> GetDistinctProcessNames() => Query("""
        SELECT DISTINCT process_name FROM usage
        WHERE process_name != $idle ORDER BY process_name COLLATE NOCASE;
        """, r => r.GetString(0), ("$idle", CategoryMapper.IdleProcessName));

    // ------------------------------------------------------------------ Window titles

    public void AddTitleSeconds(string processName, string windowTitle, int seconds, DateOnly date) => Execute("""
        INSERT INTO usage_titles (date, process_name, window_title, seconds) VALUES ($date, $process, $title, $seconds)
        ON CONFLICT (date, process_name, window_title) DO UPDATE SET seconds = seconds + excluded.seconds;
        """, ("$date", Formatting.Iso(date)), ("$process", processName), ("$title", windowTitle), ("$seconds", seconds));

    /// <summary>Window titles of a process over a period, descending by duration.</summary>
    public List<TitleUsageEntry> GetTitlesForProcess(string processName, DateOnly from, DateOnly to) => Query("""
        SELECT window_title, SUM(seconds) AS total FROM usage_titles
        WHERE date BETWEEN $from AND $to AND process_name = $process
        GROUP BY window_title ORDER BY total DESC;
        """, r => new TitleUsageEntry(r.GetString(0), r.GetInt64(1)), [.. Range(from, to), ("$process", processName)]);

    /// <summary>All window titles of all processes over a period (for title category rules).</summary>
    public List<ProcessTitleUsage> GetAllTitlesForRange(DateOnly from, DateOnly to) => Query("""
        SELECT process_name, window_title, SUM(seconds) FROM usage_titles
        WHERE date BETWEEN $from AND $to
        GROUP BY process_name, window_title;
        """, r => new ProcessTitleUsage(r.GetString(0), r.GetString(1), r.GetInt64(2)), Range(from, to));

    /// <summary>Window titles per day - for analyses that apply title rules per day (limit streak).</summary>
    public List<DailyTitleUsage> GetTitlesByDay(DateOnly from, DateOnly to) => Query("""
        SELECT date, process_name, window_title, seconds FROM usage_titles
        WHERE date BETWEEN $from AND $to;
        """, r => new DailyTitleUsage(DateOnly.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetInt64(3)), Range(from, to));

    // ------------------------------------------------------------------ Input activity

    /// <summary>Adds clicks, keystrokes (count only) and mouse distance to the day.</summary>
    public void AddActivity(DateOnly date, int clicks, int keystrokes, double distanceMeters) => Execute("""
        INSERT INTO activity (date, clicks, keystrokes, distance_meters) VALUES ($date, $clicks, $keys, $meters)
        ON CONFLICT (date) DO UPDATE SET
            clicks = clicks + excluded.clicks,
            keystrokes = keystrokes + excluded.keystrokes,
            distance_meters = distance_meters + excluded.distance_meters;
        """, ("$date", Formatting.Iso(date)), ("$clicks", clicks), ("$keys", keystrokes), ("$meters", distanceMeters));

    public ActivityTotals GetActivityForRange(DateOnly from, DateOnly to) => Query("""
        SELECT COALESCE(SUM(clicks), 0), COALESCE(SUM(keystrokes), 0), COALESCE(SUM(distance_meters), 0)
        FROM activity WHERE date BETWEEN $from AND $to;
        """, r => new ActivityTotals(r.GetInt64(0), r.GetInt64(1), r.GetDouble(2)), Range(from, to)).Single();

    public List<DailyActivity> GetActivityByDay(DateOnly from, DateOnly to) => Query("""
        SELECT date, clicks, keystrokes, distance_meters FROM activity
        WHERE date BETWEEN $from AND $to ORDER BY date;
        """, r => new DailyActivity(DateOnly.Parse(r.GetString(0)), r.GetInt64(1), r.GetInt64(2), r.GetDouble(3)), Range(from, to));

    // ------------------------------------------------------------------ Spotify

    public void AddSpotifySeconds(DateOnly date, string trackName, string artistName, int seconds) => Execute("""
        INSERT INTO spotify_listen (date, track_name, artist_name, seconds) VALUES ($date, $track, $artist, $seconds)
        ON CONFLICT (date, track_name, artist_name) DO UPDATE SET seconds = seconds + excluded.seconds;
        """, ("$date", Formatting.Iso(date)), ("$track", trackName), ("$artist", artistName), ("$seconds", seconds));

    /// <summary>Songs (title + artist) over a period, descending by listening time.</summary>
    public List<SpotifyTrackEntry> GetSpotifyTracksForRange(DateOnly from, DateOnly to) => Query("""
        SELECT track_name, artist_name, SUM(seconds) AS total FROM spotify_listen
        WHERE date BETWEEN $from AND $to
        GROUP BY track_name, artist_name ORDER BY total DESC;
        """, r => new SpotifyTrackEntry(r.GetString(0), r.GetString(1), r.GetInt64(2)), Range(from, to));

    /// <summary>Artists over a period, descending by listening time.</summary>
    public List<UsageEntry> GetSpotifyArtistsForRange(DateOnly from, DateOnly to) => Query("""
        SELECT artist_name, SUM(seconds) AS total FROM spotify_listen
        WHERE date BETWEEN $from AND $to
        GROUP BY artist_name ORDER BY total DESC;
        """, r => new UsageEntry(r.GetString(0), r.GetInt64(1)), Range(from, to));

    /// <summary>All-time key figures of the Spotify history in a single query.</summary>
    public SpotifyAllTimeStats GetSpotifyAllTimeStats() => GetSpotifyStatsForRange(DateOnly.MinValue, DateOnly.MaxValue);

    /// <summary>Spotify key figures for a period in a single query.</summary>
    public SpotifyAllTimeStats GetSpotifyStatsForRange(DateOnly from, DateOnly to) => Query("""
        SELECT COALESCE(SUM(seconds), 0),
               COUNT(DISTINCT track_name || char(31) || artist_name),
               COUNT(DISTINCT artist_name),
               COUNT(DISTINCT date),
               MIN(date), MAX(date)
        FROM spotify_listen
        WHERE date BETWEEN $from AND $to;
        """, r => new SpotifyAllTimeStats(
            r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3),
            r.IsDBNull(4) ? null : DateOnly.Parse(r.GetString(4)),
            r.IsDBNull(5) ? null : DateOnly.Parse(r.GetString(5))), Range(from, to)).Single();

    // ------------------------------------------------------------------ Spotify metadata (music profile)

    private static string Now() => DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Stores metadata for a song. Data from playback (source "playback") always wins;
    /// a search result never overwrites a playback entry.
    /// </summary>
    public void SaveSpotifyTrackMeta(string trackName, string artistName, string? trackId, int? releaseYear, string? artistId, string source) => Execute("""
        INSERT INTO spotify_track_meta (track_name, artist_name, track_id, release_year, artist_id, source, updated_at)
        VALUES ($track, $artist, $id, $year, $artistId, $source, $now)
        ON CONFLICT (track_name, artist_name) DO UPDATE SET
            track_id = excluded.track_id, release_year = excluded.release_year, artist_id = excluded.artist_id,
            source = excluded.source, updated_at = excluded.updated_at
        WHERE excluded.source = 'playback' OR spotify_track_meta.source <> 'playback';
        """, ("$track", trackName), ("$artist", artistName), ("$id", (object?)trackId ?? DBNull.Value),
        ("$year", (object?)releaseYear ?? DBNull.Value), ("$artistId", (object?)artistId ?? DBNull.Value),
        ("$source", source), ("$now", Now()));

    /// <summary>Played songs without metadata, most played first (for backfilling via search).</summary>
    public List<(string Track, string Artist)> GetSpotifyTracksMissingMeta(int limit) => Query("""
        SELECT l.track_name, l.artist_name FROM spotify_listen l
        LEFT JOIN spotify_track_meta m ON m.track_name = l.track_name AND m.artist_name = l.artist_name
        WHERE m.track_name IS NULL
        GROUP BY l.track_name, l.artist_name ORDER BY SUM(l.seconds) DESC LIMIT $limit;
        """, r => (r.GetString(0), r.GetString(1)), ("$limit", limit));

    /// <summary>Artist IDs whose genres have not been requested yet.</summary>
    public List<(string Id, string Name)> GetSpotifyArtistsMissingMeta(int limit) => Query("""
        SELECT m.artist_id, MIN(m.artist_name) FROM spotify_track_meta m
        LEFT JOIN spotify_artist_meta a ON a.artist_id = m.artist_id
        WHERE m.artist_id IS NOT NULL AND a.artist_id IS NULL
        GROUP BY m.artist_id LIMIT $limit;
        """, r => (r.GetString(0), r.GetString(1)), ("$limit", limit));

    /// <summary>Stores the genres of an artist (an empty list too - then it is not requested again).</summary>
    public void SaveSpotifyArtistMeta(string artistId, string artistName, IEnumerable<string> genres)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        RunNonQuery(connection, transaction, """
            INSERT INTO spotify_artist_meta (artist_id, artist_name, fetched_at) VALUES ($id, $name, $now)
            ON CONFLICT (artist_id) DO UPDATE SET artist_name = excluded.artist_name, fetched_at = excluded.fetched_at;
            DELETE FROM spotify_artist_genre WHERE artist_id = $id;
            """, ("$id", artistId), ("$name", artistName), ("$now", Now()));
        foreach (var genre in genres.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
            RunNonQuery(connection, transaction, "INSERT OR IGNORE INTO spotify_artist_genre (artist_id, genre) VALUES ($id, $genre);",
                ("$id", artistId), ("$genre", genre));
        transaction.Commit();
    }

    /// <summary>Listening time per release year in the period (only songs with a known year).</summary>
    public List<(int Year, long Seconds)> GetSpotifyReleaseYears(DateOnly from, DateOnly to) => Query("""
        SELECT m.release_year, SUM(l.seconds) FROM spotify_listen l
        JOIN spotify_track_meta m ON m.track_name = l.track_name AND m.artist_name = l.artist_name
        WHERE l.date BETWEEN $from AND $to AND m.release_year IS NOT NULL
        GROUP BY m.release_year;
        """, r => (r.GetInt32(0), r.GetInt64(1)), Range(from, to));

    /// <summary>Listening time per genre (via the primary artist); a song counts for every genre of its artist.</summary>
    public List<UsageEntry> GetSpotifyGenres(DateOnly from, DateOnly to) => Query("""
        SELECT g.genre, SUM(l.seconds) AS total FROM spotify_listen l
        JOIN spotify_track_meta m ON m.track_name = l.track_name AND m.artist_name = l.artist_name
        JOIN spotify_artist_genre g ON g.artist_id = m.artist_id
        WHERE l.date BETWEEN $from AND $to
        GROUP BY g.genre ORDER BY total DESC;
        """, r => new UsageEntry(r.GetString(0), r.GetInt64(1)), Range(from, to));

    /// <summary>Listening time in the period whose artist has at least one genre (basis of the genre shares).</summary>
    public long GetSpotifyGenreCoveredSeconds(DateOnly from, DateOnly to) => Scalar("""
        SELECT COALESCE(SUM(l.seconds), 0) FROM spotify_listen l
        JOIN spotify_track_meta m ON m.track_name = l.track_name AND m.artist_name = l.artist_name
        WHERE l.date BETWEEN $from AND $to
          AND EXISTS (SELECT 1 FROM spotify_artist_genre g WHERE g.artist_id = m.artist_id);
        """, Range(from, to));

    /// <summary>Metadata progress: songs with an entry (including "not found") / all played songs.</summary>
    public (int Resolved, int Total) GetSpotifyMetaProgress() => Query("""
        SELECT COUNT(*), COUNT(m.track_name) FROM (SELECT DISTINCT track_name, artist_name FROM spotify_listen) l
        LEFT JOIN spotify_track_meta m ON m.track_name = l.track_name AND m.artist_name = l.artist_name;
        """, r => (r.GetInt32(1), r.GetInt32(0))).Single();

    // ------------------------------------------------------------------ Timeline

    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss";

    private static string Timestamp(DateTime value) => value.ToString(TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTime ParseTimestamp(string value) =>
        DateTime.ParseExact(value, TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Creates a new span and returns its id (for later extensions).</summary>
    public long StartSession(DateTime start, DateTime end, string processName, string? windowTitle)
    {
        using var connection = Open();
        using var command = Prepare(connection, """
            INSERT INTO sessions (date, start, end, process_name, window_title)
            VALUES ($date, $start, $end, $process, $title);
            SELECT last_insert_rowid();
            """,
            [("$date", Formatting.Iso(DateOnly.FromDateTime(start))), ("$start", Timestamp(start)), ("$end", Timestamp(end)),
             ("$process", processName), ("$title", (object?)windowTitle ?? DBNull.Value)]);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void ExtendSession(long id, DateTime end) =>
        Execute("UPDATE sessions SET end = $end WHERE id = $id;", ("$end", Timestamp(end)), ("$id", id));

    /// <summary>All spans that start on one of the days, ascending by start.</summary>
    public List<SessionEntry> GetSessions(DateOnly from, DateOnly to) => Query("""
        SELECT id, start, end, process_name, window_title FROM sessions
        WHERE date BETWEEN $from AND $to ORDER BY start, id;
        """, r => new SessionEntry(r.GetInt64(0), ParseTimestamp(r.GetString(1)), ParseTimestamp(r.GetString(2)),
            r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)), Range(from, to));

    /// <summary>
    /// Reassigns idle time to an activity afterwards (e.g. "Meeting" after returning).
    /// Per day at most as much is moved as is actually recorded as idle there;
    /// the idle timeline spans in the period are renamed too. Returns the
    /// seconds actually moved.
    /// </summary>
    public long ReassignIdle(
        DateTime from, DateTime to, IReadOnlyDictionary<DateOnly, long> secondsByDate, string targetProcess, string? note)
    {
        long moved = 0;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        foreach (var (date, requested) in secondsByDate)
        {
            if (requested <= 0)
                continue;
            var dateText = Formatting.Iso(date);
            var available = RunScalar(connection, transaction,
                "SELECT COALESCE(SUM(seconds), 0) FROM usage WHERE date = $date AND process_name = $idle;",
                ("$date", dateText), ("$idle", CategoryMapper.IdleProcessName));
            var seconds = Math.Min(requested, available);
            if (seconds <= 0)
                continue;

            RunNonQuery(connection, transaction,
                "UPDATE usage SET seconds = seconds - $seconds WHERE date = $date AND process_name = $idle;",
                ("$seconds", seconds), ("$date", dateText), ("$idle", CategoryMapper.IdleProcessName));
            RunNonQuery(connection, transaction, """
                INSERT INTO usage (date, process_name, seconds) VALUES ($date, $process, $seconds)
                ON CONFLICT (date, process_name) DO UPDATE SET seconds = seconds + excluded.seconds;
                """, ("$date", dateText), ("$process", targetProcess), ("$seconds", seconds));
            if (!string.IsNullOrWhiteSpace(note))
            {
                RunNonQuery(connection, transaction, """
                    INSERT INTO usage_titles (date, process_name, window_title, seconds) VALUES ($date, $process, $title, $seconds)
                    ON CONFLICT (date, process_name, window_title) DO UPDATE SET seconds = seconds + excluded.seconds;
                    """, ("$date", dateText), ("$process", targetProcess), ("$title", note.Trim()), ("$seconds", seconds));
            }
            moved += seconds;
        }

        // Small tolerance: span boundaries lie on poll times (every 5 s).
        RunNonQuery(connection, transaction, """
            UPDATE sessions SET process_name = $process, window_title = $title
            WHERE process_name = $idle AND start >= $from AND end <= $to;
            """, ("$process", targetProcess), ("$title", string.IsNullOrWhiteSpace(note) ? DBNull.Value : (object)note.Trim()),
            ("$idle", CategoryMapper.IdleProcessName),
            ("$from", Timestamp(from.AddSeconds(-10))), ("$to", Timestamp(to.AddSeconds(10))));

        transaction.Commit();
        return moved;
    }

    // ------------------------------------------------------------------ Maintenance

    /// <summary>Backs up the whole database via the SQLite backup API (consistent even with
    /// concurrent writes, unlike a file copy).</summary>
    public void BackupTo(string destinationFilePath)
    {
        using var source = Open();
        using var destination = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = destinationFilePath, Pooling = false }.ToString());
        destination.Open();
        source.BackupDatabase(destination);
    }

    /// <summary>Deletes all data (of all tables) before the cutoff date and frees the space.
    /// Returns the total number of deleted rows.</summary>
    public int DeleteDataOlderThan(DateOnly cutoff)
    {
        var deleted = 0;
        using (var connection = Open())
        using (var transaction = connection.BeginTransaction())
        {
            foreach (var table in new[] { "usage", "usage_titles", "activity", "spotify_listen", "sessions" })
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"DELETE FROM {table} WHERE date < $cutoff;";
                command.Parameters.AddWithValue("$cutoff", Formatting.Iso(cutoff));
                deleted += command.ExecuteNonQuery();
            }
            transaction.Commit();
        }

        Execute("VACUUM;");
        return deleted;
    }

    /// <summary>
    /// Applies a title filter afterwards to the stored window titles of the given
    /// processes (title statistics and timeline). <paramref name="filter"/> returns the new title
    /// or null to remove it; the time is kept (title rows are merged).
    /// Then VACUUM + WAL checkpoint so the old titles also physically disappear from the file.
    /// Returns the number of changed rows.
    /// </summary>
    public int RewriteWindowTitles(IEnumerable<string> processNames, Func<string, string, string?> filter)
    {
        var processes = processNames.ToList();
        if (processes.Count == 0)
            return 0;

        var inList = string.Join(", ", processes.Select((_, i) => $"$p{i}"));
        var processParameters = processes.Select((p, i) => ($"$p{i}", (object)p)).ToArray();
        var changed = 0;

        using (var connection = Open())
        using (var transaction = connection.BeginTransaction())
        {
            var titleRows = ReadRows(connection, transaction,
                $"SELECT date, process_name, window_title, seconds FROM usage_titles WHERE process_name IN ({inList});",
                r => (Date: r.GetString(0), Process: r.GetString(1), Title: r.GetString(2), Seconds: r.GetInt64(3)), processParameters);
            foreach (var row in titleRows)
            {
                var newTitle = filter(row.Process, row.Title);
                if (newTitle == row.Title)
                    continue;

                RunNonQuery(connection, transaction,
                    "DELETE FROM usage_titles WHERE date = $date AND process_name = $process AND window_title = $title;",
                    ("$date", row.Date), ("$process", row.Process), ("$title", row.Title));
                if (newTitle is not null)
                {
                    RunNonQuery(connection, transaction, """
                        INSERT INTO usage_titles (date, process_name, window_title, seconds) VALUES ($date, $process, $title, $seconds)
                        ON CONFLICT (date, process_name, window_title) DO UPDATE SET seconds = seconds + excluded.seconds;
                        """, ("$date", row.Date), ("$process", row.Process), ("$title", newTitle), ("$seconds", row.Seconds));
                }
                changed++;
            }

            var sessionRows = ReadRows(connection, transaction,
                $"SELECT id, process_name, window_title FROM sessions WHERE window_title IS NOT NULL AND process_name IN ({inList});",
                r => (Id: r.GetInt64(0), Process: r.GetString(1), Title: r.GetString(2)), processParameters);
            foreach (var row in sessionRows)
            {
                var newTitle = filter(row.Process, row.Title);
                if (newTitle == row.Title)
                    continue;

                RunNonQuery(connection, transaction, "UPDATE sessions SET window_title = $title WHERE id = $id;",
                    ("$title", (object?)newTitle ?? DBNull.Value), ("$id", row.Id));
                changed++;
            }

            transaction.Commit();
        }

        if (changed > 0)
        {
            Execute("VACUUM;");
            Execute("PRAGMA wal_checkpoint(TRUNCATE);");
        }
        return changed;
    }

    // ------------------------------------------------------------------ Helpers

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static (string, object)[] Range(DateOnly from, DateOnly to) =>
        [("$from", Formatting.Iso(from)), ("$to", Formatting.Iso(to))];

    private void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = Prepare(connection, sql, parameters);
        command.ExecuteNonQuery();
    }

    private long Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = Prepare(connection, sql, parameters);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = Prepare(connection, sql, parameters);
        using var reader = command.ExecuteReader();
        var results = new List<T>();
        while (reader.Read())
            results.Add(map(reader));
        return results;
    }

    private static void RunNonQuery(
        SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Prepare(connection, sql, parameters);
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }

    private static List<T> ReadRows<T>(
        SqliteConnection connection, SqliteTransaction transaction, string sql, Func<SqliteDataReader, T> map,
        params (string Name, object Value)[] parameters)
    {
        using var command = Prepare(connection, sql, parameters);
        command.Transaction = transaction;
        using var reader = command.ExecuteReader();
        var results = new List<T>();
        while (reader.Read())
            results.Add(map(reader));
        return results;
    }

    private static long RunScalar(
        SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Prepare(connection, sql, parameters);
        command.Transaction = transaction;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static SqliteCommand Prepare(SqliteConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }
}
