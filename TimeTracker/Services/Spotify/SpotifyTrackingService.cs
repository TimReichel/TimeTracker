using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services.Spotify;

/// <summary>
/// Periodically asks the Spotify Web API which song is playing and records the time
/// per song like <see cref="TrackingService"/>. Runs regardless of whether Spotify is
/// the active window - that is the whole point compared to plain window title tracking
/// (music practically always plays in the background).
/// </summary>
public sealed class SpotifyTrackingService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    // Songs played for less than this count as "skipped" instead of "listened" and are
    // never written to the DB (see the skip filter in PollAsync).
    private const int SkipThresholdSeconds = 30;

    private const string CurrentlyPlayingUrl = "https://api.spotify.com/v1/me/player/currently-playing";

    private readonly SpotifyAuthService _auth;
    private readonly UsageDatabase _database;
    private readonly SpotifyMetadataService _metadata;
    private readonly HttpClient _http = new();
    private readonly DispatcherTimer _timer;

    private (string Track, string Artist)? _currentKey;
    private int _accumulatedSeconds;
    private bool _hasLoggedCurrentKey;

    // DispatcherTimer.Tick keeps firing every 15 s even if a previous PollAsync call
    // (e.g. due to a slow API response or token refresh) is still running - the async handler
    // returns control at the first await, which is enough for the dispatcher to tick again
    // on time. Without this lock two overlapping calls could access
    // _currentKey/_accumulatedSeconds/_hasLoggedCurrentKey at the same time and count listening time twice
    // or lose it.
    private bool _isPolling;

    /// <summary>Title/artist of the most recently detected, currently playing song (for the tray display etc.).</summary>
    public (string Track, string Artist)? NowPlaying { get; private set; }

    /// <summary>Raised after every poll (even if nothing changed) - e.g. to update the tray tooltip.</summary>
    public event Action? NowPlayingChanged;

    public SpotifyTrackingService(SpotifyAuthService auth, UsageDatabase database, SpotifyMetadataService metadata)
    {
        _auth = auth;
        _database = database;
        _metadata = metadata;
        _timer = new DispatcherTimer { Interval = PollInterval };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    private async Task PollAsync()
    {
        if (!_auth.IsConnected || _isPolling)
            return;

        _isPolling = true;
        string? accessToken = null;
        try
        {
            accessToken = await _auth.GetAccessTokenAsync();
            if (accessToken is null)
                return;

            using var request = new HttpRequestMessage(HttpMethod.Get, CurrentlyPlayingUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await _http.SendAsync(request);

            // 204 = nothing active right now (e.g. paused or no device connected).
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent || !response.IsSuccessStatusCode)
            {
                NowPlaying = null;
                _currentKey = null;
                return;
            }

            var payload = await response.Content.ReadFromJsonAsync<CurrentlyPlayingResponse>();
            var item = payload?.Item;
            if (payload?.IsPlaying != true || item is null)
            {
                NowPlaying = null;
                _currentKey = null;
                return;
            }

            var artistName = item.Artists?.FirstOrDefault()?.Name ?? "Unbekannt";
            var key = (item.Name, artistName);
            NowPlaying = key;

            if (!key.Equals(_currentKey))
            {
                // Song change: the previous song was either already logged (steady state,
                // see below) or was a skip below the threshold - in both cases simply start
                // counting afresh, discard nothing afterwards (that happens further down
                // automatically because a too-short song never reaches the threshold).
                _currentKey = key;
                _accumulatedSeconds = 0;
                _hasLoggedCurrentKey = false;
            }

            var pollSeconds = (int)PollInterval.TotalSeconds;
            _accumulatedSeconds += pollSeconds;
            var today = DateOnly.FromDateTime(DateTime.Now);

            if (!_hasLoggedCurrentKey)
            {
                if (_accumulatedSeconds < SkipThresholdSeconds)
                    return; // still below the skip threshold - wait instead of writing already

                // Threshold just crossed: record the time accumulated so far at once,
                // then keep writing poll by poll as usual.
                var buffered = _accumulatedSeconds;
                await Task.Run(() =>
                {
                    _database.AddSpotifySeconds(today, item.Name, artistName, buffered);
                    // Take the metadata for the music profile once per song - it is already in this response.
                    _database.SaveSpotifyTrackMeta(item.Name, artistName, item.Id,
                        MusicProfileCalculator.ParseReleaseYear(item.Album?.ReleaseDate), item.Artists?.FirstOrDefault()?.Id, "playback");
                });
                _hasLoggedCurrentKey = true;
                _accumulatedSeconds = 0;
            }
            else
            {
                await Task.Run(() => _database.AddSpotifySeconds(today, item.Name, artistName, pollSeconds));
                _accumulatedSeconds = 0;
            }
        }
        catch
        {
            // Network error, expired token despite a refresh attempt etc. - retry on the next
            // poll instead of disturbing the app.
        }
        finally
        {
            _isPolling = false;
            NowPlayingChanged?.Invoke();

            // Fill in genres/release years in the background (at most one request per poll) - in
            // finally because the poll often ends early via return (paused, skip threshold); not awaited
            // so "currently playing" is never slowed down by it.
            if (accessToken is not null)
                _ = _metadata.RunOnceAsync(accessToken);
        }
    }

    private sealed class CurrentlyPlayingResponse
    {
        [JsonPropertyName("is_playing")]
        public bool IsPlaying { get; set; }

        [JsonPropertyName("item")]
        public SpotifyTrack? Item { get; set; }
    }
}
