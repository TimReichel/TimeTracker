using TimeTracker.Core;
using TimeTracker.Services;

namespace TimeTracker.Tests;

public sealed class StatisticsServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 9, 25);
    private readonly TestEnvironment _env = new(Today);

    public void Dispose() => _env.Dispose();

    [Fact]
    public void Today_ComesFromInjectedClock()
    {
        Assert.Equal(Today, _env.Statistics.Today);
    }

    [Fact]
    public void GetCategories_AppliesTitleRulesAndAssignsStableColors()
    {
        _env.Database.AddSeconds("chrome", 100, Today);
        _env.Database.AddTitleSeconds("chrome", "YouTube – Cats", 40, Today);
        _env.Settings.Update(s => s.TitleCategoryRules["YouTube"] = "Entertainment");

        var categories = _env.Statistics.GetCategories(Today, Today);

        var browser = categories.Single(c => c.Name == "Browser");
        var fun = categories.Single(c => c.Name == "Entertainment");
        Assert.Equal(60, browser.Seconds);
        Assert.Equal(40, fun.Seconds);
        Assert.Equal(CategoryPalette.For("Browser").Light, browser.ColorLight);
        Assert.NotEqual(browser.ColorLight, fun.ColorLight);
    }

    [Fact]
    public void GetCategories_CanExcludeIdle()
    {
        _env.Database.AddSeconds("chrome", 100, Today);
        _env.Database.AddSeconds(CategoryMapper.IdleProcessName, 50, Today);

        Assert.Contains(_env.Statistics.GetCategories(Today, Today), c => c.Name == CategoryMapper.IdleCategory);
        Assert.DoesNotContain(_env.Statistics.GetCategories(Today, Today, includeIdle: false), c => c.Name == CategoryMapper.IdleCategory);
    }

    [Fact]
    public void GetDailyTotals_FillsMissingDaysWithZero()
    {
        _env.Database.AddSeconds("chrome", 100, Today.AddDays(-2));

        var totals = _env.Statistics.GetDailyTotals(Today.AddDays(-3), Today);

        Assert.Equal(4, totals.Count);
        Assert.Equal([0L, 100L, 0L, 0L], totals.Select(t => t.ActiveSeconds));
    }

    [Fact]
    public void GetApps_ExcludesIdleByDefault()
    {
        _env.Database.AddSeconds("chrome", 100, Today);
        _env.Database.AddSeconds(CategoryMapper.IdleProcessName, 50, Today);

        var apps = _env.Statistics.GetApps(Today, Today);

        Assert.Equal(["chrome"], apps.Select(a => a.Name));
    }

    [Fact]
    public void GetLimitStatus_ReportsUsageAgainstLimit()
    {
        _env.Database.AddSeconds("Discord", 45 * 60, Today);
        _env.Settings.Update(s => s.CategoryLimitMinutes["Communication"] = 30);

        var status = Assert.Single(_env.Statistics.GetLimitStatus(Today));

        Assert.Equal("Communication", status.Category);
        Assert.True(status.IsExceeded);
        Assert.Equal(1.5, status.Fraction, 3);
    }

    [Fact]
    public void GetLimitStreak_CountsCompliantDaysUntilFirstViolation()
    {
        _env.Settings.Update(s => s.CategoryLimitMinutes["Entertainment"] = 60);
        _env.Database.AddSeconds("vlc", 10 * 60, Today.AddDays(-1));
        _env.Database.AddSeconds("vlc", 20 * 60, Today.AddDays(-2));
        _env.Database.AddSeconds("vlc", 90 * 60, Today.AddDays(-3)); // limit broken
        _env.Database.AddSeconds("vlc", 10 * 60, Today.AddDays(-4));

        Assert.Equal(2, _env.Statistics.GetLimitStreak());
    }

    [Fact]
    public void GetLimitStreak_RespectsTitleRules()
    {
        // The streak used to count only process categories - YouTube in the browser slipped through.
        _env.Settings.Update(s =>
        {
            s.CategoryLimitMinutes["Entertainment"] = 60;
            s.TitleCategoryRules["YouTube"] = "Entertainment";
        });
        _env.Database.AddSeconds("chrome", 10 * 60, Today.AddDays(-1));
        _env.Database.AddSeconds("chrome", 120 * 60, Today.AddDays(-2));
        _env.Database.AddTitleSeconds("chrome", "YouTube", 120 * 60, Today.AddDays(-2));

        Assert.Equal(1, _env.Statistics.GetLimitStreak());
    }

    [Fact]
    public void GetLimitStreak_IsRecomputedAfterSettingsChange()
    {
        _env.Database.AddSeconds("vlc", 90 * 60, Today.AddDays(-1));
        _env.Database.AddSeconds("vlc", 10 * 60, Today.AddDays(-2));
        _env.Settings.Update(s => s.CategoryLimitMinutes["Entertainment"] = 120);
        Assert.Equal(2, _env.Statistics.GetLimitStreak());

        _env.Settings.Update(s => s.CategoryLimitMinutes["Entertainment"] = 60);

        Assert.Equal(0, _env.Statistics.GetLimitStreak());
    }

    [Fact]
    public void GetAchievements_UnlocksByTotals()
    {
        _env.Database.AddSeconds("devenv", 11 * 3600, Today);

        var achievements = _env.Statistics.GetAchievements();

        Assert.True(achievements.Single(a => a.Label == "10 hours").Unlocked);
        Assert.False(achievements.Single(a => a.Label == "100 hours").Unlocked);
    }
}
