using System.IO;
using TimeTracker.Services;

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
}
