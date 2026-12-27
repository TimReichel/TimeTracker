using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;

namespace TimeTracker.Tests;

/// <summary>
/// Fresh, isolated data directory per test (database, settings, reports) - tests
/// never touch the real data under %APPDATA%\TimeTracker.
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
        // Microsoft.Data.Sqlite pools connections - release them first, otherwise the file is still locked.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Paths.Root, recursive: true); } catch (IOException) { /* temp folder, cosmetic only */ }
    }
}

/// <summary>Clock with a fixed date (12:00 local time) so date-dependent analyses are reproducible.</summary>
public sealed class FixedTimeProvider(DateOnly today) : TimeProvider
{
    public DateOnly Today { get; set; } = today;

    public override DateTimeOffset GetUtcNow() =>
        new DateTimeOffset(Today.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(Today.ToDateTime(new TimeOnly(12, 0)))).ToUniversalTime();
}
