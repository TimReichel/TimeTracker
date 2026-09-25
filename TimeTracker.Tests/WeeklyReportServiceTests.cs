using System.IO;
using TimeTracker.Core;
using TimeTracker.Services;

namespace TimeTracker.Tests;

public sealed class WeeklyReportServiceTests : IDisposable
{
    private readonly TestEnvironment _env = new();

    public void Dispose() => _env.Dispose();

    private WeeklyReportService CreateService() => new(_env.Statistics, _env.Settings, _env.Paths);

    [Fact]
    public void GenerateNow_CreatesHtmlFileInReportsFolderAndUpdatesLastReportDate()
    {
        _env.Database.AddSeconds("chrome", 120, _env.Today);

        var path = CreateService().GenerateNow();

        Assert.True(File.Exists(path));
        Assert.StartsWith(_env.Paths.Reports, path); // nie in den echten %APPDATA%-Ordner
        var content = File.ReadAllText(path);
        Assert.Contains("Wochenbericht", content);
        Assert.Contains("chrome", content);
        Assert.Equal(Formatting.Iso(_env.Today), _env.Settings.Current.LastWeeklyReportDate);
    }

    [Fact]
    public void GenerateNow_EscapesHtmlInNames()
    {
        _env.Database.AddSeconds("<script>alert(1)</script>", 60, _env.Today);

        var content = File.ReadAllText(CreateService().GenerateNow());

        Assert.DoesNotContain("<script>alert(1)</script>", content);
        Assert.Contains("&lt;script&gt;", content);
    }

    [Fact]
    public void GenerateNow_UsesDecimalPointInCss()
    {
        // Drei Tage mit ungeraden Verhältnissen -> Prozentwerte mit Nachkommastelle.
        _env.Database.AddSeconds("chrome", 300, _env.Today);
        _env.Database.AddSeconds("chrome", 100, _env.Today.AddDays(-1));

        var content = File.ReadAllText(CreateService().GenerateNow());

        Assert.Contains("height:33.3%", content);
        Assert.DoesNotContain("33,3%", content);
    }

    [Fact]
    public void RunIfDue_ReturnsNull_WhenAlreadyRunThisWeek()
    {
        _env.Settings.Update(s => s.LastWeeklyReportDate = Formatting.Iso(_env.Today));

        Assert.Null(CreateService().RunIfDue());
    }

    [Fact]
    public void RunIfDue_GeneratesReport_WhenNeverRunBefore()
    {
        var path = CreateService().RunIfDue();

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
    }
}
