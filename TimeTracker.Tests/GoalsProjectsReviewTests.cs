using System.Text.Json;
using TimeTracker.Core;
using TimeTracker.Dashboard;
using TimeTracker.Services;

namespace TimeTracker.Tests;

public sealed class GoalsProjectsReviewTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 9, 25);
    private readonly TestEnvironment _env = new(Today);

    public void Dispose() => _env.Dispose();

    private ReviewService Review => new(_env.Statistics, _env.Database, _env.Settings);

    private static JsonElement ToJson(object value) =>
        JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void GoalStatus_ListsOpenGoalsFirst()
    {
        _env.Settings.Update(s =>
        {
            s.CategoryGoalMinutes["Büro"] = 30;
            s.CategoryGoalMinutes["Entwicklung"] = 60;
            s.CategoryGoalMinutes["System"] = 0; // kein Ziel
        });
        _env.Database.AddSeconds("WINWORD", 1800, Today);
        _env.Database.AddSeconds("Code", 600, Today);

        var goals = _env.Statistics.GetGoalStatus(Today);

        Assert.Equal(["Entwicklung", "Büro"], goals.Select(g => g.Category));
        Assert.False(goals[0].IsMet);
        Assert.True(goals[1].IsMet);
        Assert.True(_env.Statistics.HasGoals);
    }

    [Fact]
    public void GoalStreak_IncludesTodayOnceReached()
    {
        _env.Settings.Update(s => s.CategoryGoalMinutes["Büro"] = 10);
        _env.Database.AddSeconds("WINWORD", 600, Today.AddDays(-1));
        _env.Database.AddSeconds("WINWORD", 600, Today.AddDays(-2));
        Assert.Equal(2, _env.Statistics.GetGoalStreak());

        _env.Database.AddSeconds("WINWORD", 600, Today);
        Assert.Equal(3, _env.Statistics.GetGoalStreak());
    }

    [Fact]
    public void Projects_FromRulesAndPerDayForExport()
    {
        _env.Settings.Update(s => s.ProjectRules["TimeTracker"] = "TimeTracker");
        _env.Database.AddSeconds("Code", 1000, Today);
        _env.Database.AddTitleSeconds("Code", "App.xaml.cs - TimeTracker", 800, Today);
        _env.Database.AddSeconds("Code", 500, Today.AddDays(-1));
        _env.Database.AddTitleSeconds("Code", "x - TimeTracker", 500, Today.AddDays(-1));

        var projects = _env.Statistics.GetProjects(Today.AddDays(-1), Today);
        var byDay = _env.Statistics.GetProjectsByDay(Today.AddDays(-1), Today);

        Assert.Equal(1300, projects.Single(p => p.Name == "TimeTracker").Seconds);
        Assert.Equal(200, projects.Single(p => p.Name == ProjectAggregator.Unassigned).Seconds);
        Assert.Equal(Today.AddDays(-1), byDay[0].Date);
        Assert.Equal(3, byDay.Count);
    }

    [Fact]
    public void Timeline_UsesTitleRulesForCategories()
    {
        _env.Settings.Update(s => s.TitleCategoryRules["YouTube"] = "Unterhaltung");
        var nine = Today.ToDateTime(new TimeOnly(9, 0));
        _env.Database.StartSession(nine, nine.AddMinutes(10), "chrome", "YouTube – Musik");
        _env.Database.StartSession(nine.AddMinutes(10), nine.AddMinutes(20), "chrome", "Doku");

        var blocks = _env.Statistics.GetTimeline(Today);

        Assert.Equal(["Unterhaltung", "Browser"], blocks.Select(b => b.Category));
    }

    [Fact]
    public void ReviewBounds_MonthAndYear()
    {
        var month = ReviewService.Bounds(ReviewPeriod.Month, -1, Today);
        Assert.Equal((new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31)), (month.From, month.To));
        Assert.Equal("August 2026", month.Label);
        Assert.Equal((new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)), (month.PreviousFrom, month.PreviousTo));

        var year = ReviewService.Bounds(ReviewPeriod.Year, 0, Today);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), "2026"), (year.From, year.To, year.Label));
    }

    [Fact]
    public void LongestStreak_NeedsFifteenMinutesPerDay()
    {
        var days = new[]
        {
            new DailyTotal(Today.AddDays(-4), 3600, 0),
            new DailyTotal(Today.AddDays(-3), 900, 0),
            new DailyTotal(Today.AddDays(-2), 60, 0), // zu wenig
            new DailyTotal(Today.AddDays(-1), 3600, 0),
        };

        Assert.Equal(2, ReviewService.LongestStreak(days));
    }

    [Fact]
    public void Review_SummarizesTheMonth()
    {
        _env.Database.AddSeconds("Code", 7200, Today);
        _env.Database.AddSeconds("chrome", 1800, Today.AddDays(-3));
        _env.Database.AddSeconds("Code", 600, Today.AddMonths(-1)); // Vormonat
        var ten = Today.ToDateTime(new TimeOnly(10, 0));
        _env.Database.StartSession(ten, ten.AddHours(1), "Code", null);
        _env.Database.AddSpotifySeconds(Today, "Song", "Band", 300);

        var review = Review.Build(ReviewPeriod.Month, 0);

        Assert.Equal("September 2026", review.Label);
        Assert.Equal(Today, review.To); // laufender Monat endet heute
        Assert.Equal(9000, review.ActiveSeconds);
        Assert.Equal(600, review.PreviousActiveSeconds);
        Assert.Equal(2, review.ActiveDays);
        Assert.Equal(new ReviewDay(Today, 7200), review.BusiestDay);
        Assert.Equal("Code", review.TopApps[0].Name);
        Assert.Equal(10, review.ProductiveHour);
        Assert.Equal("Song", review.TopTrack!.TrackName);
        Assert.False(review.CanGoForward);
    }

    [Fact]
    public void DashboardSnapshot_ContainsNewSections()
    {
        _env.Settings.Update(s =>
        {
            s.CategoryGoalMinutes["Entwicklung"] = 30;
            s.ProjectRules["Repo"] = "Repo";
        });
        _env.Database.AddSeconds("Code", 3600, Today);
        _env.Database.AddTitleSeconds("Code", "Repo", 3600, Today);
        var nine = Today.ToDateTime(new TimeOnly(9, 0));
        _env.Database.StartSession(nine, nine.AddHours(1), "Code", "Repo");

        var json = ToJson(new DashboardApi(_env.Statistics).BuildSnapshot());

        var block = json.GetProperty("timeline")[0];
        Assert.Equal(540, block.GetProperty("start").GetDouble());
        Assert.Equal("Entwicklung", block.GetProperty("category").GetString());
        Assert.StartsWith("#", block.GetProperty("color").GetProperty("light").GetString());
        Assert.Equal("Entwicklung", json.GetProperty("goals")[0].GetProperty("category").GetString());
        Assert.Equal(1, json.GetProperty("goalStreak").GetProperty("days").GetInt32());
        Assert.Equal("Repo", json.GetProperty("projectsWeek").GetProperty("items")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void DashboardReview_ReturnsJsonAndClampsOffset()
    {
        _env.Database.AddSeconds("Code", 3600, Today);
        var api = new DashboardApi(_env.Statistics, review: Review);

        var json = ToJson(api.BuildReview("year", "5")); // Zukunft -> auf 0 begrenzt

        Assert.Equal("2026", json.GetProperty("label").GetString());
        Assert.Equal(3600, json.GetProperty("activeSeconds").GetInt64());
        Assert.Equal(24, json.GetProperty("hours").GetArrayLength());
        Assert.True(ToJson(new DashboardApi(_env.Statistics).BuildReview("month", "0")).TryGetProperty("error", out _));
    }
}

public sealed class MeetingAndDistractionTests
{
    [Theory]
    [InlineData(@"C:#Users#tim#AppData#Roaming#Zoom#bin#Zoom.exe", "Zoom")]
    [InlineData("MSTeams_8wekyb3d8bbwe", "MSTeams")]
    [InlineData("Microsoft.WindowsSoundRecorder_8wekyb3d8bbwe", "Microsoft.WindowsSoundRecorder")]
    public void AppNameFromConsentKey_HandlesPackagedAndClassicApps(string key, string expected)
    {
        Assert.Equal(expected, MeetingDetector.AppNameFromConsentKey(key));
    }

    [Fact]
    public void MatchMeetingApp_IsCaseInsensitiveSubstring()
    {
        Assert.Equal("Teams", MeetingDetector.MatchMeetingApp("MSTeams", ["Zoom", "Teams"]));
        Assert.Null(MeetingDetector.MatchMeetingApp("chrome", AppSettings.DefaultMeetingApps));
        Assert.Null(MeetingDetector.MatchMeetingApp("Discord", AppSettings.DefaultMeetingApps)); // Voice-Chat beim Spielen
        Assert.Equal("atmgr", MeetingDetector.MatchMeetingApp("atmgr", AppSettings.DefaultMeetingApps));
    }

    [Fact]
    public void IsActiveEntry_IgnoresStoppedAndStaleEntries()
    {
        var now = new DateTime(2026, 9, 25, 12, 0, 0, DateTimeKind.Utc);

        Assert.True(MeetingDetector.IsActiveEntry(now.AddMinutes(-30).ToFileTimeUtc(), 0, now));
        Assert.False(MeetingDetector.IsActiveEntry(now.AddMinutes(-30).ToFileTimeUtc(), now.AddMinutes(-1).ToFileTimeUtc(), now));
        // Überbleibsel eines Absturzes: seit Monaten "benutzt gerade"
        Assert.False(MeetingDetector.IsActiveEntry(now.AddDays(-90).ToFileTimeUtc(), 0, now));
        Assert.False(MeetingDetector.IsActiveEntry(0, 0, now));
    }

    [Fact]
    public void DistractionCategory_UsesTitleRulesOverridesAndToggle()
    {
        var settings = new AppSettings();
        settings.TitleCategoryRules["YouTube"] = "Unterhaltung";
        settings.CategoryOverrides["Obsidian"] = "Unterhaltung";

        Assert.Equal("Unterhaltung", DistractionGuard.GetDistractionCategory("chrome", "YouTube – Katzen", settings));
        Assert.Equal("Unterhaltung", DistractionGuard.GetDistractionCategory("Obsidian", null, settings));
        Assert.Equal("Unterhaltung", DistractionGuard.GetDistractionCategory("Spotify", null, settings));
        Assert.Null(DistractionGuard.GetDistractionCategory("Code", "main.cs", settings));

        settings.FocusDistractionHintEnabled = false;
        Assert.Null(DistractionGuard.GetDistractionCategory("Spotify", null, settings));
    }

    [Fact]
    public void Normalize_CleansNewSettings()
    {
        var settings = new AppSettings
        {
            MeetingApps = ["Zoom", " zoom ", "", "Teams"],
            AwayPromptMinutes = -5,
            ProjectRules = null!,
            CategoryGoalMinutes = null!,
            FocusDistractionCategories = null!,
        };

        settings.Normalize();

        Assert.Equal(["Zoom", "Teams"], settings.MeetingApps);
        Assert.Equal(0, settings.AwayPromptMinutes);
        Assert.Empty(settings.ProjectRules);
        Assert.Empty(settings.CategoryGoalMinutes);
        Assert.Empty(settings.FocusDistractionCategories);
    }
}
