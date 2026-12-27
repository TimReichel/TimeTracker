using System.IO;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

public class MusicProfileCalculatorTests
{
    [Theory]
    [InlineData("1997", 1997)]
    [InlineData("1997-05", 1997)]
    [InlineData("1997-05-12", 1997)]
    [InlineData("0000", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("abc", null)]
    public void ParseReleaseYear_HandlesAllSpotifyPrecisions(string? input, int? expected)
    {
        Assert.Equal(expected, MusicProfileCalculator.ParseReleaseYear(input));
    }

    [Fact]
    public void WeightedMedianYear_FollowsListeningTimeNotTrackCount()
    {
        // Three short songs from the 80s, but most of the time 2010.
        var years = new List<(int, long)> { (1985, 100), (1986, 100), (1987, 100), (2010, 1000) };
        Assert.Equal(2010, MusicProfileCalculator.WeightedMedianYear(years));
    }

    [Fact]
    public void WeightedMedianYear_EmptyIsNull()
    {
        Assert.Null(MusicProfileCalculator.WeightedMedianYear([]));
        Assert.Null(MusicProfileCalculator.WeightedAverageYear([]));
    }

    [Fact]
    public void ListeningAge_IsReferenceMinusMedianPlusReminiscenceAge()
    {
        Assert.Equal(2026 - 2005 + MusicProfileCalculator.ReminiscenceAge, MusicProfileCalculator.ListeningAge(2005, 2026));
        // Brand-new music -> never younger than the reminiscence age
        Assert.Equal(MusicProfileCalculator.ReminiscenceAge, MusicProfileCalculator.ListeningAge(2026, 2026));
        Assert.Null(MusicProfileCalculator.ListeningAge(null, 2026));
    }

    [Fact]
    public void Decades_GroupAndSortByListeningTime()
    {
        var decades = MusicProfileCalculator.Decades([(1999, 50), (1991, 50), (2004, 300)]);
        Assert.Equal(["2000s", "1990s"], decades.Select(d => d.Label));
        Assert.Equal(100, decades[1].Seconds);
    }

    [Fact]
    public void PickMatch_RequiresSameArtistAndPrefersExactTitle()
    {
        var candidates = new List<SpotifyTrack>
        {
            Track("Numb", "Someone Else"),
            Track("Numb - Live", "Linkin Park"),
            Track("Numb", "Linkin Park"),
        };
        Assert.Same(candidates[2], SpotifyMetadataService.PickMatch(candidates, "Numb", "linkin park"));
        Assert.Same(candidates[1], SpotifyMetadataService.PickMatch(candidates[..2], "Numb", "Linkin Park"));
        Assert.Null(SpotifyMetadataService.PickMatch([candidates[0]], "Numb", "Linkin Park"));

        static SpotifyTrack Track(string name, string artist) =>
            new() { Name = name, Artists = [new SpotifyArtistRef { Name = artist }] };
    }
}

public class SpotifyMetaDatabaseTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"tt-meta-{Guid.NewGuid():N}.db");
    private readonly UsageDatabase _db;
    private static readonly DateOnly Day = new(2026, 12, 10);

    public SpotifyMetaDatabaseTests() => _db = new UsageDatabase(_path);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
            if (File.Exists(file)) File.Delete(file);
    }

    [Fact]
    public void MissingMeta_OrderedByListeningTime_AndDisappearsOnceSaved()
    {
        _db.AddSpotifySeconds(Day, "Short", "A", 40);
        _db.AddSpotifySeconds(Day, "Long", "B", 400);

        Assert.Equal([("Long", "B"), ("Short", "A")], _db.GetSpotifyTracksMissingMeta(10));

        _db.SaveSpotifyTrackMeta("Long", "B", null, null, null, "notfound");
        Assert.Equal([("Short", "A")], _db.GetSpotifyTracksMissingMeta(10));
        Assert.Equal((1, 2), _db.GetSpotifyMetaProgress());
    }

    [Fact]
    public void SearchResult_NeverOverwritesPlaybackMeta()
    {
        _db.AddSpotifySeconds(Day, "Song", "A", 100);
        _db.SaveSpotifyTrackMeta("Song", "A", "id1", 2001, "artistA", "playback");
        _db.SaveSpotifyTrackMeta("Song", "A", "id2", 2015, "artistA", "search");

        Assert.Equal([(2001, 100L)], _db.GetSpotifyReleaseYears(Day, Day));
    }

    [Fact]
    public void Genres_WeightedBySecondsViaPrimaryArtist()
    {
        _db.AddSpotifySeconds(Day, "Rock Song", "A", 300);
        _db.AddSpotifySeconds(Day, "Pop Song", "B", 100);
        _db.AddSpotifySeconds(Day, "Unknown", "C", 50);
        _db.SaveSpotifyTrackMeta("Rock Song", "A", "t1", 2000, "a", "playback");
        _db.SaveSpotifyTrackMeta("Pop Song", "B", "t2", 2020, "b", "playback");
        _db.SaveSpotifyTrackMeta("Unknown", "C", "t3", null, "c", "playback");

        Assert.Equal([("a", "A"), ("b", "B"), ("c", "C")], _db.GetSpotifyArtistsMissingMeta(10).OrderBy(x => x.Id));

        _db.SaveSpotifyArtistMeta("a", "A", ["rock", "alternative rock"]);
        _db.SaveSpotifyArtistMeta("b", "B", ["pop"]);
        _db.SaveSpotifyArtistMeta("c", "C", []); // no genres - still done

        Assert.Empty(_db.GetSpotifyArtistsMissingMeta(10));
        var genres = _db.GetSpotifyGenres(Day, Day);
        Assert.Equal(["alternative rock", "pop", "rock"], genres.Select(g => g.Name).Order());
        Assert.Equal("pop", genres[^1].Name); // sorted by listening time
        Assert.Equal(300, genres.Single(g => g.Name == "rock").Seconds);
        Assert.Equal(400, _db.GetSpotifyGenreCoveredSeconds(Day, Day));
        Assert.Equal([(2000, 300L), (2020, 100L)], _db.GetSpotifyReleaseYears(Day, Day).OrderBy(y => y.Year));
    }
}
