using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;

namespace TimeTracker.Tests;

/// <summary>
/// Frisches, isoliertes Datenverzeichnis pro Test (Datenbank, Einstellungen, Berichte) - Tests
/// fassen nie die echten Daten unter %APPDATA%\TimeTracker an.
/// </summary>
public sealed class TestEnvironment : IDisposable
{
    public TestEnvironment(DateOnly? today = null)
    {
        Paths = new AppPaths(Path.Combine(Path.GetTempPath(), $"timetracker-test-{Guid.NewGuid():N}"));
        Database = new UsageDatabase(Paths.Database);
        Settings = new SettingsService(Paths.Settings);
        Clock = new FixedTimeProvider(today ?? DateOnly.FromDateTime(DateTime.Now));
        Statistics = new StatisticsService(Database, Settings, Clock);
    }

    public AppPaths Paths { get; }
    public UsageDatabase Database { get; }
    public SettingsService Settings { get; }
    public FixedTimeProvider Clock { get; }
    public StatisticsService Statistics { get; }
    public DateOnly Today => Statistics.Today;

    public void Dispose()
    {
        // Microsoft.Data.Sqlite poolt Connections - erst freigeben, sonst ist die Datei noch gesperrt.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Paths.Root, recursive: true); } catch (IOException) { /* Temp-Ordner, nur Kosmetik */ }
    }
}

/// <summary>Uhr mit festem Datum (12:00 Ortszeit), damit datumsabhängige Auswertungen reproduzierbar sind.</summary>
public sealed class FixedTimeProvider(DateOnly today) : TimeProvider
{
    public DateOnly Today { get; set; } = today;

    public override DateTimeOffset GetUtcNow() =>
        new DateTimeOffset(Today.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(Today.ToDateTime(new TimeOnly(12, 0)))).ToUniversalTime();
}
