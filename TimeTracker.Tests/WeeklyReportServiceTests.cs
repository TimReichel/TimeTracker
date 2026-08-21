using System.IO;
using TimeTracker.Services;

namespace TimeTracker.Tests;

public sealed class WeeklyReportServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _settingsPath;
    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;

    public WeeklyReportServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"timetracker-test-report-{Guid.NewGuid():N}.db");
        _settingsPath = Path.Combine(Path.GetTempPath(), $"timetracker-test-report-settings-{Guid.NewGuid():N}.json");
        _database = new UsageDatabase(_dbPath);
        _settings = new SettingsService(_settingsPath);
    }

    public void Dispose()
    {
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm", _settingsPath })
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public void GenerateNow_CreatesHtmlFileAndUpdatesLastReportDate()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        _database.AddSeconds("chrome", 120, today);

        var service = new WeeklyReportService(_database, _settings);
        var path = service.GenerateNow();

        Assert.True(File.Exists(path));
        var content = File.ReadAllText(path);
        Assert.Contains("Wochenbericht", content);
        Assert.Equal(today.ToString("yyyy-MM-dd"), _settings.Current.LastWeeklyReportDate);

        File.Delete(path);
    }

    [Fact]
    public void RunIfDue_ReturnsNull_WhenAlreadyRunThisWeek()
    {
        _settings.Current.LastWeeklyReportDate = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd");
        _settings.Save();

        var service = new WeeklyReportService(_database, _settings);
        var path = service.RunIfDue();

        Assert.Null(path);
    }

    [Fact]
    public void RunIfDue_GeneratesReport_WhenNeverRunBefore()
    {
        var service = new WeeklyReportService(_database, _settings);
        var path = service.RunIfDue();

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        File.Delete(path!);
    }
}
