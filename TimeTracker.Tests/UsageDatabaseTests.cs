using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

/// <summary>
/// Jeder Test bekommt eine frische temporäre SQLite-Datei (nicht ":memory:", weil UsageDatabase
/// pro Aufruf eine neue Connection öffnet - eine In-Memory-DB wäre dann nach dem ersten Aufruf leer).
/// </summary>
public sealed class UsageDatabaseTests : IDisposable
{
    private readonly string _dbPath;
    private readonly UsageDatabase _database;

    public UsageDatabaseTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"timetracker-test-{Guid.NewGuid():N}.db");
        _database = new UsageDatabase(_dbPath);
    }

    public void Dispose()
    {
        // Best effort: Microsoft.Data.Sqlite poolt Connections, daher kann die Datei kurz nach dem
        // letzten Zugriff noch gesperrt sein. Das Aufräumen ist nur Kosmetik (Temp-Verzeichnis) -
        // ein fehlgeschlagenes Löschen darf den Test nicht zum Fehlschlagen bringen.
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
                // Datei wird noch von einer gepoolten Connection gehalten - beim nächsten Testlauf
                // überschrieben (neuer GUID-Dateiname) bzw. später vom OS-Temp-Cleanup entfernt.
            }
        }
    }

    [Fact]
    public void AddSeconds_AccumulatesAcrossMultipleCalls()
    {
        var date = new DateOnly(2026, 1, 1);

        _database.AddSeconds("chrome", 30, date);
        _database.AddSeconds("chrome", 20, date);

        var usage = _database.GetUsageForDate(date);

        Assert.Single(usage);
        Assert.Equal(50, usage[0].Seconds);
    }

    [Fact]
    public void GetUsageForDate_OrdersByDurationDescending()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddSeconds("chrome", 10, date);
        _database.AddSeconds("devenv", 100, date);

        var usage = _database.GetUsageForDate(date);

        Assert.Equal("devenv", usage[0].Name);
        Assert.Equal("chrome", usage[1].Name);
    }

    [Fact]
    public void GetUsageForRange_SumsAcrossDays()
    {
        _database.AddSeconds("chrome", 10, new DateOnly(2026, 1, 1));
        _database.AddSeconds("chrome", 20, new DateOnly(2026, 1, 2));
        _database.AddSeconds("chrome", 5, new DateOnly(2026, 1, 10)); // außerhalb des Bereichs

        var usage = _database.GetUsageForRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2));

        Assert.Single(usage);
        Assert.Equal(30, usage[0].Seconds);
    }

    [Fact]
    public void AddTitleSeconds_And_GetTitlesForProcess_RoundTrips()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddTitleSeconds("chrome", "GitHub - Pull Request", 15, date);
        _database.AddTitleSeconds("chrome", "GitHub - Pull Request", 5, date);
        _database.AddTitleSeconds("chrome", "YouTube", 3, date);

        var titles = _database.GetTitlesForProcess("chrome", date, date);

        Assert.Equal(2, titles.Count);
        Assert.Equal("GitHub - Pull Request", titles[0].WindowTitle);
        Assert.Equal(20, titles[0].Seconds);
    }

    [Fact]
    public void GetDailyTotals_SeparatesActiveAndIdleSeconds()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddSeconds("chrome", 100, date);
        _database.AddSeconds(CategoryMapper.IdleProcessName, 40, date);

        var totals = _database.GetDailyTotals(date, date);

        Assert.Single(totals);
        Assert.Equal(100, totals[0].ActiveSeconds);
        Assert.Equal(40, totals[0].IdleSeconds);
    }

    [Fact]
    public void DeleteDataOlderThan_RemovesOnlyOlderRows()
    {
        _database.AddSeconds("chrome", 10, new DateOnly(2026, 1, 1));
        _database.AddSeconds("chrome", 10, new DateOnly(2026, 6, 1));
        _database.AddTitleSeconds("chrome", "Alt", 10, new DateOnly(2026, 1, 1));

        _database.AddActivity(new DateOnly(2026, 1, 1), 5, 5, 1);
        _database.AddSpotifySeconds(new DateOnly(2026, 1, 1), "Alt", "Alt", 30);

        var deleted = _database.DeleteDataOlderThan(new DateOnly(2026, 3, 1));

        Assert.Equal(4, deleted); // usage + usage_titles + activity + spotify_listen - alle Tabellen
        Assert.Equal(0, _database.GetActivityForRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1)).Clicks);
        Assert.Empty(_database.GetSpotifyTracksForRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1)));
        Assert.Empty(_database.GetUsageForDate(new DateOnly(2026, 1, 1)));
        Assert.Single(_database.GetUsageForDate(new DateOnly(2026, 6, 1)));
        Assert.Empty(_database.GetTitlesForProcess("chrome", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void AddActivity_AccumulatesClicksKeystrokesAndDistance()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddActivity(date, clicks: 3, keystrokes: 50, distanceMeters: 1.5);
        _database.AddActivity(date, clicks: 2, keystrokes: 10, distanceMeters: 0.5);

        var totals = _database.GetActivityForRange(date, date);

        Assert.Equal(5, totals.Clicks);
        Assert.Equal(60, totals.Keystrokes);
        Assert.Equal(2.0, totals.DistanceMeters, precision: 5);
    }

    [Fact]
    public void GetActivityForRange_WithNoData_ReturnsZeroes()
    {
        var totals = _database.GetActivityForRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1));

        Assert.Equal(0, totals.Clicks);
        Assert.Equal(0, totals.Keystrokes);
        Assert.Equal(0, totals.DistanceMeters);
    }

    [Fact]
    public void GetAllTitlesForRange_ReturnsEntriesAcrossAllProcessesForSingleDay()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddTitleSeconds("chrome", "YouTube - Video", 30, date);
        _database.AddTitleSeconds("devenv", "MainWindow.xaml.cs", 60, date);
        _database.AddTitleSeconds("chrome", "GitHub", 10, new DateOnly(2026, 1, 2)); // anderer Tag

        var titles = _database.GetAllTitlesForRange(date, date);

        Assert.Equal(2, titles.Count);
        Assert.Contains(titles, t => t.ProcessName == "chrome" && t.WindowTitle == "YouTube - Video" && t.Seconds == 30);
        Assert.Contains(titles, t => t.ProcessName == "devenv" && t.WindowTitle == "MainWindow.xaml.cs" && t.Seconds == 60);
    }

    [Fact]
    public void GetAllTitlesForRange_SumsSameTitleAcrossMultipleDays()
    {
        _database.AddTitleSeconds("chrome", "GitHub", 10, new DateOnly(2026, 1, 1));
        _database.AddTitleSeconds("chrome", "GitHub", 20, new DateOnly(2026, 1, 2));

        var titles = _database.GetAllTitlesForRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2));

        Assert.Single(titles);
        Assert.Equal(30, titles[0].Seconds);
    }

    [Fact]
    public void GetDistinctProcessNames_ExcludesIdleMarker()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddSeconds("chrome", 10, date);
        _database.AddSeconds(CategoryMapper.IdleProcessName, 10, date);

        var names = _database.GetDistinctProcessNames();

        Assert.Contains("chrome", names);
        Assert.DoesNotContain(CategoryMapper.IdleProcessName, names);
    }

    [Fact]
    public void AddSpotifySeconds_AccumulatesForSameTrack()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddSpotifySeconds(date, "Song A", "Artist A", 15);
        _database.AddSpotifySeconds(date, "Song A", "Artist A", 15);

        var tracks = _database.GetSpotifyTracksForRange(date, date);

        Assert.Single(tracks);
        Assert.Equal(30, tracks[0].Seconds);
    }

    [Fact]
    public void GetSpotifyTracksForRange_SameTrackTitleDifferentArtist_KeptSeparate()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddSpotifySeconds(date, "Intro", "Artist A", 20);
        _database.AddSpotifySeconds(date, "Intro", "Artist B", 10);

        var tracks = _database.GetSpotifyTracksForRange(date, date);

        Assert.Equal(2, tracks.Count);
        Assert.Contains(tracks, t => t.ArtistName == "Artist A" && t.Seconds == 20);
        Assert.Contains(tracks, t => t.ArtistName == "Artist B" && t.Seconds == 10);
    }

    [Fact]
    public void GetSpotifyArtistsForRange_SumsAcrossTracks()
    {
        var date = new DateOnly(2026, 1, 1);
        _database.AddSpotifySeconds(date, "Song A", "Same Artist", 20);
        _database.AddSpotifySeconds(date, "Song B", "Same Artist", 15);
        _database.AddSpotifySeconds(date, "Song C", "Other Artist", 5);

        var artists = _database.GetSpotifyArtistsForRange(date, date);

        Assert.Equal(2, artists.Count);
        Assert.Equal("Same Artist", artists[0].Name); // absteigend sortiert
        Assert.Equal(35, artists[0].Seconds);
    }

    [Fact]
    public void GetSpotifyTracksForRange_WithNoData_ReturnsEmpty()
    {
        var tracks = _database.GetSpotifyTracksForRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1));
        Assert.Empty(tracks);
    }

    [Fact]
    public void GetSpotifyAllTimeStats_WithNoData_ReturnsZeroesAndNullDates()
    {
        var stats = _database.GetSpotifyAllTimeStats();

        Assert.Equal(0, stats.TotalSeconds);
        Assert.Equal(0, stats.TrackCount);
        Assert.Equal(0, stats.ArtistCount);
        Assert.Equal(0, stats.DayCount);
        Assert.Null(stats.FirstDate);
        Assert.Null(stats.LastDate);
    }

    [Fact]
    public void GetSpotifyAllTimeStats_AggregatesAcrossAllDays()
    {
        _database.AddSpotifySeconds(new DateOnly(2026, 1, 10), "Song A", "Artist A", 120);
        _database.AddSpotifySeconds(new DateOnly(2026, 1, 10), "Song B", "Artist A", 60);
        _database.AddSpotifySeconds(new DateOnly(2026, 2, 5), "Song A", "Artist A", 30);
        _database.AddSpotifySeconds(new DateOnly(2026, 3, 1), "Song C", "Artist B", 90);

        var stats = _database.GetSpotifyAllTimeStats();

        Assert.Equal(300, stats.TotalSeconds);
        Assert.Equal(3, stats.TrackCount);   // Song A / Song B / Song C
        Assert.Equal(2, stats.ArtistCount);  // Artist A / Artist B
        Assert.Equal(3, stats.DayCount);     // 3 unterschiedliche Tage
        Assert.Equal(new DateOnly(2026, 1, 10), stats.FirstDate);
        Assert.Equal(new DateOnly(2026, 3, 1), stats.LastDate);
    }

    [Fact]
    public void GetSpotifyAllTimeStats_SameTrackTitleDifferentArtist_CountedSeparately()
    {
        _database.AddSpotifySeconds(new DateOnly(2026, 1, 1), "Intro", "Artist A", 40);
        _database.AddSpotifySeconds(new DateOnly(2026, 1, 1), "Intro", "Artist B", 40);

        var stats = _database.GetSpotifyAllTimeStats();

        Assert.Equal(2, stats.TrackCount);
        Assert.Equal(2, stats.ArtistCount);
        Assert.Equal(1, stats.DayCount);
    }

    [Fact]
    public void GetSpotifyStatsForRange_OnlyCountsDaysInsideRange()
    {
        _database.AddSpotifySeconds(new DateOnly(2026, 12, 1), "Old", "Artist A", 500);
        _database.AddSpotifySeconds(new DateOnly(2026, 12, 2), "New", "Artist B", 60);
        _database.AddSpotifySeconds(new DateOnly(2026, 12, 5), "New", "Artist B", 40);

        var stats = _database.GetSpotifyStatsForRange(new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 6));

        Assert.Equal(100, stats.TotalSeconds);
        Assert.Equal(1, stats.TrackCount);
        Assert.Equal(1, stats.ArtistCount);
        Assert.Equal(2, stats.DayCount);
        Assert.Equal(new DateOnly(2026, 12, 2), stats.FirstDate);
    }
}
