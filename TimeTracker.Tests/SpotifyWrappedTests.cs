using TimeTracker.Core;

namespace TimeTracker.Tests;

public class SpotifyWrappedTests
{
    [Theory]
    [InlineData(2022, 11, 30)]
    [InlineData(2023, 11, 29)]
    [InlineData(2024, 12, 4)]
    [InlineData(2025, 12, 3)]
    [InlineData(2026, 12, 2)]
    public void ReleaseDate_MatchesKnownWrappedReleases(int year, int month, int day)
    {
        Assert.Equal(new DateOnly(year, month, day), SpotifyWrapped.ReleaseDate(year));
    }

    [Fact]
    public void CurrentPeriodStart_AfterRelease_IsThisYearsRelease()
    {
        Assert.Equal(new DateOnly(2026, 12, 2), SpotifyWrapped.CurrentPeriodStart(new DateOnly(2026, 12, 6)));
        Assert.Equal(new DateOnly(2026, 12, 2), SpotifyWrapped.CurrentPeriodStart(new DateOnly(2026, 12, 2)));
    }

    [Fact]
    public void CurrentPeriodStart_BeforeRelease_IsLastYearsRelease()
    {
        Assert.Equal(new DateOnly(2025, 12, 3), SpotifyWrapped.CurrentPeriodStart(new DateOnly(2026, 12, 1)));
        Assert.Equal(new DateOnly(2025, 12, 3), SpotifyWrapped.CurrentPeriodStart(new DateOnly(2026, 6, 15)));
    }

    [Fact]
    public void ManualDate_ReplacesEstimateOnlyForItsYear()
    {
        var manual = new DateOnly(2026, 12, 3);

        Assert.Equal(manual, SpotifyWrapped.CurrentPeriodStart(new DateOnly(2026, 12, 6), manual));
        // Before the manual date the previous year's release (estimated) still applies.
        Assert.Equal(new DateOnly(2025, 12, 3), SpotifyWrapped.CurrentPeriodStart(new DateOnly(2026, 12, 2), manual));
        // In the following year the estimate applies again.
        Assert.Equal(new DateOnly(2027, 12, 1), SpotifyWrapped.CurrentPeriodStart(new DateOnly(2027, 12, 5), manual));
    }
}
