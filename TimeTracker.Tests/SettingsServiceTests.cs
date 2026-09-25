using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _filePath;

    public SettingsServiceTests()
    {
        _filePath = Path.Combine(Path.GetTempPath(), $"timetracker-test-settings-{Guid.NewGuid():N}.json");
    }

    public void Dispose()
    {
        if (File.Exists(_filePath))
            File.Delete(_filePath);
    }

    [Fact]
    public void Load_WithoutExistingFile_ReturnsDefaults()
    {
        var service = new SettingsService(_filePath);

        Assert.Empty(service.Current.CategoryOverrides);
        Assert.Equal(2, service.Current.IdleThresholdMinutes);
    }

    [Fact]
    public void Save_Then_Load_RoundTripsChanges()
    {
        var service = new SettingsService(_filePath);
        service.Current.CategoryOverrides["meinTool"] = "Entwicklung";
        service.Current.CategoryLimitMinutes["Browser"] = 60;
        service.Current.IdleThresholdMinutes = 5;
        service.Save();

        var reloaded = new SettingsService(_filePath);

        Assert.Equal("Entwicklung", reloaded.Current.CategoryOverrides["meinTool"]);
        Assert.Equal(60, reloaded.Current.CategoryLimitMinutes["Browser"]);
        Assert.Equal(5, reloaded.Current.IdleThresholdMinutes);
    }

    [Fact]
    public void Load_WithCorruptFile_FallsBackToDefaultsInsteadOfThrowing()
    {
        File.WriteAllText(_filePath, "{ das ist kein gültiges JSON");

        var service = new SettingsService(_filePath);

        Assert.NotNull(service.Current);
        Assert.Empty(service.Current.CategoryOverrides);
    }

    [Fact]
    public void Update_WritesAtomicallyWithoutLeftoverTempFile()
    {
        var service = new SettingsService(_filePath);

        service.Update(s => s.FocusMinutes = 50);

        Assert.False(File.Exists(_filePath + ".tmp"));
        Assert.Equal(50, new SettingsService(_filePath).Current.FocusMinutes);
    }

    [Fact]
    public void Update_RaisesChanged()
    {
        var service = new SettingsService(_filePath);
        var raised = false;
        service.Changed += () => raised = true;

        service.Update(s => s.BreakMinutes = 10);

        Assert.True(raised);
    }

    [Fact]
    public void Import_KeepsLocalSpotifyLoginAndClampsValues()
    {
        var service = new SettingsService(_filePath);
        service.Update(s => s.SpotifyRefreshToken = "lokal");

        service.ImportFromJson("""{ "IdleThresholdMinutes": 0, "DailySummaryHour": 99, "CategoryOverrides": null, "SpotifyRefreshToken": "fremd" }""");

        Assert.Equal("lokal", service.Current.SpotifyRefreshToken);
        Assert.Equal(1, service.Current.IdleThresholdMinutes);
        Assert.Equal(23, service.Current.DailySummaryHour);
        Assert.NotNull(service.Current.CategoryOverrides);
    }

    [Fact]
    public void CustomCategories_ListsOnlyUserDefinedNames()
    {
        var service = new SettingsService(_filePath);
        service.Update(s =>
        {
            s.CategoryOverrides["tarkov"] = "Spiele";
            s.CategoryOverrides["code"] = "Entwicklung";
            s.TitleCategoryRules["Moodle"] = "Uni";
        });

        Assert.Equal(["Spiele", "Uni"], service.Current.CustomCategories.Order());
    }
}
