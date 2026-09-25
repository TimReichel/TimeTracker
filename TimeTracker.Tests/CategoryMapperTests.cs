using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

public class CategoryMapperTests
{
    [Theory]
    [InlineData("chrome", "Browser")]
    [InlineData("devenv", "Entwicklung")]
    [InlineData("Teams", "Kommunikation")]
    [InlineData("WINWORD", "Büro")]
    [InlineData("explorer", "System")]
    [InlineData("Spotify", "Unterhaltung")]
    public void GetCategory_KnownProcess_ReturnsExpectedCategory(string processName, string expected)
    {
        Assert.Equal(expected, CategoryMapper.GetCategory(processName));
    }

    [Fact]
    public void GetCategory_UnknownProcess_ReturnsSonstiges()
    {
        Assert.Equal("Sonstiges", CategoryMapper.GetCategory("ein-voellig-unbekannter-prozess"));
    }

    [Fact]
    public void GetCategory_IdleProcess_ReturnsInaktiv()
    {
        Assert.Equal("Inaktiv", CategoryMapper.GetCategory(CategoryMapper.IdleProcessName));
    }

    [Fact]
    public void GetCategory_IsCaseInsensitive()
    {
        Assert.Equal("Browser", CategoryMapper.GetCategory("CHROME"));
    }

    [Fact]
    public void GetCategory_UserOverride_TakesPrecedenceOverBuiltin()
    {
        var overrides = new Dictionary<string, string> { ["chrome"] = "Entwicklung" };

        Assert.Equal("Entwicklung", CategoryMapper.GetCategory("chrome", overrides));
    }

    [Fact]
    public void GetCategory_UserOverride_AppliesToUnknownProcess()
    {
        var overrides = new Dictionary<string, string> { ["meinTool"] = "Entwicklung" };

        Assert.Equal("Entwicklung", CategoryMapper.GetCategory("meinTool", overrides));
    }

    [Fact]
    public void FixedCategories_ContainsInaktivAndSonstiges()
    {
        Assert.Contains("Inaktiv", CategoryMapper.FixedCategories);
        Assert.Contains("Sonstiges", CategoryMapper.FixedCategories);
    }

    [Fact]
    public void MatchTitleRule_PatternContainedInTitle_ReturnsCategory()
    {
        var rules = new Dictionary<string, string> { ["YouTube"] = "Unterhaltung" };

        Assert.Equal("Unterhaltung", CategoryMapper.MatchTitleRule("YouTube - Cooles Video - Chrome", rules));
    }

    [Fact]
    public void MatchTitleRule_IsCaseInsensitive()
    {
        var rules = new Dictionary<string, string> { ["youtube"] = "Unterhaltung" };

        Assert.Equal("Unterhaltung", CategoryMapper.MatchTitleRule("YOUTUBE - Video", rules));
    }

    [Fact]
    public void MatchTitleRule_NoMatchingPattern_ReturnsNull()
    {
        var rules = new Dictionary<string, string> { ["YouTube"] = "Unterhaltung" };

        Assert.Null(CategoryMapper.MatchTitleRule("GitHub - Pull Request", rules));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MatchTitleRule_NullOrEmptyTitle_ReturnsNull(string? title)
    {
        var rules = new Dictionary<string, string> { ["YouTube"] = "Unterhaltung" };

        Assert.Null(CategoryMapper.MatchTitleRule(title, rules));
    }

    [Fact]
    public void MatchTitleRule_NoRulesConfigured_ReturnsNull()
    {
        Assert.Null(CategoryMapper.MatchTitleRule("YouTube - Video", null));
    }
}
