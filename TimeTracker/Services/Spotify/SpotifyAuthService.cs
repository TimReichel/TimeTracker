using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace TimeTracker.Services.Spotify;

/// <summary>
/// Handles the Spotify login via the OAuth 2.0 authorization code flow with PKCE (no
/// client secret needed or stored - fitting for a desktop app that could never keep a secret
/// secret). Requires your own, freely registered app at
/// developer.spotify.com/dashboard with exactly <see cref="RedirectUri"/> as redirect URI and
/// the client ID in the settings (<see cref="AppSettings.SpotifyClientId"/>).
///
/// The requested scope is deliberately minimal: only "read the currently playing song" - no
/// playback control, no playlists, no write access.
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

    // Protects the refresh section in GetAccessTokenAsync: with PKCE Spotify occasionally rotates the
    // refresh token, i.e. two simultaneous refresh requests with the same (then outdated)
    // token would make the second fail with invalid_grant and could overwrite the stored
    // token non-deterministically. SemaphoreSlim instead of lock because the protected
    // section awaits.
    private readonly SemaphoreSlim _tokenRefreshLock = new(1, 1);
    private bool _isConnecting;

    private string? _accessToken;
    private DateTime _accessTokenExpiresUtc = DateTime.MinValue;

    public bool IsConnecting => _isConnecting;

    public bool IsConnected => !string.IsNullOrEmpty(_settings.Current.SpotifyRefreshToken);

    public SpotifyAuthService(SettingsService settings)
    {
        _settings = settings;
    }

    /// <summary>
    /// Starts the login: opens the Spotify authorization dialog in the default browser and waits
    /// locally for the redirect with the authorization code. Throws if no client ID is set.
    /// </summary>
    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        // Protects against a second click on "Connect Spotify …" while the first login
        // is still running - otherwise a second HttpListener would try to register the same, already
        // used local port and fail with a cryptic exception.
        if (_isConnecting)
            throw new InvalidOperationException("A Spotify login attempt is already running.");

        var clientId = _settings.Current.SpotifyClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("No Spotify client ID set in the settings.");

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
            // Two minutes for the user to complete the login in the browser.
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            var contextTask = listener.GetContextAsync();
            var completed = await Task.WhenAny(contextTask, Task.Delay(Timeout.Infinite, linkedCts.Token));
            if (completed != contextTask)
                throw new TimeoutException("Spotify login cancelled (timeout or aborted).");

            var context = await contextTask;
            var query = context.Request.QueryString;
            var returnedState = query["state"];
            var error = query["error"];

            string responseHtml;
            if (error is not null)
            {
                responseHtml = "<html><body style='font-family:sans-serif'>Spotify login declined. You can close this window.</body></html>";
            }
            else if (returnedState != state)
            {
                responseHtml = "<html><body style='font-family:sans-serif'>Security check failed (state mismatch). Please try again.</body></html>";
            }
            else
            {
                responseHtml = "<html><body style='font-family:sans-serif'>✅ Spotify connected! You can close this window.</body></html>";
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
        _settings.Update(s => s.SpotifyRefreshToken = token.RefreshToken);
        return true;
    }

    public void Disconnect()
    {
        _accessToken = null;
        _accessTokenExpiresUtc = DateTime.MinValue;
        _settings.Update(s => s.SpotifyRefreshToken = null);
    }

    /// <summary>
    /// Returns a valid access token (renews it via the stored refresh token if
    /// needed) or null if not connected or the renewal fails.
    /// </summary>
    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        if (_accessToken is not null && DateTime.UtcNow < _accessTokenExpiresUtc)
            return _accessToken;

        await _tokenRefreshLock.WaitAsync(cancellationToken);
        try
        {
            // Double-check: while we waited for the lock, another
            // simultaneous call (e.g. an overlapping Spotify poll) may already have renewed the
            // token - then the refreshed value is enough, no second refresh needed.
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

            // With PKCE Spotify occasionally rotates the refresh token - if a new one comes back,
            // update the stored one, otherwise the next renewal would fail.
            if (!string.IsNullOrEmpty(token.RefreshToken) && token.RefreshToken != refreshToken)
            {
                _settings.Update(s => s.SpotifyRefreshToken = token.RefreshToken);
            }

            return _accessToken;
        }
        finally
        {
            _tokenRefreshLock.Release();
        }
    }

    // internal instead of private: testable directly from TimeTracker.Tests (see SpotifyAuthServiceTests) -
    // this is security-relevant code (RFC 7636 PKCE) and should not stay untested.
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
