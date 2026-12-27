using System.IO;
using Microsoft.Data.Sqlite;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;

namespace TimeTracker.Tests;

/// <summary>
/// Versions up to 2.4 stored German category and pseudo process names. Settings and the
/// database are migrated to the English names on first start; these tests pin that down.
/// </summary>
public sealed class LegacyMigrationTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"timetracker-migration-{Guid.NewGuid():N}");

    public LegacyMigrationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* temp folder, cosmetic only */ }
    }

    [Fact]
    public void Settings_WithGermanNames_AreMigratedToEnglish()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """
            {
              "CategoryOverrides": { "meinTool": "Entwicklung", "(inaktiv)": "Inaktiv" },
              "TitleCategoryRules": { "YouTube": "Unterhaltung" },
              "CategoryLimitMinutes": { "Unterhaltung": 60, "Entertainment": 30, "Browser": 90 },
              "CategoryGoalMinutes": { "Büro": 45 },
              "LastLimitNotificationDate": { "Kommunikation": "2026-12-01" },
              "FocusDistractionCategories": [ "Unterhaltung", "Kommunikation" ],
              "ExcludedProcesses": [ "Meeting (automatisch)", "notepad" ]
            }
            """);

        var s = new SettingsService(path).Current;

        Assert.Equal("Development", s.CategoryOverrides["meinTool"]);
        Assert.Equal("Idle", s.CategoryOverrides[CategoryMapper.IdleProcessName]);
        Assert.Equal("Entertainment", s.TitleCategoryRules["YouTube"]);
        Assert.Equal(30, s.CategoryLimitMinutes["Entertainment"]); // existing English key wins
        Assert.Equal(90, s.CategoryLimitMinutes["Browser"]);
        Assert.False(s.CategoryLimitMinutes.ContainsKey("Unterhaltung"));
        Assert.Equal(45, s.CategoryGoalMinutes["Office"]);
        Assert.Equal("2026-12-01", s.LastLimitNotificationDate["Communication"]);
        Assert.Equal(["Communication", "Entertainment"], s.FocusDistractionCategories.Order());
        Assert.Equal([CategoryMapper.MeetingProcessName, "notepad"], s.ExcludedProcesses.Order());
    }

    [Fact]
    public void Database_FromSchema3_RenamesAndMergesPseudoProcesses()
    {
        var path = Path.Combine(_dir, "usage.db");
        var old = new UsageDatabase(path);
        old.AddSeconds("(inaktiv)", 100, Day);
        old.AddSeconds(CategoryMapper.IdleProcessName, 20, Day); // clashes -> merged
        old.AddSeconds("Meeting (nachgetragen)", 300, Day);
        old.AddSeconds("devenv", 50, Day);
        old.AddTitleSeconds("Meeting (nachgetragen)", "Weekly sync", 300, Day);
        old.StartSession(Day.ToDateTime(new TimeOnly(9, 0)), Day.ToDateTime(new TimeOnly(9, 5)), "(inaktiv)", null);
        SetUserVersion(path, 3);

        var db = new UsageDatabase(path);

        var usage = db.GetUsageForDate(Day).ToDictionary(u => u.Name, u => u.Seconds);
        Assert.Equal(120, usage[CategoryMapper.IdleProcessName]);
        Assert.Equal(300, usage["Meeting (logged)"]);
        Assert.Equal(50, usage["devenv"]);
        Assert.DoesNotContain("(inaktiv)", usage.Keys);
        Assert.Equal(300, Assert.Single(db.GetTitlesForProcess("Meeting (logged)", Day, Day)).Seconds);
        Assert.Equal(CategoryMapper.IdleProcessName, Assert.Single(db.GetSessions(Day, Day)).ProcessName);
    }

    [Fact]
    public void Database_AtCurrentSchema_IsNotMigratedAgain()
    {
        var path = Path.Combine(_dir, "usage.db");
        new UsageDatabase(path).AddSeconds("(inaktiv)", 10, Day); // e.g. a process really named like that

        var db = new UsageDatabase(path);

        Assert.Contains(db.GetUsageForDate(Day), u => u.Name == "(inaktiv)");
    }

    private static void SetUserVersion(string path, int version)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }
}
