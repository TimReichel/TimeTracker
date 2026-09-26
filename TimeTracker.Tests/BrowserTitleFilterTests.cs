using TimeTracker.Core;
using TimeTracker.Services;

namespace TimeTracker.Tests;

public sealed class BrowserTitleFilterTests : IDisposable
{
    private static readonly string[] Whitelist = ["YouTube", "Netflix"];
    private readonly TestEnvironment _env = new(new DateOnly(2026, 9, 26));

    public void Dispose() => _env.Dispose();

    [Fact]
    public void Apply_KeepsFullTitle_WhenWhitelistedAndSiteNameOnlyOff() =>
        Assert.Equal("Katzenvideo - YouTube - Google Chrome",
            BrowserTitleFilter.Apply("chrome", "Katzenvideo - YouTube - Google Chrome", Whitelist, siteNameOnly: false));

    [Fact]
    public void Apply_ReturnsSiteName_WhenSiteNameOnly() =>
        Assert.Equal("Netflix", BrowserTitleFilter.Apply("msedge", "Dark | netflix - Microsoft Edge", Whitelist, siteNameOnly: true));

    [Fact]
    public void Apply_DropsTitle_WhenNotWhitelisted() =>
        Assert.Null(BrowserTitleFilter.Apply("chrome", "Kontoauszug - Meine Bank - Google Chrome", Whitelist, siteNameOnly: false));

    [Fact]
    public void Apply_LeavesNonBrowsersUntouched() =>
        Assert.Equal("Program.cs - TimeTracker", BrowserTitleFilter.Apply("Code", "Program.cs - TimeTracker", Whitelist, siteNameOnly: true));

    [Fact]
    public void FilterWindowTitle_IsNoOp_WhenDisabled()
    {
        var settings = new AppSettings { BrowserTitleFilterEnabled = false };
        Assert.Equal("Meine Bank", settings.FilterWindowTitle("chrome", "Meine Bank"));

        settings.BrowserTitleFilterEnabled = true;
        Assert.Null(settings.FilterWindowTitle("chrome", "Meine Bank"));
    }

    [Fact]
    public void SiteNameOnly_KeepsTitleCategoryRulesWorking()
    {
        var stored = BrowserTitleFilter.Apply("chrome", "Katzenvideo - YouTube - Google Chrome", Whitelist, siteNameOnly: true);
        var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["youtube"] = "Unterhaltung" };
        Assert.Equal("Unterhaltung", CategoryMapper.MatchTitleRule(stored, rules));
    }

    [Fact]
    public void RewriteWindowTitles_FiltersTitlesAndSessions_KeepsSeconds()
    {
        var db = _env.Database;
        var day = _env.Today;
        db.AddTitleSeconds("chrome", "Video A - YouTube - Google Chrome", 60, day);
        db.AddTitleSeconds("chrome", "Video B - YouTube - Google Chrome", 40, day);
        db.AddTitleSeconds("chrome", "Meine Bank - Google Chrome", 30, day);
        db.AddTitleSeconds("Code", "Program.cs - TimeTracker", 50, day);
        var nine = day.ToDateTime(new TimeOnly(9, 0));
        db.StartSession(nine, nine.AddMinutes(1), "chrome", "Video A - YouTube - Google Chrome");
        db.StartSession(nine.AddMinutes(1), nine.AddMinutes(2), "chrome", "Meine Bank - Google Chrome");
        db.StartSession(nine.AddMinutes(2), nine.AddMinutes(3), "Code", "Program.cs - TimeTracker");

        var changed = db.RewriteWindowTitles(BrowserTitleFilter.BrowserProcesses,
            (process, title) => BrowserTitleFilter.Apply(process, title, Whitelist, siteNameOnly: true));

        Assert.Equal(5, changed); // 3 Titel-Zeilen + 2 Abschnitte
        var chromeTitles = db.GetTitlesForProcess("chrome", day, day);
        var youtube = Assert.Single(chromeTitles);
        Assert.Equal(new TitleUsageEntry("YouTube", 100), youtube);
        Assert.Single(db.GetTitlesForProcess("Code", day, day));

        var sessions = db.GetSessions(day, day);
        Assert.Equal(["YouTube", null, "Program.cs - TimeTracker"], sessions.Select(s => s.WindowTitle));

        // Zweiter Lauf ändert nichts mehr.
        Assert.Equal(0, db.RewriteWindowTitles(BrowserTitleFilter.BrowserProcesses,
            (process, title) => BrowserTitleFilter.Apply(process, title, Whitelist, siteNameOnly: true)));
    }
}
