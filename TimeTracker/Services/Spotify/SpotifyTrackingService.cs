using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services.Spotify;

/// <summary>
/// Fragt periodisch die Spotify-Web-API ab, welcher Song gerade läuft, und verbucht die Zeit
/// pro Song analog zu <see cref="TrackingService"/>. Läuft unabhängig davon, ob Spotify gerade
/// das aktive Fenster ist - das ist der ganze Punkt gegenüber reinem Fenstertitel-Tracking
/// (Musik läuft praktisch immer im Hintergrund).
/// </summary>
public sealed class SpotifyTrackingService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    // Songs, die kürzer als das gespielt werden, gelten als "geskippt" statt "gehört" und werden
    // gar nicht erst in die DB geschrieben (siehe Skip-Filter in PollAsync).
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

    // DispatcherTimer.Tick feuert weiter im 15s-Takt, auch wenn ein vorheriger PollAsync-Aufruf
    // (z. B. wegen einer langsamen API-Antwort oder Token-Refresh) noch läuft - der async-Handler
    // gibt die Kontrolle beim ersten await zurück, das reicht dem Dispatcher, um pünktlich erneut
    // zu ticken. Ohne diese Sperre könnten zwei überlappende Aufrufe gleichzeitig auf
    // _currentKey/_accumulatedSeconds/_hasLoggedCurrentKey zugreifen und Hörzeit doppelt zählen
    // oder verlieren.
    private bool _isPolling;

    /// <summary>Titel/Künstler des zuletzt erkannten, gerade laufenden Songs (für die Tray-Anzeige o. Ä.).</summary>
    public (string Track, string Artist)? NowPlaying { get; private set; }

    /// <summary>Wird nach jedem Poll ausgelöst (auch wenn sich nichts geändert hat) - z. B. um den Tray-Tooltip zu aktualisieren.</summary>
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

            // 204 = gerade nichts aktiv (z. B. pausiert oder kein Gerät verbunden).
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
                // Songwechsel: der bisherige Song wurde entweder schon geloggt (steady state,
                // s.u.) oder war ein Skip unter der Schwelle - in beiden Fällen einfach neu
                // anfangen zu zählen, nichts nachträglich verwerfen (das passiert weiter unten
                // automatisch, indem ein zu kurzer Song die Schwelle nie erreicht).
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
                    return; // noch unter der Skip-Schwelle - abwarten statt schon zu schreiben

                // Schwelle gerade überschritten: die bisher aufgelaufene Zeit auf einmal
                // nachtragen, danach normal pollweise weiterschreiben.
                var buffered = _accumulatedSeconds;
                await Task.Run(() =>
                {
                    _database.AddSpotifySeconds(today, item.Name, artistName, buffered);
                    // Metadaten fürs Musik-Profil einmal pro Song mitnehmen - stecken schon in dieser Antwort.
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
            // Netzwerkfehler, abgelaufenes Token trotz Refresh-Versuch usw. - beim nächsten
            // Poll erneut versuchen, statt die App zu stören.
        }
        finally
        {
            _isPolling = false;
            NowPlayingChanged?.Invoke();

            // Genres/Erscheinungsjahre im Hintergrund ergänzen (höchstens eine Anfrage pro Poll) - im
            // finally, weil der Poll oft früh per return endet (pausiert, Skip-Schwelle); nicht abwarten,
            // damit "läuft gerade" nie davon ausgebremst wird.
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
