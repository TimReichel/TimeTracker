using TimeTracker.Core;

namespace TimeTracker.Tests;

public class StreakCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 9, 25);
    private static readonly Dictionary<string, int> Limits = new() { ["Unterhaltung"] = 60 };

    private static Dictionary<DateOnly, Dictionary<string, long>> Days(params (int DaysAgo, long Minutes)[] days) =>
        days.ToDictionary(d => Today.AddDays(-d.DaysAgo), d => new Dictionary<string, long> { ["Unterhaltung"] = d.Minutes * 60 });

    [Fact]
    public void WithoutLimits_IsZero() =>
        Assert.Equal(0, StreakCalculator.Compute(Days((1, 10)), new Dictionary<string, int>(), Today));

    [Fact]
    public void TodayDoesNotCount() =>
        Assert.Equal(0, StreakCalculator.Compute(Days((0, 10)), Limits, Today));

    [Fact]
    public void SingleEmptyDaysDoNotBreakTheStreak() =>
        Assert.Equal(2, StreakCalculator.Compute(Days((1, 10), (3, 10)), Limits, Today));

    [Fact]
    public void ThreeEmptyDaysEndTheSearch() =>
        Assert.Equal(1, StreakCalculator.Compute(Days((1, 10), (5, 10)), Limits, Today));

    [Fact]
    public void ReachingTheLimitExactlyCountsAsViolation() =>
        Assert.Equal(1, StreakCalculator.Compute(Days((1, 10), (2, 60), (3, 10)), Limits, Today));
}

public class FormattingTests
{
    [Theory]
    [InlineData(0, "0 Min. 0 Sek.")]
    [InlineData(65, "1 Min. 5 Sek.")]
    [InlineData(3600 + 5 * 60, "1 Std. 5 Min.")]
    [InlineData(-10, "0 Min. 0 Sek.")]
    public void Duration(long seconds, string expected) => Assert.Equal(expected, Formatting.Duration(seconds));

    [Theory]
    [InlineData(59 * 60, "59 Min.")]
    [InlineData(2 * 3600 + 5 * 60, "2:05 Std.")]
    public void DurationShort(long seconds, string expected) => Assert.Equal(expected, Formatting.DurationShort(seconds));

    [Theory]
    [InlineData(12.4, "12 m")]
    [InlineData(1234.5, "1,23 km")]
    public void Distance(double meters, string expected) => Assert.Equal(expected, Formatting.Distance(meters));

    [Fact]
    public void Iso_IsCultureInvariant() => Assert.Equal("2026-01-05", Formatting.Iso(new DateOnly(2026, 1, 5)));
}

public class CategoryPaletteTests
{
    [Fact]
    public void BuiltInCategoriesHaveDistinctColors()
    {
        var colors = new[] { "Entwicklung", "Browser", "Kommunikation", "Büro", "Unterhaltung", "System" }
            .Select(c => CategoryPalette.For(c).Light).ToList();

        Assert.Equal(colors.Count, colors.Distinct().Count());
    }

    [Fact]
    public void IdleAndOtherAreNeutral()
    {
        Assert.Equal(CategoryPalette.Idle, CategoryPalette.For(CategoryMapper.IdleCategory));
        Assert.Equal(CategoryPalette.Other, CategoryPalette.For(CategoryMapper.OtherCategory));
    }

    [Fact]
    public void CustomCategoryColorDoesNotDependOnListOrder()
    {
        var a = CategoryPalette.For("Spiele", ["Spiele", "Uni"]);
        var b = CategoryPalette.For("Spiele", ["Uni", "Spiele"]);

        Assert.Equal(a, b);
        Assert.NotEqual(CategoryPalette.Other, a);
        Assert.NotEqual(a, CategoryPalette.For("Uni", ["Uni", "Spiele"]));
    }

    [Fact]
    public void ThirdCustomCategoryFallsBackToNeutral() =>
        Assert.Equal(CategoryPalette.Other, CategoryPalette.For("Zeta", ["Alpha", "Beta", "Zeta"]));
}
