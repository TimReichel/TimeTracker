using TimeTracker.Services;

namespace TimeTracker.Tests;

public class CategoryAggregatorTests
{
    [Fact]
    public void Aggregate_WithoutTitleData_FallsBackToProcessCategory()
    {
        var processTotals = new List<UsageEntry> { new("chrome", 100) };
        var titleTotals = new List<(string, string, long)>();

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Single(result);
        Assert.Equal("Browser", result[0].ProcessName);
        Assert.Equal(100, result[0].Seconds);
    }

    [Fact]
    public void Aggregate_TitleRuleMatch_OverridesProcessCategoryForThatPortion()
    {
        var processTotals = new List<UsageEntry> { new("chrome", 100) };
        var titleTotals = new List<(string, string, long)> { ("chrome", "YouTube - Video", 40) };
        var titleRules = new Dictionary<string, string> { ["YouTube"] = "Unterhaltung" };

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), titleRules);

        var browser = result.Single(e => e.ProcessName == "Browser");
        var entertainment = result.Single(e => e.ProcessName == "Unterhaltung");
        Assert.Equal(60, browser.Seconds);  // Rest, das keinem Titel zugeordnet wurde
        Assert.Equal(40, entertainment.Seconds);
    }

    [Fact]
    public void Aggregate_NeverLosesOrDoublesSeconds()
    {
        var processTotals = new List<UsageEntry> { new("chrome", 100), new("devenv", 50) };
        var titleTotals = new List<(string, string, long)>
        {
            ("chrome", "YouTube - Video", 40),
            ("chrome", "GitHub PR", 30),
        };
        var titleRules = new Dictionary<string, string> { ["YouTube"] = "Unterhaltung" };

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), titleRules);

        Assert.Equal(150, result.Sum(e => e.Seconds));
    }

    [Fact]
    public void Aggregate_TitleSecondsExceedingProcessTotal_DoesNotGoNegative()
    {
        // Kann in der Praxis leicht passieren (Titel-Sekunden aus mehreren Polls, Prozess evtl.
        // zwischenzeitlich neu gestartet) - darf nicht zu negativen "Rest"-Sekunden führen.
        var processTotals = new List<UsageEntry> { new("chrome", 10) };
        var titleTotals = new List<(string, string, long)> { ("chrome", "GitHub", 25) };

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Equal(25, result.Single().Seconds);
    }
}
