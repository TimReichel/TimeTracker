using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

public class CategoryMapperTests
{
    [Theory]
    [InlineData("chrome", "Browser")]
    [InlineData("devenv", "Development")]
    [InlineData("Teams", "Communication")]
    [InlineData("WINWORD", "Office")]
    [InlineData("explorer", "System")]
    [InlineData("Spotify", "Entertainment")]
    public void GetCategory_KnownProcess_ReturnsExpectedCategory(string processName, string expected)
    {
        Assert.Equal(expected, CategoryMapper.GetCategory(processName));
    }

    [Fact]
    public void GetCategory_UnknownProcess_ReturnsOther()
    {
        Assert.Equal("Other", CategoryMapper.GetCategory("some-completely-unknown-process"));
    }

    [Fact]
    public void GetCategory_IdleProcess_ReturnsIdle()
    {
        Assert.Equal("Idle", CategoryMapper.GetCategory(CategoryMapper.IdleProcessName));
    }

    [Fact]
    public void GetCategory_IsCaseInsensitive()
    {
        Assert.Equal("Browser", CategoryMapper.GetCategory("CHROME"));
    }

    [Fact]
    public void GetCategory_UserOverride_TakesPrecedenceOverBuiltin()
    {
        var overrides = new Dictionary<string, string> { ["chrome"] = "Development" };

        Assert.Equal("Development", CategoryMapper.GetCategory("chrome", overrides));
    }

    [Fact]
    public void GetCategory_UserOverride_AppliesToUnknownProcess()
    {
        var overrides = new Dictionary<string, string> { ["meinTool"] = "Development" };

        Assert.Equal("Development", CategoryMapper.GetCategory("meinTool", overrides));
    }

    [Fact]
    public void FixedCategories_ContainsIdleAndOther()
    {
        Assert.Contains("Idle", CategoryMapper.FixedCategories);
        Assert.Contains("Other", CategoryMapper.FixedCategories);
    }

    [Fact]
    public void MatchTitleRule_PatternContainedInTitle_ReturnsCategory()
    {
        var rules = new Dictionary<string, string> { ["YouTube"] = "Entertainment" };

        Assert.Equal("Entertainment", CategoryMapper.MatchTitleRule("YouTube - Cooles Video - Chrome", rules));
    }

    [Fact]
    public void MatchTitleRule_IsCaseInsensitive()
    {
        var rules = new Dictionary<string, string> { ["youtube"] = "Entertainment" };

        Assert.Equal("Entertainment", CategoryMapper.MatchTitleRule("YOUTUBE - Video", rules));
    }

    [Fact]
    public void MatchTitleRule_NoMatchingPattern_ReturnsNull()
    {
        var rules = new Dictionary<string, string> { ["YouTube"] = "Entertainment" };

        Assert.Null(CategoryMapper.MatchTitleRule("GitHub - Pull Request", rules));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MatchTitleRule_NullOrEmptyTitle_ReturnsNull(string? title)
    {
        var rules = new Dictionary<string, string> { ["YouTube"] = "Entertainment" };

        Assert.Null(CategoryMapper.MatchTitleRule(title, rules));
    }

    [Fact]
    public void MatchTitleRule_NoRulesConfigured_ReturnsNull()
    {
        Assert.Null(CategoryMapper.MatchTitleRule("YouTube - Video", null));
    }
}
