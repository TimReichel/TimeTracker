using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services.Spotify;

/// <summary>
/// Fills in the metadata for the music profile in the background, throttled to at most one request
/// per call (the tracking poll calls every 15 s):
/// 1. Genres of unknown artists (GET /v1/artists/{id} - the batch request for several artists is no longer
///    available for apps in development mode since February 2026).
/// 2. Release year of older songs played before this feature existed, via search (a match only
///    if the artist matches; remasters/compilations can skew the year).
/// On 429 (quota exhausted) the wait time from Retry-After is honoured. No additional
/// OAuth scopes needed.
/// </summary>
public sealed class SpotifyMetadataService
{
    private const string ApiBase = "https://api.spotify.com/v1/";

    private readonly UsageDatabase _database;
    private readonly HttpClient _http;
    private DateTime _pausedUntil = DateTime.MinValue;
    private int _running;

    public SpotifyMetadataService(UsageDatabase database, HttpClient? http = null)
    {
        _database = database;
        _http = http ?? new HttpClient();
    }

    /// <summary>Does at most one step. Never runs twice at once; errors are swallowed (the next poll retries).</summary>
    public async Task RunOnceAsync(string accessToken)
    {
        if (DateTime.Now < _pausedUntil || Interlocked.Exchange(ref _running, 1) == 1)
            return;

        try
        {
            var artist = (await Task.Run(() => _database.GetSpotifyArtistsMissingMeta(1))).FirstOrDefault();
            if (artist.Id is not null)
            {
                await ResolveArtistAsync(accessToken, artist.Id, artist.Name);
                return;
            }

            var track = (await Task.Run(() => _database.GetSpotifyTracksMissingMeta(1))).FirstOrDefault();
            if (track.Track is not null)
                await ResolveTrackAsync(accessToken, track.Track, track.Artist);
        }
        catch
        {
            // Network/JSON - retry on the next poll.
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private async Task ResolveArtistAsync(string accessToken, string artistId, string artistName)
    {
        var artist = await GetAsync<ArtistResponse>(accessToken, $"artists/{Uri.EscapeDataString(artistId)}");
        if (artist.Status == HttpStatusCode.NotFound)
        {
            await Task.Run(() => _database.SaveSpotifyArtistMeta(artistId, artistName, []));
            return;
        }
        if (artist.Value is { } value)
            await Task.Run(() => _database.SaveSpotifyArtistMeta(artistId, value.Name ?? artistName, value.Genres ?? []));
    }

    private async Task ResolveTrackAsync(string accessToken, string trackName, string artistName)
    {
        var query = $"track:{Clean(trackName)} artist:{Clean(artistName)}";
        var result = await GetAsync<SearchResponse>(accessToken, $"search?type=track&limit=5&q={Uri.EscapeDataString(query)}");
        if (result.Value is null)
            return; // error/429 - retry later

        var match = PickMatch(result.Value.Tracks?.Items ?? [], trackName, artistName);
        await Task.Run(() =>
        {
            if (match is null)
                _database.SaveSpotifyTrackMeta(trackName, artistName, null, null, null, "notfound");
            else
                _database.SaveSpotifyTrackMeta(trackName, artistName, match.Id,
                    MusicProfileCalculator.ParseReleaseYear(match.Album?.ReleaseDate), match.Artists?.FirstOrDefault()?.Id, "search");
        });
    }

    /// <summary>Best search match: the primary artist must match; exact title before title prefix (e.g. "– Remastered").</summary>
    internal static SpotifyTrack? PickMatch(IReadOnlyList<SpotifyTrack> candidates, string trackName, string artistName)
    {
        var sameArtist = candidates
            .Where(t => string.Equals(t.Artists?.FirstOrDefault()?.Name, artistName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return sameArtist.FirstOrDefault(t => string.Equals(t.Name, trackName, StringComparison.OrdinalIgnoreCase))
               ?? sameArtist.FirstOrDefault(t => t.Name.StartsWith(trackName, StringComparison.OrdinalIgnoreCase));
    }

    // Quotes/colons would confuse Spotify's field search.
    private static string Clean(string text) => text.Replace("\"", " ").Replace(":", " ").Trim();

    private async Task<(T? Value, HttpStatusCode Status)> GetAsync<T>(string accessToken, string path) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiBase + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await _http.SendAsync(request);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(5);
            _pausedUntil = DateTime.Now + (wait < TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait);
            return (null, response.StatusCode);
        }
        if (!response.IsSuccessStatusCode)
            return (null, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<T>(), response.StatusCode);
    }

    // ------------------------------------------------------------------ JSON

    private sealed class ArtistResponse
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("genres")] public List<string>? Genres { get; set; }
    }

    private sealed class SearchResponse
    {
        [JsonPropertyName("tracks")] public SearchPage? Tracks { get; set; }
    }

    private sealed class SearchPage
    {
        [JsonPropertyName("items")] public List<SpotifyTrack>? Items { get; set; }
    }
}

/// <summary>Track object of the Web API (only the fields used) - for "currently playing" and search.</summary>
public sealed class SpotifyTrack
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("artists")] public List<SpotifyArtistRef>? Artists { get; set; }
    [JsonPropertyName("album")] public SpotifyAlbumRef? Album { get; set; }
}

public sealed class SpotifyArtistRef
{
    [JsonPropertyName("id")] public string? Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class SpotifyAlbumRef
{
    [JsonPropertyName("release_date")] public string? ReleaseDate { get; set; }
}
