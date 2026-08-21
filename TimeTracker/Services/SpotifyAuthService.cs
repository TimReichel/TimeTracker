using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace TimeTracker.Services;

/// <summary>
/// Übernimmt den Spotify-Login per OAuth 2.0 Authorization Code Flow mit PKCE (kein
/// Client-Secret nötig oder gespeichert - passend für eine Desktop-App, die niemals ein Secret
/// geheim halten könnte). Erfordert eine eigene, kostenlos registrierte App unter
/// developer.spotify.com/dashboard mit exakt <see cref="RedirectUri"/> als Redirect-URI und
/// die Client-ID in den Einstellungen (<see cref="AppSettings.SpotifyClientId"/>).
///
/// Angefragter Scope ist bewusst minimal: nur "aktuell abgespielter Song lesen" - keine
/// Wiedergabesteuerung, keine Playlists, kein Schreibzugriff.
/// </summary>
public sealed class SpotifyAuthService
{
    private const string AuthorizeEndpoint = "https://accounts.spotify.com/authorize";
    private const string TokenEndpoint = "https://accounts.spotify.com/api/token";
    private const string Scope = "user-read-currently-playing user-read-playback-state";
    private const int CallbackPort = 51235;
    public static readonly string RedirectUri = $"http://127.0.0.1:{CallbackPort}/spotify-callback";

    private readonly SettingsService _settings;
    private readonly HttpClient _http = new();

    // Schützt den Refresh-Abschnitt in GetAccessTokenAsync: Spotify rotiert das Refresh-Token bei
    // PKCE gelegentlich, d. h. zwei gleichzeitige Refresh-Anfragen mit demselben (dann veralteten)
    // Token würden die zweite mit invalid_grant fehlschlagen lassen und könnten das gespeicherte
    // Token nicht-deterministisch überschreiben. SemaphoreSlim statt lock, weil der geschützte
    // Abschnitt awaitet.
    private readonly SemaphoreSlim _tokenRefreshLock = new(1, 1);
    private bool _isConnecting;

    private string? _accessToken;
    private DateTime _accessTokenExpiresUtc = DateTime.MinValue;

    public bool IsConnected => !string.IsNullOrEmpty(_settings.Current.SpotifyRefreshToken);

    public SpotifyAuthService(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>
    /// Startet den Login: öffnet den Spotify-Autorisierungsdialog im Standardbrowser und wartet
    /// lokal auf den Redirect mit dem Autorisierungscode. Wirft, wenn keine Client-ID gesetzt ist.
    /// </summary>
    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        // Schützt gegen einen zweiten Klick auf "Spotify verbinden …", während der erste Login
        // noch läuft - sonst würde ein zweiter HttpListener versuchen, denselben bereits
        // belegten lokalen Port zu registrieren, und mit einer kryptischen Exception scheitern.
        if (_isConnecting)
            throw new InvalidOperationException("Es läuft bereits ein Spotify-Login-Versuch.");

        var clientId = _settings.Current.SpotifyClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("Keine Spotify-Client-ID in den Einstellungen hinterlegt.");

        _isConnecting = true;
        try
        {
            return await ConnectCoreAsync(clientId, cancellationToken);
        }
        finally
        {
            _isConnecting = false;
        }
    }

    private async Task<bool> ConnectCoreAsync(string clientId, CancellationToken cancellationToken)
    {
        var codeVerifier = GenerateCodeVerifier();
        var codeChallenge = ToCodeChallenge(codeVerifier);
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));

        var authorizeUrl =
            $"{AuthorizeEndpoint}?client_id={Uri.EscapeDataString(clientId)}"
            + "&response_type=code"
            + $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}"
            + $"&scope={Uri.EscapeDataString(Scope)}"
            + "&code_challenge_method=S256"
            + $"&code_challenge={codeChallenge}"
            + $"&state={state}";

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{CallbackPort}/");
        listener.Start();

        Process.Start(new ProcessStartInfo(authorizeUrl) { UseShellExecute = true });

        string code;
        try
        {
            // Zwei Minuten Zeit für den Nutzer, den Login im Browser abzuschließen.
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var contextTask = listener.GetContextAsync();
            var completed = await Task.WhenAny(contextTask, Task.Delay(Timeout.Infinite, linkedCts.Token));
            if (completed != contextTask)
                throw new TimeoutException("Spotify-Login abgebrochen (Zeitüberschreitung oder Abbruch).");

            var context = await contextTask;
            var query = context.Request.QueryString;
            var returnedState = query["state"];
            var error = query["error"];

            string responseHtml;
            if (error is not null)
            {
                responseHtml = "<html><body style='font-family:sans-serif'>Spotify-Login abgelehnt. Dieses Fenster kann geschlossen werden.</body></html>";
            }
            else if (returnedState != state)
            {
                responseHtml = "<html><body style='font-family:sans-serif'>Sicherheitsprüfung fehlgeschlagen (state mismatch). Bitte erneut versuchen.</body></html>";
            }
            else
            {
                responseHtml = "<html><body style='font-family:sans-serif'>✅ Spotify verbunden! Dieses Fenster kann geschlossen werden.</body></html>";
            }

            var bytes = Encoding.UTF8.GetBytes(responseHtml);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, cancellationToken);
            context.Response.OutputStream.Close();

            if (error is not null || returnedState != state)
                return false;

            code = query["code"] ?? throw new InvalidOperationException("Kein Autorisierungscode erhalten.");
        }
        finally
        {
            listener.Stop();
        }

        var tokenResponse = await _http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["client_id"] = clientId,
            ["code_verifier"] = codeVerifier
        }), cancellationToken);

        if (!tokenResponse.IsSuccessStatusCode)
            return false;

        var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: cancellationToken);
        if (token?.AccessToken is null || token.RefreshToken is null)
            return false;

        _accessToken = token.AccessToken;
        _accessTokenExpiresUtc = DateTime.UtcNow.AddSeconds(token.ExpiresIn - 30);
        _settings.Current.SpotifyRefreshToken = token.RefreshToken;
        _settings.Save();
        return true;
    }

    public void Disconnect()
    {
        _settings.Current.SpotifyRefreshToken = null;
        _settings.Save();
        _accessToken = null;
        _accessTokenExpiresUtc = DateTime.MinValue;
    }

    /// <summary>
    /// Liefert ein gültiges Access-Token (erneuert es bei Bedarf über das gespeicherte
    /// Refresh-Token) oder null, wenn nicht verbunden oder die Erneuerung fehlschlägt.
    /// </summary>
    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpiresUtc)
            return _accessToken;

        await _tokenRefreshLock.WaitAsync(cancellationToken);
        try
        {
            // Doppelt prüfen: während wir auf die Sperre gewartet haben, könnte ein anderer
            // gleichzeitiger Aufruf (z. B. ein überlappender Spotify-Poll) das Token bereits
            // erneuert haben - dann reicht der bereits aufgefrischte Wert, kein zweiter Refresh nötig.
            if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpiresUtc)
                return _accessToken;

            var clientId = _settings.Current.SpotifyClientId;
            var refreshToken = _settings.Current.SpotifyRefreshToken;
            if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(refreshToken))
                return null;

            var response = await _http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = clientId
            }), cancellationToken);

            if (!response.IsSuccessStatusCode)
                return null;

            var token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: cancellationToken);
            if (token?.AccessToken is null)
                return null;

            _accessToken = token.AccessToken;
            _accessTokenExpiresUtc = DateTime.UtcNow.AddSeconds(token.ExpiresIn - 30);

            // Spotify rotiert das Refresh-Token bei PKCE gelegentlich - falls ein neues zurückkommt,
            // das gespeicherte aktualisieren, sonst würde die nächste Erneuerung fehlschlagen.
            if (!string.IsNullOrEmpty(token.RefreshToken) && token.RefreshToken != refreshToken)
            {
                _settings.Current.SpotifyRefreshToken = token.RefreshToken;
                _settings.Save();
            }

            return _accessToken;
        }
        finally
        {
            _tokenRefreshLock.Release();
        }
    }

    // internal statt private: direkt aus TimeTracker.Tests testbar (siehe SpotifyAuthServiceTests) -
    // das ist sicherheitsrelevanter Code (RFC 7636 PKCE), sollte nicht ungeprüft bleiben.
    internal static string GenerateCodeVerifier()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Base64UrlEncode(bytes);
    }

    internal static string ToCodeChallenge(string codeVerifier)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        return Base64UrlEncode(hash);
    }

    internal static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}
