using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TimeTracker.Dashboard;

/// <summary>
/// Lean, self-hosted HTTP server (plain <see cref="HttpListener"/>, no ASP.NET Core)
/// for the browser dashboard. Listens only on localhost and only while TimeTracker is running.
///
/// The static files (HTML/CSS/JS, embedded from Dashboard/wwwroot) contain no data
/// and are freely accessible. The data under /api/ requires a token generated randomly on every
/// program start - localhost is reachable by every local process, not just your own browser.
/// </summary>
public sealed class DashboardServer : IDisposable
{
    public const int DefaultPort = 51234;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".ico"] = "image/x-icon",
        [".woff2"] = "font/woff2",
    };

    private readonly DashboardApi _api;
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private readonly int _port;
    private HttpListener? _listener;

    /// <param name="port">Only different for tests/previews so they can run in parallel to the running app.</param>
    public DashboardServer(DashboardApi api, int port = DefaultPort)
    {
        _api = api;
        _port = port;
    }

    public int Port => _port;

    private string ListenPrefix => $"http://localhost:{_port}/";

    /// <summary>URL incl. access token to open in the browser.</summary>
    public string Url => $"{ListenPrefix}?token={_token}";

    /// <summary>URL of another dashboard page (e.g. the review) incl. access token.</summary>
    public string UrlFor(string page) => $"{ListenPrefix}{page}?token={_token}";

    public bool IsRunning => _listener?.IsListening == true;

    public void Start()
    {
        if (IsRunning)
            return;

        _listener = new HttpListener();
        _listener.Prefixes.Add(ListenPrefix);
        _listener.Start();
        _ = ListenLoopAsync(_listener);
    }

    public void Stop()
    {
        _listener?.Close();
        _listener = null;
    }

    public void Dispose() => Stop();

    private async Task ListenLoopAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch when (!listener.IsListening)
            {
                break; // stopped normally
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => Handle(context));
        }
    }

    private void Handle(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Referrer-Policy"] = "no-referrer";

            // Protection against DNS rebinding: only requests really addressed to localhost.
            var host = context.Request.Url?.Host;
            if (host is not ("localhost" or "127.0.0.1"))
            {
                response.StatusCode = 403;
                return;
            }

            var path = context.Request.Url?.AbsolutePath ?? "/";
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                HandleApi(context, path);
                return;
            }

            ServeStatic(response, path == "/" ? "index.html" : path.TrimStart('/'));
        }
        catch
        {
            try { response.StatusCode = 500; } catch { /* connection may already be closed */ }
        }
        finally
        {
            try { response.Close(); } catch { /* already closed */ }
        }
    }

    private void HandleApi(HttpListenerContext context, string path)
    {
        var request = context.Request;
        var token = request.Headers["X-TimeTracker-Token"] ?? request.QueryString["token"];
        if (token is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token), Encoding.ASCII.GetBytes(_token)))
        {
            WriteJson(context.Response, new { error = "Missing or wrong token – please open the dashboard from the tray menu." }, 403);
            return;
        }

        object? data = path switch
        {
            "/api/dashboard" => _api.BuildSnapshot(),
            "/api/now-playing" => _api.BuildNowPlaying(),
            "/api/spotify-week" => _api.BuildSpotifyWeek(request.QueryString["offset"]),
            "/api/range" => _api.BuildRange(request.QueryString["from"], request.QueryString["to"]),
            "/api/review" => _api.BuildReview(request.QueryString["period"], request.QueryString["offset"]),
            _ => null,
        };

        if (data is null)
            WriteJson(context.Response, new { error = "Unknown endpoint." }, 404);
        else
            WriteJson(context.Response, data);
    }

    private static void ServeStatic(HttpListenerResponse response, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        using var stream = fileName.Contains("..") || !ContentTypes.TryGetValue(extension, out _)
            ? null
            : Assembly.GetExecutingAssembly().GetManifestResourceStream("wwwroot/" + fileName);

        if (stream is null)
        {
            response.StatusCode = 404;
            return;
        }

        response.ContentType = ContentTypes[extension];
        response.Headers["Cache-Control"] = "no-cache";
        response.Headers["Content-Security-Policy"] =
            "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'";
        response.ContentLength64 = stream.Length;
        stream.CopyTo(response.OutputStream);
    }

    private static void WriteJson(HttpListenerResponse response, object data, int status = 200)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions);
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers["Cache-Control"] = "no-store";
        response.ContentLength64 = bytes.Length;
        response.OutputStream.Write(bytes);
    }
}
