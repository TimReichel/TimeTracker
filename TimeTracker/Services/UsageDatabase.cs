using System.IO;
using Microsoft.Data.Sqlite;

namespace TimeTracker.Services;

public record UsageEntry(string ProcessName, long Seconds);
public record TitleUsageEntry(string WindowTitle, long Seconds);
public record DailyTotal(DateOnly Date, long ActiveSeconds, long IdleSeconds);
public record ActivityTotals(int Clicks, int Keystrokes, double DistanceMeters);

/// <summary>Alltime-Kennzahlen für das Spotify-Tracking (siehe <see cref="UsageDatabase.GetSpotifyAllTimeStats"/>).
/// <paramref name="FirstDate"/>/<paramref name="LastDate"/> sind null, solange noch nichts erfasst wurde.</summary>
public record SpotifyAllTimeStats(
    long TotalSeconds, int TrackCount, int ArtistCount, int DayCount, DateOnly? FirstDate, DateOnly? LastDate);

/// <summary>
/// Speichert die pro Tag und Prozess angesammelte aktive Zeit in einer lokalen SQLite-Datenbank.
/// </summary>
public sealed class UsageDatabase
{
    private readonly string _connectionString;

    public UsageDatabase() : this(DefaultDbPath())
    {
    }

    /// <summary>Für Tests: erlaubt einen beliebigen Datenbankpfad statt %APPDATA%\TimeTracker\usage.db
    /// (z. B. eine temporäre Datei oder ":memory:").</summary>
    public UsageDatabase(string dbPath)
    {
        _connectionString = $"Data Source={dbPath}";
        Initialize();
    }

    private static string DefaultDbPath()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TimeTracker");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "usage.db");
    }

    /// <summary>Öffnet eine neue Connection (jeder Aufruf/jede Methode bekommt ihre eigene, statt
    /// eine geteilte Connection über mehrere Threads hinweg zu benutzen - Microsoft.Data.Sqlite-
    /// Connections sind dafür nicht ausgelegt). Bündelt nur das wiederholte new+Open-Boilerplate.</summary>
    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Initialize()
    {
        using var connection = OpenConnection();

        using var pragma = connection.CreateCommand();
        // WAL statt des Standard-Rollback-Journals: Writer blockieren Reader nicht gegenseitig,
        // was bei den häufigen kleinen Writes (alle 5s) und parallelen Zugriffen (Dashboard,
        // Backup) robuster und etwas schneller ist.
        pragma.CommandText = "PRAGMA journal_mode=WAL;";
        pragma.ExecuteNonQuery();

        using var command = connection.CreateCommand();
        command.CommandText = """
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
            """;
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Zählt Hörzeit für einen Song am angegebenen Tag hoch (analog zu <see cref="AddSeconds"/>).
    /// Siehe <see cref="SpotifyTrackingService"/> für die Erfassung per Spotify-Web-API.
    /// </summary>
    public void AddSpotifySeconds(DateOnly date, string trackName, string artistName, int seconds)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO spotify_listen (date, track_name, artist_name, seconds)
            VALUES ($date, $track, $artist, $seconds)
            ON CONFLICT (date, track_name, artist_name)
            DO UPDATE SET seconds = seconds + excluded.seconds;
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$track", trackName);
        command.Parameters.AddWithValue("$artist", artistName);
        command.Parameters.AddWithValue("$seconds", seconds);
        command.ExecuteNonQuery();
    }

    /// <summary>Top-Songs (Titel + Künstler zusammengefasst) über einen Zeitraum, absteigend nach Hördauer.</summary>
    public List<(string TrackName, string ArtistName, long Seconds)> GetSpotifyTracksForRange(DateOnly from, DateOnly to)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT track_name, artist_name, SUM(seconds) AS total_seconds
            FROM spotify_listen
            WHERE date BETWEEN $from AND $to
            GROUP BY track_name, artist_name
            ORDER BY total_seconds DESC;
            """;
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        var results = new List<(string, string, long)>();
        while (reader.Read())
        {
            results.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return results;
    }

    /// <summary>Top-Künstler (über alle Songs zusammengefasst) über einen Zeitraum, absteigend nach Hördauer.</summary>
    public List<UsageEntry> GetSpotifyArtistsForRange(DateOnly from, DateOnly to)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT artist_name, SUM(seconds) AS total_seconds
            FROM spotify_listen
            WHERE date BETWEEN $from AND $to
            GROUP BY artist_name
            ORDER BY total_seconds DESC;
            """;
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        var results = new List<UsageEntry>();
        while (reader.Read())
        {
            results.Add(new UsageEntry(reader.GetString(0), reader.GetInt64(1)));
        }

        return results;
    }

    /// <summary>Aggregierte Alltime-Kennzahlen über den gesamten Spotify-Verlauf: Gesamt-Hörzeit,
    /// Anzahl unterschiedlicher Songs/Künstler, Anzahl Tage mit Hördaten und erster/letzter erfasster Tag.
    /// Alles in einer einzigen Abfrage, damit auch ein langer Verlauf günstig bleibt.</summary>
    public SpotifyAllTimeStats GetSpotifyAllTimeStats()
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                COALESCE(SUM(seconds), 0)                            AS total_seconds,
                COUNT(DISTINCT track_name || char(31) || artist_name) AS track_count,
                COUNT(DISTINCT artist_name)                          AS artist_count,
                COUNT(DISTINCT date)                                 AS day_count,
                MIN(date)                                            AS first_date,
                MAX(date)                                            AS last_date
            FROM spotify_listen;
            """;

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return new SpotifyAllTimeStats(0, 0, 0, 0, null, null);
        }

        DateOnly? ParseDate(int ordinal) =>
            reader.IsDBNull(ordinal) ? null : DateOnly.Parse(reader.GetString(ordinal));

        return new SpotifyAllTimeStats(
            reader.GetInt64(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            ParseDate(4),
            ParseDate(5));
    }

    /// <summary>
    /// Zählt Mausklicks, Tastenanschläge (nur Anzahl, keine Taste selbst) und zurückgelegte
    /// Mausdistanz für den Tag hoch. Siehe <see cref="InputActivityTracker"/> für die Erfassung.
    /// </summary>
    public void AddActivity(DateOnly date, int clicks, int keystrokes, double distanceMeters)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO activity (date, clicks, keystrokes, distance_meters)
            VALUES ($date, $clicks, $keystrokes, $meters)
            ON CONFLICT (date)
            DO UPDATE SET
                clicks = clicks + excluded.clicks,
                keystrokes = keystrokes + excluded.keystrokes,
                distance_meters = distance_meters + excluded.distance_meters;
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$clicks", clicks);
        command.Parameters.AddWithValue("$keystrokes", keystrokes);
        command.Parameters.AddWithValue("$meters", distanceMeters);
        command.ExecuteNonQuery();
    }

    /// <summary>Liefert die Aktivitäts-Summen (Klicks/Anschläge/Distanz) für einen Zeitraum.</summary>
    public ActivityTotals GetActivityForRange(DateOnly from, DateOnly to)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                COALESCE(SUM(clicks), 0),
                COALESCE(SUM(keystrokes), 0),
                COALESCE(SUM(distance_meters), 0)
            FROM activity
            WHERE date BETWEEN $from AND $to;
            """;
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        if (reader.Read())
        {
            return new ActivityTotals(
                reader.GetInt32(0),
                reader.GetInt32(1),
                reader.GetDouble(2));
        }

        return new ActivityTotals(0, 0, 0);
    }

    /// <summary>
    /// Zählt die angegebene Anzahl Sekunden für einen konkreten Fenstertitel eines Prozesses hoch
    /// (feinere Aufschlüsselung als <see cref="AddSeconds"/>, z. B. Browser-Tab statt nur "chrome").
    /// </summary>
    public void AddTitleSeconds(string processName, string windowTitle, int seconds, DateOnly date)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO usage_titles (date, process_name, window_title, seconds)
            VALUES ($date, $process, $title, $seconds)
            ON CONFLICT (date, process_name, window_title)
            DO UPDATE SET seconds = seconds + excluded.seconds;
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$process", processName);
        command.Parameters.AddWithValue("$title", windowTitle);
        command.Parameters.AddWithValue("$seconds", seconds);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Liefert die Fenstertitel-Aufschlüsselung eines Prozesses an einem Tag, absteigend nach Dauer.
    /// </summary>
    public List<TitleUsageEntry> GetTitlesForProcess(DateOnly date, string processName)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT window_title, seconds
            FROM usage_titles
            WHERE date = $date AND process_name = $process
            ORDER BY seconds DESC;
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$process", processName);

        using var reader = command.ExecuteReader();
        var results = new List<TitleUsageEntry>();
        while (reader.Read())
        {
            results.Add(new TitleUsageEntry(reader.GetString(0), reader.GetInt64(1)));
        }

        return results;
    }

    /// <summary>
    /// Liefert die Fenstertitel-Aufschlüsselung über alle Prozesse, aufsummiert über einen
    /// Zeitraum (für titelbasierte Kategorie-Regeln, siehe <see cref="CategoryMapper.MatchTitleRule"/>).
    /// Für einen einzelnen Tag einfach from == to übergeben.
    /// </summary>
    public List<(string ProcessName, string WindowTitle, long Seconds)> GetAllTitlesForRange(DateOnly from, DateOnly to)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT process_name, window_title, SUM(seconds) AS total_seconds
            FROM usage_titles
            WHERE date BETWEEN $from AND $to
            GROUP BY process_name, window_title;
            """;
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        var results = new List<(string, string, long)>();
        while (reader.Read())
        {
            results.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return results;
    }

    /// <summary>
    /// Liefert pro Tag im Zeitraum die aktive Zeit (alles außer dem Idle-Marker) und die
    /// Idle-Zeit separat, aufsteigend nach Datum sortiert. Für den Trend-Graphen im Dashboard.
    /// </summary>
    public List<DailyTotal> GetDailyTotals(DateOnly from, DateOnly to)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                date,
                SUM(CASE WHEN process_name != $idle THEN seconds ELSE 0 END) AS active_seconds,
                SUM(CASE WHEN process_name = $idle THEN seconds ELSE 0 END) AS idle_seconds
            FROM usage
            WHERE date BETWEEN $from AND $to
            GROUP BY date
            ORDER BY date;
            """;
        command.Parameters.AddWithValue("$idle", CategoryMapper.IdleProcessName);
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        var results = new List<DailyTotal>();
        while (reader.Read())
        {
            results.Add(new DailyTotal(
                DateOnly.Parse(reader.GetString(0)),
                reader.GetInt64(1),
                reader.GetInt64(2)));
        }

        return results;
    }

    /// <summary>
    /// Sichert die komplette Datenbank in eine Zieldatei, über die SQLite-Backup-API
    /// (sicher auch bei parallellaufenden Schreibzugriffen, im Gegensatz zu einer reinen Dateikopie).
    /// </summary>
    public void BackupTo(string destinationFilePath)
    {
        using var source = OpenConnection();

        using var destination = new SqliteConnection($"Data Source={destinationFilePath}");
        destination.Open();

        source.BackupDatabase(destination);
    }

    /// <summary>
    /// Löscht alle Nutzungsdaten (inkl. Fenstertitel), die älter als das angegebene Datum sind.
    /// Gibt die Anzahl gelöschter Zeilen aus der <c>usage</c>-Tabelle zurück.
    /// </summary>
    public int DeleteDataOlderThan(DateOnly cutoff)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction();

        var cutoffText = cutoff.ToString("yyyy-MM-dd");

        using var deleteTitles = connection.CreateCommand();
        deleteTitles.Transaction = transaction;
        deleteTitles.CommandText = "DELETE FROM usage_titles WHERE date < $cutoff;";
        deleteTitles.Parameters.AddWithValue("$cutoff", cutoffText);
        deleteTitles.ExecuteNonQuery();

        using var deleteUsage = connection.CreateCommand();
        deleteUsage.Transaction = transaction;
        deleteUsage.CommandText = "DELETE FROM usage WHERE date < $cutoff;";
        deleteUsage.Parameters.AddWithValue("$cutoff", cutoffText);
        var deleted = deleteUsage.ExecuteNonQuery();

        transaction.Commit();

        using var vacuum = connection.CreateCommand();
        vacuum.CommandText = "VACUUM;";
        vacuum.ExecuteNonQuery();

        return deleted;
    }

    /// <summary>Liefert alle jemals getrackten Prozessnamen (für die Kategorie-Zuordnung im Settings-Fenster).</summary>
    public List<string> GetDistinctProcessNames()
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT process_name
            FROM usage
            WHERE process_name != $idle
            ORDER BY process_name COLLATE NOCASE;
            """;
        command.Parameters.AddWithValue("$idle", CategoryMapper.IdleProcessName);

        using var reader = command.ExecuteReader();
        var results = new List<string>();
        while (reader.Read())
        {
            results.Add(reader.GetString(0));
        }

        return results;
    }

    /// <summary>
    /// Zählt die angegebene Anzahl Sekunden für den Prozess am heutigen Tag hoch.
    /// </summary>
    public void AddSeconds(string processName, int seconds, DateOnly date)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO usage (date, process_name, seconds)
            VALUES ($date, $process, $seconds)
            ON CONFLICT (date, process_name)
            DO UPDATE SET seconds = seconds + excluded.seconds;
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$process", processName);
        command.Parameters.AddWithValue("$seconds", seconds);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Liefert die Nutzungszeiten für einen Tag, absteigend nach Dauer sortiert.
    /// </summary>
    public List<UsageEntry> GetUsageForDate(DateOnly date)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT process_name, seconds
            FROM usage
            WHERE date = $date
            ORDER BY seconds DESC;
            """;
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        var results = new List<UsageEntry>();
        while (reader.Read())
        {
            results.Add(new UsageEntry(reader.GetString(0), reader.GetInt64(1)));
        }

        return results;
    }

    /// <summary>
    /// Liefert die Nutzungszeiten aufsummiert über einen Zeitraum (inklusive beider Enden),
    /// je Prozess, absteigend nach Dauer sortiert. Für die Wochenansicht.
    /// </summary>
    public List<UsageEntry> GetUsageForRange(DateOnly from, DateOnly to)
    {
        using var connection = OpenConnection();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT process_name, SUM(seconds) AS total_seconds
            FROM usage
            WHERE date BETWEEN $from AND $to
            GROUP BY process_name
            ORDER BY total_seconds DESC;
            """;
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd"));

        using var reader = command.ExecuteReader();
        var results = new List<UsageEntry>();
        while (reader.Read())
        {
            results.Add(new UsageEntry(reader.GetString(0), reader.GetInt64(1)));
        }

        return results;
    }
}
