using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

public class CategoryAggregatorTests
{
    [Fact]
    public void Aggregate_WithoutTitleData_FallsBackToProcessCategory()
    {
        var processTotals = new List<UsageEntry> { new("chrome", 100) };
        var titleTotals = new List<ProcessTitleUsage>();

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Single(result);
        Assert.Equal("Browser", result[0].Name);
        Assert.Equal(100, result[0].Seconds);
    }

    [Fact]
    public void Aggregate_TitleRuleMatch_OverridesProcessCategoryForThatPortion()
    {
        var processTotals = new List<UsageEntry> { new("chrome", 100) };
        var titleTotals = new List<ProcessTitleUsage> { new("chrome", "YouTube - Video", 40) };
        var titleRules = new Dictionary<string, string> { ["YouTube"] = "Entertainment" };

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), titleRules);

        var browser = result.Single(e => e.Name == "Browser");
        var entertainment = result.Single(e => e.Name == "Entertainment");
        Assert.Equal(60, browser.Seconds);  // remainder not attributed to any title
        Assert.Equal(40, entertainment.Seconds);
    }

    [Fact]
    public void Aggregate_NeverLosesOrDoublesSeconds()
    {
        var processTotals = new List<UsageEntry> { new("chrome", 100), new("devenv", 50) };
        var titleTotals = new List<ProcessTitleUsage>
        {
            new("chrome", "YouTube - Video", 40),
            new("chrome", "GitHub PR", 30),
        };
        var titleRules = new Dictionary<string, string> { ["YouTube"] = "Entertainment" };

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), titleRules);

        Assert.Equal(150, result.Sum(e => e.Seconds));
    }

    [Fact]
    public void Aggregate_TitleSecondsExceedingProcessTotal_DoesNotGoNegative()
    {
        // Can easily happen in practice (title seconds from several polls, process possibly
        // restarted in between) - must not lead to negative "remainder" seconds.
        var processTotals = new List<UsageEntry> { new("chrome", 10) };
        var titleTotals = new List<ProcessTitleUsage> { new("chrome", "GitHub", 25) };

        var result = CategoryAggregator.Aggregate(processTotals, titleTotals, new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Equal(25, result.Single().Seconds);
    }
}
