using TimeTracker.Core;

namespace TimeTracker.Tests;

public sealed class TimelineBuilderTests
{
    private static readonly DateTime Day = new(2026, 9, 25);

    private static SessionEntry S(int id, string start, string end, string process, string? title = null) =>
        new(id, Day.Add(TimeSpan.Parse(start)), Day.Add(TimeSpan.Parse(end)), process, title);

    private static string CategoryOf(string process, string? title) =>
        title?.Contains("YouTube") == true ? "Entertainment" : CategoryMapper.GetCategory(process);

    [Fact]
    public void Build_MergesSameProcessAcrossTitleChangesAndSmallGaps()
    {
        var blocks = TimelineBuilder.Build(
        [
            S(1, "09:00:00", "09:10:00", "Code", "a.cs"),
            S(2, "09:10:30", "09:30:00", "Code", "b.cs"), // 30 s gap -> same block
            S(3, "09:30:00", "09:31:00", "Code", "b.cs"),
        ], CategoryOf);

        var block = Assert.Single(blocks);
        Assert.Equal(Day.AddHours(9), block.Start);
        Assert.Equal(Day.AddHours(9).AddMinutes(31), block.End);
        Assert.Equal(30 * 60 + 30, block.Seconds); // sum of the spans, the 30 s gap does not count
        Assert.Equal("b.cs", block.Title);          // title with the most time
    }

    [Fact]
    public void Build_SplitsOnLongGapProcessChangeAndCategoryChange()
    {
        var blocks = TimelineBuilder.Build(
        [
            S(1, "09:00:00", "09:10:00", "chrome", "Doku"),
            S(2, "09:10:00", "09:20:00", "chrome", "YouTube – Cats"), // title rule -> different category
            S(3, "09:20:00", "09:30:00", "Code"),
            S(4, "09:35:00", "09:40:00", "Code"),                       // 5 min gap
        ], CategoryOf);

        Assert.Equal(["Browser", "Entertainment", "Development", "Development"], blocks.Select(b => b.Category));
    }

    [Fact]
    public void Build_SortsInputAndMarksIdle()
    {
        var blocks = TimelineBuilder.Build(
        [
            S(2, "10:00:00", "10:20:00", CategoryMapper.IdleProcessName),
            S(1, "09:00:00", "10:00:00", "Code"),
        ], (p, _) => p == CategoryMapper.IdleProcessName ? CategoryMapper.IdleCategory : "Development");

        Assert.Equal(2, blocks.Count);
        Assert.False(blocks[0].IsIdle);
        Assert.True(blocks[1].IsIdle);
    }

    [Fact]
    public void HourlySeconds_SplitsSessionsAtHourBoundaries()
    {
        var hours = TimelineBuilder.HourlySeconds([S(1, "09:50:00", "11:10:00", "Code"), S(2, "23:30:00", "23:40:00", "chrome")]);

        Assert.Equal(600, hours[9]);
        Assert.Equal(3600, hours[10]);
        Assert.Equal(600, hours[11]);
        Assert.Equal(600, hours[23]);
        Assert.Equal(5400, hours.Sum());
    }

    [Fact]
    public void HourlySeconds_HonorsFilter()
    {
        var hours = TimelineBuilder.HourlySeconds(
            [S(1, "09:00:00", "10:00:00", "Code"), S(2, "10:00:00", "11:00:00", "Spotify")],
            s => s.ProcessName != "Spotify");

        Assert.Equal(3600, hours.Sum());
    }
}

public sealed class ProjectAggregatorTests
{
    private static readonly Dictionary<string, string> Rules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LinuxMGMT"] = "LinuxMGMT",
        ["LinuxMGMT-agent"] = "Agent",
        ["EXCEL"] = "Accounting",
    };

    [Fact]
    public void Match_UsesTitleOrProcessAndPrefersLongestPattern()
    {
        Assert.Equal("LinuxMGMT", ProjectAggregator.Match("Code", "main.py - LinuxMGMT - VS Code", Rules));
        Assert.Equal("Agent", ProjectAggregator.Match("Code", "x.py - linuxmgmt-agent", Rules));
        Assert.Equal("Accounting", ProjectAggregator.Match("EXCEL", null, Rules));
        Assert.Null(ProjectAggregator.Match("chrome", "Nachrichten", Rules));
    }

    [Fact]
    public void Aggregate_SplitsTitlesThenRemainderAndIgnoresIdle()
    {
        var projects = ProjectAggregator.Aggregate(
            [new UsageEntry("Code", 1000), new UsageEntry("EXCEL", 300), new UsageEntry("chrome", 200), new UsageEntry(CategoryMapper.IdleProcessName, 999)],
            [new ProcessTitleUsage("Code", "a.py - LinuxMGMT", 700), new ProcessTitleUsage("chrome", "LinuxMGMT – GitHub", 50)],
            Rules);

        Assert.Equal(750, projects.Single(p => p.Name == "LinuxMGMT").Seconds);
        Assert.Equal(300, projects.Single(p => p.Name == "Accounting").Seconds);
        // 300 s Code without title + 150 s chrome without a match
        Assert.Equal(450, projects.Single(p => p.Name == ProjectAggregator.Unassigned).Seconds);
        Assert.Equal(ProjectAggregator.Unassigned, projects[^1].Name);
        Assert.Equal(1500, projects.Sum(p => p.Seconds));
    }

    [Fact]
    public void Aggregate_WithoutRulesPutsEverythingUnassigned()
    {
        var projects = ProjectAggregator.Aggregate([new UsageEntry("Code", 100)], [], new Dictionary<string, string>());

        var only = Assert.Single(projects);
        Assert.Equal(ProjectAggregator.Unassigned, only.Name);
    }
}

public sealed class AwayTrackerTests
{
    private static readonly DateTime Noon = new(2026, 9, 25, 12, 0, 0);

    [Fact]
    public void End_ReturnsPeriodOnlyAboveMinimum()
    {
        var tracker = new AwayTracker();
        for (var i = 1; i <= 12; i++)
            tracker.AddIdle(Noon.AddSeconds(5 * i), 5); // 1 minute

        Assert.Null(tracker.End(TimeSpan.FromMinutes(2)));
        Assert.False(tracker.IsAway);

        for (var i = 1; i <= 36; i++)
            tracker.AddIdle(Noon.AddSeconds(5 * i), 5); // 3 minutes
        var period = tracker.End(TimeSpan.FromMinutes(2));

        Assert.NotNull(period);
        Assert.Equal(180, period.TotalSeconds);
        Assert.Equal(Noon, period.Start);
        Assert.Equal(Noon.AddSeconds(180), period.End);
    }

    [Fact]
    public void End_WithZeroMinimumNeverReports()
    {
        var tracker = new AwayTracker();
        tracker.AddIdle(Noon, 3600);

        Assert.Null(tracker.End(TimeSpan.Zero));
    }

    [Fact]
    public void AddIdle_SplitsAcrossMidnight()
    {
        var tracker = new AwayTracker();
        var beforeMidnight = new DateTime(2026, 9, 25, 23, 59, 55);
        tracker.AddIdle(beforeMidnight, 10);
        tracker.AddIdle(beforeMidnight.AddSeconds(15), 15);

        var period = tracker.End(TimeSpan.FromSeconds(1))!;

        Assert.Equal(10, period.IdleSecondsByDate[new DateOnly(2026, 9, 25)]);
        Assert.Equal(15, period.IdleSecondsByDate[new DateOnly(2026, 9, 26)]);
    }

    [Fact]
    public void Reset_DiscardsCollectedTime()
    {
        var tracker = new AwayTracker();
        tracker.AddIdle(Noon, 3600);
        tracker.Reset();

        Assert.False(tracker.IsAway);
        Assert.Null(tracker.End(TimeSpan.FromSeconds(1)));
    }
}

public sealed class GoalStreakTests
{
    private static readonly DateOnly Today = new(2026, 9, 25);
    private static readonly Dictionary<string, int> Goals = new() { ["Office"] = 60 };

    private static Dictionary<string, long> Used(long seconds) => new(StringComparer.OrdinalIgnoreCase) { ["Office"] = seconds };

    [Fact]
    public void ComputeGoals_CountsTodayOnlyOnceMet()
    {
        var days = new Dictionary<DateOnly, Dictionary<string, long>>
        {
            [Today] = Used(1800),               // not reached yet - does not break
            [Today.AddDays(-1)] = Used(3600),
            [Today.AddDays(-2)] = Used(4000),
            [Today.AddDays(-3)] = Used(100),    // missed
            [Today.AddDays(-4)] = Used(9999),
        };
        Assert.Equal(2, StreakCalculator.ComputeGoals(days, Goals, Today));

        days[Today] = Used(3600);
        Assert.Equal(3, StreakCalculator.ComputeGoals(days, Goals, Today));
    }

    [Fact]
    public void ComputeGoals_SkipsEmptyDaysButStopsAfterThree()
    {
        var days = new Dictionary<DateOnly, Dictionary<string, long>>
        {
            [Today.AddDays(-1)] = Used(3600),
            [Today.AddDays(-3)] = Used(3600), // -2 without data (weekend) is skipped
            [Today.AddDays(-8)] = Used(3600), // after 3+ empty days: search ends
        };

        Assert.Equal(2, StreakCalculator.ComputeGoals(days, Goals, Today));
    }

    [Fact]
    public void ComputeGoals_WithoutGoalsIsZero()
    {
        Assert.Equal(0, StreakCalculator.ComputeGoals(new Dictionary<DateOnly, Dictionary<string, long>> { [Today] = Used(1) },
            new Dictionary<string, int> { ["Office"] = 0 }, Today));
    }
}
