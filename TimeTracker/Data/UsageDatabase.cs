using Microsoft.Data.Sqlite;
using TimeTracker.Core;

namespace TimeTracker.Data;

/// <summary>
/// Lokale SQLite-Datenbank mit allen Tracking-Daten (pro Tag aufsummiert). Thread-sicher in dem
/// Sinne, dass jeder Aufruf seine eigene Connection öffnet - Microsoft.Data.Sqlite-Connections
/// dürfen nicht über Threads hinweg geteilt werden, und der Tracking-Poll, das Spotify-Polling
/// und das Dashboard greifen parallel zu.
/// </summary>
public sealed class UsageDatabase
{
    /// <summary>Schema-Version in PRAGMA user_version - für künftige Migrationen.</summary>
    private const int SchemaVersion = 2;

    private readonly string _connectionString;

    /// <param name="dbPath">Pfad zur .db-Datei (Tests: temporäre Datei, nicht ":memory:" - jede
    /// Methode öffnet eine neue Connection, eine In-Memory-DB wäre danach leer).</param>
    public UsageDatabase(string dbPath)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        Initialize();
    }

    private void Initialize()
    {
        // WAL: Schreiber blockieren Leser nicht - wichtig bei häufigen kleinen Writes (alle 5 s)
        // parallel zu Dashboard-Abfragen und Backups.
        Execute("PRAGMA journal_mode=WAL;");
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
            -- Seit Schema 2: zusammenhängende Abschnitte für die Zeitleiste (lokale Zeit, ISO-Text).
            CREATE TABLE IF NOT EXISTS sessions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                date TEXT NOT NULL,
                start TEXT NOT NULL,
                end TEXT NOT NULL,
                process_name TEXT NOT NULL,
                window_title TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_sessions_date ON sessions (date, start);
            """);
        Execute($"PRAGMA user_version = {SchemaVersion};");
    }

    // ------------------------------------------------------------------ Anwendungszeit

    public void AddSeconds(string processName, int seconds, DateOnly date) => Execute("""
        INSERT INTO usage (date, process_name, seconds) VALUES ($date, $process, $seconds)
        ON CONFLICT (date, process_name) DO UPDATE SET seconds = seconds + excluded.seconds;
        """, ("$date", Formatting.Iso(date)), ("$process", processName), ("$seconds", seconds));

    public List<UsageEntry> GetUsageForDate(DateOnly date) => GetUsageForRange(date, date);

    /// <summary>Zeit je Prozess über einen Zeitraum (beide Enden inklusive), absteigend.</summary>
    public List<UsageEntry> GetUsageForRange(DateOnly from, DateOnly to) => Query("""
        SELECT process_name, SUM(seconds) AS total FROM usage
        WHERE date BETWEEN $from AND $to
        GROUP BY process_name ORDER BY total DESC;
        """, r => new UsageEntry(r.GetString(0), r.GetInt64(1)), Range(from, to));

    /// <summary>Zeit je Tag und Prozess - eine Abfrage statt einer pro Tag (z. B. für die Limit-Serie).</summary>
    public List<DailyProcessUsage> GetUsageByDay(DateOnly from, DateOnly to) => Query("""
        SELECT date, process_name, seconds FROM usage
        WHERE date BETWEEN $from AND $to;
        """, r => new DailyProcessUsage(DateOnly.Parse(r.GetString(0)), r.GetString(1), r.GetInt64(2)), Range(from, to));

    /// <summary>Aktive und inaktive Zeit je Tag, aufsteigend nach Datum (nur Tage mit Daten).</summary>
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

    /// <summary>Alle jemals getrackten Prozessnamen (für die Kategorie-Zuordnung).</summary>
    public List<string> GetDistinctProcessNames() => Query("""
        SELECT DISTINCT process_name FROM usage
        WHERE process_name != $idle ORDER BY process_name COLLATE NOCASE;
        """, r => r.GetString(0), ("$idle", CategoryMapper.IdleProcessName));

    // ------------------------------------------------------------------ Fenstertitel

    public void AddTitleSeconds(string processName, string windowTitle, int seconds, DateOnly date) => Execute("""
        INSERT INTO usage_titles (date, process_name, window_title, seconds) VALUES ($date, $process, $title, $seconds)
        ON CONFLICT (date, process_name, window_title) DO UPDATE SET seconds = seconds + excluded.seconds;
        """, ("$date", Formatting.Iso(date)), ("$process", processName), ("$title", windowTitle), ("$seconds", seconds));

    /// <summary>Fenstertitel eines Prozesses über einen Zeitraum, absteigend nach Dauer.</summary>
    public List<TitleUsageEntry> GetTitlesForProcess(string processName, DateOnly from, DateOnly to) => Query("""
        SELECT window_title, SUM(seconds) AS total FROM usage_titles
        WHERE date BETWEEN $from AND $to AND process_name = $process
        GROUP BY window_title ORDER BY total DESC;
        """, r => new TitleUsageEntry(r.GetString(0), r.GetInt64(1)), [.. Range(from, to), ("$process", processName)]);

    /// <summary>Alle Fenstertitel aller Prozesse über einen Zeitraum (für Titel-Kategorie-Regeln).</summary>
    public List<ProcessTitleUsage> GetAllTitlesForRange(DateOnly from, DateOnly to) => Query("""
        SELECT process_name, window_title, SUM(seconds) FROM usage_titles
        WHERE date BETWEEN $from AND $to
        GROUP BY process_name, window_title;
        """, r => new ProcessTitleUsage(r.GetString(0), r.GetString(1), r.GetInt64(2)), Range(from, to));

    /// <summary>Fenstertitel je Tag - für Auswertungen, die Titel-Regeln tageweise anwenden (Limit-Serie).</summary>
    public List<DailyTitleUsage> GetTitlesByDay(DateOnly from, DateOnly to) => Query("""
        SELECT date, process_name, window_title, seconds FROM usage_titles
        WHERE date BETWEEN $from AND $to;
        """, r => new DailyTitleUsage(DateOnly.Parse(r.GetString(0)), r.GetString(1), r.GetString(2), r.GetInt64(3)), Range(from, to));

    // ------------------------------------------------------------------ Eingabe-Aktivität

    /// <summary>Zählt Klicks, Tastenanschläge (nur Anzahl) und Mausdistanz für den Tag hoch.</summary>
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

    /// <summary>Songs (Titel + Künstler) über einen Zeitraum, absteigend nach Hördauer.</summary>
    public List<SpotifyTrackEntry> GetSpotifyTracksForRange(DateOnly from, DateOnly to) => Query("""
        SELECT track_name, artist_name, SUM(seconds) AS total FROM spotify_listen
        WHERE date BETWEEN $from AND $to
        GROUP BY track_name, artist_name ORDER BY total DESC;
        """, r => new SpotifyTrackEntry(r.GetString(0), r.GetString(1), r.GetInt64(2)), Range(from, to));

    /// <summary>Künstler über einen Zeitraum, absteigend nach Hördauer.</summary>
    public List<UsageEntry> GetSpotifyArtistsForRange(DateOnly from, DateOnly to) => Query("""
        SELECT artist_name, SUM(seconds) AS total FROM spotify_listen
        WHERE date BETWEEN $from AND $to
        GROUP BY artist_name ORDER BY total DESC;
        """, r => new UsageEntry(r.GetString(0), r.GetInt64(1)), Range(from, to));

    /// <summary>Alltime-Kennzahlen des Spotify-Verlaufs in einer einzigen Abfrage.</summary>
    public SpotifyAllTimeStats GetSpotifyAllTimeStats() => GetSpotifyStatsForRange(DateOnly.MinValue, DateOnly.MaxValue);

    /// <summary>Spotify-Kennzahlen für einen Zeitraum in einer einzigen Abfrage.</summary>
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

    // ------------------------------------------------------------------ Zeitleiste

    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss";

    private static string Timestamp(DateTime value) => value.ToString(TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTime ParseTimestamp(string value) =>
        DateTime.ParseExact(value, TimestampFormat, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Legt einen neuen Abschnitt an und liefert seine Id (für spätere Verlängerungen).</summary>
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

    /// <summary>Alle Abschnitte, die an einem der Tage beginnen, aufsteigend nach Beginn.</summary>
    public List<SessionEntry> GetSessions(DateOnly from, DateOnly to) => Query("""
        SELECT id, start, end, process_name, window_title FROM sessions
        WHERE date BETWEEN $from AND $to ORDER BY start, id;
        """, r => new SessionEntry(r.GetInt64(0), ParseTimestamp(r.GetString(1)), ParseTimestamp(r.GetString(2)),
            r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)), Range(from, to));

    /// <summary>
    /// Bucht inaktive Zeit nachträglich auf eine Tätigkeit um (z. B. "Meeting" nach der Rückkehr).
    /// Pro Tag wird höchstens so viel verschoben, wie dort tatsächlich als inaktiv verbucht ist;
    /// die inaktiven Abschnitte der Zeitleiste im Zeitraum werden mit umbenannt. Liefert die
    /// tatsächlich umgebuchten Sekunden.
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

        // Kleine Toleranz: Abschnittsgrenzen liegen auf Poll-Zeitpunkten (alle 5 s).
        RunNonQuery(connection, transaction, """
            UPDATE sessions SET process_name = $process, window_title = $title
            WHERE process_name = $idle AND start >= $from AND end <= $to;
            """, ("$process", targetProcess), ("$title", string.IsNullOrWhiteSpace(note) ? DBNull.Value : (object)note.Trim()),
            ("$idle", CategoryMapper.IdleProcessName),
            ("$from", Timestamp(from.AddSeconds(-10))), ("$to", Timestamp(to.AddSeconds(10))));

        transaction.Commit();
        return moved;
    }

    // ------------------------------------------------------------------ Wartung

    /// <summary>Sichert die komplette Datenbank über die SQLite-Backup-API (konsistent auch bei
    /// parallelen Schreibzugriffen, anders als eine Dateikopie).</summary>
    public void BackupTo(string destinationFilePath)
    {
        using var source = Open();
        using var destination = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = destinationFilePath, Pooling = false }.ToString());
        destination.Open();
        source.BackupDatabase(destination);
    }

    /// <summary>Löscht alle Daten (aller Tabellen) vor dem Stichtag und gibt den Speicher frei.
    /// Liefert die Gesamtzahl gelöschter Zeilen.</summary>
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
    /// Wendet einen Titel-Filter nachträglich auf die gespeicherten Fenstertitel der angegebenen
    /// Prozesse an (Titel-Statistik und Zeitleiste). <paramref name="filter"/> liefert den neuen Titel
    /// oder null zum Entfernen; die Zeit bleibt dabei erhalten (Titel-Zeilen werden zusammengeführt).
    /// Danach VACUUM + WAL-Checkpoint, damit die alten Titel auch physisch aus der Datei verschwinden.
    /// Liefert die Zahl geänderter Zeilen.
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

    // ------------------------------------------------------------------ Helfer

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
