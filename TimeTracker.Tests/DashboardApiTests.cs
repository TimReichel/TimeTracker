using System.Text.Json;
using TimeTracker.Dashboard;

namespace TimeTracker.Tests;

public sealed class DashboardApiTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 9, 25);
    private readonly TestEnvironment _env = new(Today);

    public void Dispose() => _env.Dispose();

    private static JsonElement ToJson(object value) =>
        JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void Snapshot_ContainsAllSectionsAndTodaysNumbers()
    {
        _env.Database.AddSeconds("devenv", 3600, Today);
        _env.Database.AddSeconds("devenv", 1800, Today.AddDays(-1));
        _env.Database.AddActivity(Today, 10, 200, 3.5);
        _env.Database.AddSpotifySeconds(Today, "Song", "Band", 120);

        var json = ToJson(new DashboardApi(_env.Statistics).BuildSnapshot());

        Assert.Equal("2026-09-25", json.GetProperty("today").GetString());
        Assert.Equal(3600, json.GetProperty("status").GetProperty("activeToday").GetInt64());
        Assert.Equal(1800, json.GetProperty("status").GetProperty("avgPreviousDays").GetInt64());
        Assert.Equal("Entwicklung", json.GetProperty("categoriesToday")[0].GetProperty("name").GetString());
        Assert.StartsWith("#", json.GetProperty("categoriesToday")[0].GetProperty("color").GetProperty("dark").GetString());
        Assert.Equal(7, json.GetProperty("trend").GetArrayLength());
        Assert.Equal(26 * 7, json.GetProperty("heatmap").GetArrayLength());
        Assert.Equal(200, json.GetProperty("activity").GetProperty("today").GetProperty("keystrokes").GetInt64());
        Assert.Equal(1, json.GetProperty("spotify").GetProperty("week").GetProperty("trackCount").GetInt32());
        Assert.False(json.GetProperty("spotify").GetProperty("connected").GetBoolean());
    }

    [Fact]
    public void Snapshot_WorksOnEmptyDatabase()
    {
        var json = ToJson(new DashboardApi(_env.Statistics).BuildSnapshot());

        Assert.Equal(0, json.GetProperty("status").GetProperty("activeToday").GetInt64());
        Assert.Equal(0, json.GetProperty("categoriesToday").GetArrayLength());
    }

    [Theory]
    [InlineData("kaputt", "2026-09-25")]
    [InlineData("2026-09-25", "2026-09-01")]
    [InlineData("2024-01-01", "2026-09-25")]
    public void Range_RejectsInvalidInput(string from, string to)
    {
        var json = ToJson(new DashboardApi(_env.Statistics).BuildRange(from, to));

        Assert.True(json.TryGetProperty("error", out _));
    }

    [Fact]
    public void Range_ReturnsCategoriesAndApps()
    {
        _env.Database.AddSeconds("chrome", 100, Today.AddDays(-3));

        var json = ToJson(new DashboardApi(_env.Statistics).BuildRange("2026-09-20", "2026-09-25"));

        Assert.Equal("Browser", json.GetProperty("categories")[0].GetProperty("name").GetString());
        Assert.Equal("chrome", json.GetProperty("apps")[0].GetProperty("name").GetString());
    }
}
