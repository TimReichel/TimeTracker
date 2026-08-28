using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TimeTracker.Services;

/// <summary>
/// Ein schlanker, selbst gehosteter HTTP-Server (kein ASP.NET Core nötig - reines
/// <see cref="HttpListener"/>), der die Tracking-Daten als kleines Browser-Dashboard
/// bereitstellt. Läuft nur lokal (localhost) und nur, solange TimeTracker läuft.
///
/// Da <c>HttpListener</c> auf localhost von jedem anderen lokal laufenden Prozess/Nutzer auf dem
/// PC erreichbar ist (nicht nur vom eigenen Browser), verlangt jede Anfrage ein pro Programmstart
/// zufällig generiertes Token als Query-Parameter - eine einfache, aber wirksame Hürde gegen
/// zufälliges Mitlesen durch andere lokale Software.
/// </summary>
public sealed class DashboardServer
{
    private const int Port = 51234;

    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly SpotifyTrackingService? _spotifyTracking;
    private readonly string _accessToken = GenerateToken();
    private HttpListener? _listener;

    private static string ListenPrefix => $"http://localhost:{Port}/";

    /// <summary>URL inkl. Zugriffstoken - zum Öffnen im Browser (siehe Klassendoku).</summary>
    public string Url => $"{ListenPrefix}?token={_accessToken}";

    public bool IsRunning => _listener?.IsListening == true;

    public DashboardServer(UsageDatabase database, SettingsService settings, SpotifyTrackingService? spotifyTracking = null)
    {
        _database = database;
        _settings = settings;
        _spotifyTracking = spotifyTracking;
    }

    private static string GenerateToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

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
        _listener?.Stop();
        _listener?.Close();
        _listener = null;
    }

    private async Task ListenLoopAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception) when (!listener.IsListening)
            {
                break; // Listener wurde regulär gestoppt.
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
        try
        {
            var requestToken = context.Request.QueryString["token"];
            if (requestToken != _accessToken)
            {
                context.Response.StatusCode = 403;
                WriteHtml(context, "<h1>403 - Zugriff verweigert</h1><p>Fehlendes oder falsches Token. Dashboard bitte über das TimeTracker-Tray-Menü öffnen.</p>");
                return;
            }

            var path = context.Request.Url?.AbsolutePath ?? "/";
            switch (path)
            {
                case "/api/today":
                    WriteJson(context, BuildCategoryBreakdown(Today(), Today()));
                    break;
                case "/api/week":
                    WriteJson(context, BuildCategoryBreakdown(Today().AddDays(-6), Today()));
                    break;
                case "/api/today-apps":
                    WriteJson(context, BuildAppBreakdown(Today()));
                    break;
                case "/api/trend":
                    WriteJson(context, BuildTrend());
                    break;
                case "/api/activity":
                    WriteJson(context, BuildActivity());
                    break;
                case "/api/heatmap":
                    WriteJson(context, BuildHeatmap());
                    break;
                case "/api/streak":
                    WriteJson(context, BuildStreak());
                    break;
                case "/api/spotify-tracks":
                    WriteJson(context, BuildSpotifyTracks());
                    break;
                case "/api/spotify-artists":
                    WriteJson(context, BuildSpotifyArtists());
                    break;
                case "/api/spotify-summary":
                    WriteJson(context, BuildSpotifySummary());
                    break;
                case "/api/spotify-alltime":
                    WriteJson(context, BuildSpotifyAllTime());
                    break;
                case "/api/now-playing":
                    WriteJson(context, BuildNowPlaying());
                    break;
                case "/api/week-comparison":
                    WriteJson(context, BuildWeekComparison());
                    break;
                case "/api/range":
                    WriteJson(context, BuildCustomRange(context.Request.QueryString["from"], context.Request.QueryString["to"]));
                    break;
                case "/api/achievements":
                    WriteJson(context, BuildAchievements());
                    break;
                default:
                    WriteHtml(context, DashboardHtml);
                    break;
            }
        }
        catch
        {
            try { context.Response.StatusCode = 500; } catch { /* Verbindung evtl. schon zu */ }
        }
        finally
        {
            context.Response.OutputStream.Close();
        }
    }

    private static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    private List<object> BuildCategoryBreakdown(DateOnly from, DateOnly to)
    {
        var usage = _database.GetUsageForRange(from, to);
        var titles = _database.GetAllTitlesForRange(from, to);
        var aggregated = CategoryAggregator.Aggregate(
            usage, titles, _settings.Current.CategoryOverrides, _settings.Current.TitleCategoryRules);

        return aggregated
            .Select(entry => new { name = entry.ProcessName, seconds = entry.Seconds })
            .Cast<object>()
            .ToList();
    }

    private List<object> BuildAppBreakdown(DateOnly date)
    {
        return _database.GetUsageForDate(date)
            .Select(entry => new { name = entry.ProcessName, seconds = entry.Seconds })
            .Cast<object>()
            .ToList();
    }

    private List<object> BuildSpotifyTracks()
    {
        var from = Today().AddDays(-6);
        return _database.GetSpotifyTracksForRange(from, Today())
            .Take(10)
            .Select(t => new { name = t.TrackName, artist = t.ArtistName, seconds = t.Seconds })
            .Cast<object>()
            .ToList();
    }

    private List<object> BuildSpotifyArtists()
    {
        var from = Today().AddDays(-6);
        return _database.GetSpotifyArtistsForRange(from, Today())
            .Take(10)
            .Select(a => new { name = a.ProcessName, seconds = a.Seconds })
            .Cast<object>()
            .ToList();
    }

    /// <summary>Über ALLE Songs im Zeitraum (nicht nur die Top 10 der Liste) - Anzahl unterschiedlicher
    /// Songs und Gesamt-Hörzeit für die kleine Kennzahl-Anzeige über der Songliste.</summary>
    private object BuildSpotifySummary()
    {
        var from = Today().AddDays(-6);
        var tracks = _database.GetSpotifyTracksForRange(from, Today());
        return new { trackCount = tracks.Count, totalSeconds = tracks.Sum(t => t.Seconds) };
    }

    /// <summary>Alltime-Spotify-Statistik: Gesamtkennzahlen plus Top-Songs/-Künstler über den
    /// kompletten Verlauf (nicht auf 7 Tage begrenzt wie <see cref="BuildSpotifyTracks"/>).</summary>
    private object BuildSpotifyAllTime()
    {
        var stats = _database.GetSpotifyAllTimeStats();
        var topTracks = _database.GetSpotifyTracksForRange(DateOnly.MinValue, Today())
            .Take(10)
            .Select(t => new { name = $"{t.TrackName} – {t.ArtistName}", seconds = t.Seconds })
            .Cast<object>()
            .ToList();
        var topArtists = _database.GetSpotifyArtistsForRange(DateOnly.MinValue, Today())
            .Take(10)
            .Select(a => new { name = a.ProcessName, seconds = a.Seconds })
            .Cast<object>()
            .ToList();

        // Ø Minuten pro Tag mit Hördaten - aussagekräftiger als "pro Kalendertag seit Beginn".
        var avgMinutesPerActiveDay = stats.DayCount > 0
            ? Math.Round(stats.TotalSeconds / 60.0 / stats.DayCount)
            : 0;

        return new
        {
            totalSeconds = stats.TotalSeconds,
            trackCount = stats.TrackCount,
            artistCount = stats.ArtistCount,
            dayCount = stats.DayCount,
            avgMinutesPerActiveDay,
            firstDate = stats.FirstDate?.ToString("yyyy-MM-dd"),
            lastDate = stats.LastDate?.ToString("yyyy-MM-dd"),
            topTracks,
            topArtists
        };
    }

    private object BuildActivity()
    {
        var today = Today();
        var todayTotals = _database.GetActivityForRange(today, today);
        var weekTotals = _database.GetActivityForRange(today.AddDays(-6), today);
        return new
        {
            today = new { clicks = todayTotals.Clicks, keystrokes = todayTotals.Keystrokes, distanceMeters = todayTotals.DistanceMeters },
            week = new { clicks = weekTotals.Clicks, keystrokes = weekTotals.Keystrokes, distanceMeters = weekTotals.DistanceMeters }
        };
    }

    private object BuildHeatmap()
    {
        const int days = 91; // ~13 Wochen, wie bei GitHubs Contribution-Graph
        var to = Today();
        var from = to.AddDays(-(days - 1));
        var totals = _database.GetDailyTotals(from, to).ToDictionary(t => t.Date);

        var result = new List<object>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            totals.TryGetValue(date, out var total);
            result.Add(new { date = date.ToString("yyyy-MM-dd"), activeSeconds = total?.ActiveSeconds ?? 0 });
        }

        return result;
    }

    // Streak-Berechnung ist eine kleine DB-Schleife (ein Query pro Tag) - nur einmal pro Tag neu
    // berechnen, nicht bei jedem 10s-Dashboard-Refresh. Task.Run bearbeitet jede Anfrage auf einem
    // eigenen Thread, und /api/streak sowie /api/achievements (das intern denselben Streak
    // mitbenutzt) können durch den 10s-Auto-Refresh im Dashboard gleichzeitig eintreffen - daher
    // per lock ein konsistentes Ergebnis für beide erzwingen, statt zwei getrennte Felder
    // (Ergebnis-Objekt + Tageszahl) unsynchronisiert auseinanderlaufen zu lassen.
    private readonly record struct StreakInfo(int Days, bool HasLimits);

    private readonly object _streakCacheLock = new();
    private DateOnly? _streakCachedForDate;
    private StreakInfo _streakCachedInfo;

    /// <summary>Nur die Tageszahl, für Stellen außerhalb der JSON-Antwort (z. B. Achievements).</summary>
    private int GetStreakDays() => ComputeStreak().Days;

    private object BuildStreak()
    {
        var info = ComputeStreak();
        return new { days = info.Days, hasLimits = info.HasLimits };
    }

    private StreakInfo ComputeStreak()
    {
        lock (_streakCacheLock)
        {
            var today = Today();
            if (_streakCachedForDate == today)
                return _streakCachedInfo;

            var limits = _settings.Current.CategoryLimitMinutes.Where(kv => kv.Value > 0).ToList();
            if (limits.Count == 0)
            {
                _streakCachedForDate = today;
                _streakCachedInfo = new StreakInfo(0, false);
                return _streakCachedInfo;
            }

            var streakDays = 0;
            var consecutiveEmptyDays = 0;
            // Heute zählt erst mit, wenn der Tag vorbei ist - hier bewusst ab gestern rückwärts prüfen,
            // sonst würde ein "noch nicht überschrittenes" Limit am frühen Morgen fälschlich mitzählen.
            for (var date = today.AddDays(-1); streakDays < 365; date = date.AddDays(-1))
            {
                var usage = _database.GetUsageForDate(date);
                if (usage.Count == 0)
                {
                    consecutiveEmptyDays++;
                    if (consecutiveEmptyDays >= 3)
                        break; // vermutlich vor Trackingbeginn - hier abbrechen statt weit in die Vergangenheit zu fragen
                    continue; // Tag ohne Daten zählt nicht als Verstoß, bricht die Serie aber auch nicht
                }
                consecutiveEmptyDays = 0;

                var secondsByCategory = usage
                    .GroupBy(e => CategoryMapper.GetCategory(e.ProcessName, _settings.Current.CategoryOverrides))
                    .ToDictionary(g => g.Key, g => g.Sum(e => e.Seconds));

                var anyExceeded = limits.Any(limit =>
                    secondsByCategory.TryGetValue(limit.Key, out var seconds) && seconds >= limit.Value * 60);
                if (anyExceeded)
                    break;

                streakDays++;
            }

            _streakCachedForDate = today;
            _streakCachedInfo = new StreakInfo(streakDays, true);
            return _streakCachedInfo;
        }
    }

    private object BuildNowPlaying()
    {
        var nowPlaying = _spotifyTracking?.NowPlaying;
        return new
        {
            isPlaying = nowPlaying is not null,
            track = nowPlaying?.Track ?? "",
            artist = nowPlaying?.Artist ?? ""
        };
    }

    private object BuildWeekComparison()
    {
        var today = Today();
        var thisWeek = _database.GetDailyTotals(today.AddDays(-6), today).Sum(d => d.ActiveSeconds);
        var lastWeek = _database.GetDailyTotals(today.AddDays(-13), today.AddDays(-7)).Sum(d => d.ActiveSeconds);
        return new { thisWeekActiveSeconds = thisWeek, lastWeekActiveSeconds = lastWeek };
    }

    /// <summary>Kategorien-Aufschlüsselung für einen frei wählbaren Zeitraum (Verlauf-Karte im Dashboard).</summary>
    private object BuildCustomRange(string? fromText, string? toText)
    {
        if (!DateOnly.TryParse(fromText, out var from) || !DateOnly.TryParse(toText, out var to) || from > to)
            return new { error = "Ungültiger Zeitraum." };

        // Begrenzen, damit niemand versehentlich (oder absichtlich über die URL) eine
        // riesige Abfrage über Jahre auslöst.
        if (to.DayNumber - from.DayNumber > 366)
            return new { error = "Zeitraum zu groß (max. 366 Tage)." };

        return new { entries = BuildCategoryBreakdown(from, to) };
    }

    // Wie beim Streak: pro Tag cachen statt bei jedem 10s-Refresh neu über die komplette Historie
    // (ab DateOnly.MinValue) zu aggregieren - sonst wird die Abfrage mit wachsender Datenbank
    // immer teurer, obwohl sich das Ergebnis innerhalb eines Tages nicht ändert.
    private readonly object _achievementsCacheLock = new();
    private DateOnly? _achievementsCachedForDate;
    private List<object>? _achievementsCachedResult;

    /// <summary>
    /// Ein paar simple, aus den vorhandenen Daten abgeleitete Abzeichen - reiner Motivations-
    /// Schnickschnack, keine eigene Datenhaltung nötig.
    /// </summary>
    private List<object> BuildAchievements()
    {
        lock (_achievementsCacheLock)
        {
            var today = Today();
            if (_achievementsCachedForDate == today && _achievementsCachedResult is not null)
                return _achievementsCachedResult;

            var allTimeActiveSeconds = _database.GetDailyTotals(DateOnly.MinValue, today).Sum(d => d.ActiveSeconds);
            var spotifyTrackCount = _database.GetSpotifyTracksForRange(DateOnly.MinValue, today).Count;
            var streakDays = GetStreakDays();

            var achievements = new List<object>
            {
                new { icon = "⏱", label = "10 Std. aktiv", unlocked = allTimeActiveSeconds >= 10 * 3600 },
                new { icon = "🏆", label = "100 Std. aktiv", unlocked = allTimeActiveSeconds >= 100 * 3600 },
                new { icon = "🔥", label = "7-Tage-Streak", unlocked = streakDays >= 7 },
                new { icon = "🎵", label = "50 Songs getrackt", unlocked = spotifyTrackCount >= 50 },
            };

            _achievementsCachedForDate = today;
            _achievementsCachedResult = achievements;
            return achievements;
        }
    }

    private static readonly string[] DayLabels = { "So", "Mo", "Di", "Mi", "Do", "Fr", "Sa" };

    private List<object> BuildTrend()
    {
        var to = Today();
        var from = to.AddDays(-6);
        var totals = _database.GetDailyTotals(from, to).ToDictionary(t => t.Date);

        var result = new List<object>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            totals.TryGetValue(date, out var total);
            result.Add(new
            {
                date = date.ToString("yyyy-MM-dd"),
                label = DayLabels[(int)date.ToDateTime(TimeOnly.MinValue).DayOfWeek],
                activeSeconds = total?.ActiveSeconds ?? 0,
                idleSeconds = total?.IdleSeconds ?? 0
            });
        }

        return result;
    }

    private static void WriteJson(HttpListenerContext context, object data)
    {
        var json = JsonSerializer.Serialize(data);
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        context.Response.OutputStream.Write(bytes, 0, bytes.Length);
    }

    private static void WriteHtml(HttpListenerContext context, string html)
    {
        var bytes = Encoding.UTF8.GetBytes(html);
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;
        context.Response.OutputStream.Write(bytes, 0, bytes.Length);
    }

    // Farben, Marken-Maße (abgerundete Balkenenden, 2px-Abstände, sequenzielle Rampe fürs
    // Heatmap) und Interaktionsregeln (Tooltip statt reinem Browser-Title, Legende ab 2 Serien)
    // folgen dem intern validierten Dataviz-Palette-Standard. Kategorie-Reihenfolge entspricht
    // CategoryMapper.FixedCategories; "Inaktiv" bekommt bewusst Grau statt einer Kategorie-Farbe
    // (wie schon im Trend-Chart), damit es nicht wie eine "echte" Kategorie aussieht.
    private const string DashboardHtml = """
        <!doctype html>
        <html lang="de">
        <head>
        <meta charset="utf-8" />
        <meta name="viewport" content="width=device-width, initial-scale=1" />
        <title>TimeTracker Dashboard</title>
        <style>
            @import url('https://fonts.googleapis.com/css2?family=Press+Start+2P&family=VT323&display=swap');

            :root {
                color-scheme: dark;
                /* Synthwave/CRT-Retro-Theme - bewusst fest dunkel (kein Light-Mode-Zweig),
                   das Theme selbst IST die Design-Entscheidung. */
                --void:            #0a0316;
                --page:            #150a2e;
                --page-2:          #1d0f3d;
                --surface:         #180c33;
                --text-primary:    #f5f0ff;
                --text-secondary:  #c2aef0;
                --text-muted:      #7a6bab;
                --gridline:        #2c1a57;
                --border:          rgba(0, 255, 242, 0.28);
                --border-hot:      rgba(255, 47, 176, 0.45);
                --success:         #39ff14;
                --shadow:          0 0 0 1px rgba(0,255,242,.06), 0 8px 28px rgba(0,0,0,.5);
                --glow-cyan:       0 0 6px rgba(0,255,242,.85), 0 0 18px rgba(0,255,242,.35);
                --glow-pink:       0 0 6px rgba(255,47,176,.85), 0 0 18px rgba(255,47,176,.35);

                /* Kategorien, feste Reihenfolge (nie zyklisch neu zugewiesen) */
                --series-1: #00fff2; /* Entwicklung - cyan */
                --series-2: #ff2fb0; /* Browser - magenta */
                --series-3: #b967ff; /* Kommunikation - violett */
                --series-4: #ffd23f; /* Büro - amber */
                --series-5: #4d7dff; /* System - blau */
                --series-6: #ff6b35; /* Unterhaltung - orange */
                --series-7: #ff4d6d; /* Sonstiges - koralle */

                /* Sequenzielle Rampe (ein Farbton, hell -> dunkel) fürs Heatmap */
                --seq-1: rgba(0, 255, 242, 0.14);
                --seq-2: rgba(0, 255, 242, 0.32);
                --seq-3: rgba(0, 255, 242, 0.52);
                --seq-4: rgba(0, 255, 242, 0.76);
                --seq-5: #00fff2;
            }

            /* Alternatives, neutrales Theme (Umschalter oben rechts) - dieselben Rollen-Variablen,
               nur andere Werte, plus ein paar gezielte Abschaltungen für die retro-spezifische
               Deko (Scanlines, Horizont-Grid, Pixel-Font, Glow), die in einem ruhigen Theme
               fehl am Platz wären. */
            :root[data-theme="classic"] {
                --void:            #f4f4f2;
                --page:            #f9f9f7;
                --page-2:          #ffffff;
                --surface:         #ffffff;
                --text-primary:    #0b0b0b;
                --text-secondary:  #52514e;
                --text-muted:      #898781;
                --gridline:        #e1e0d9;
                --border:          rgba(11,11,11,0.10);
                --border-hot:      rgba(11,11,11,0.18);
                --success:         #0ca30c;
                --shadow:          0 1px 2px rgba(20,20,16,0.04), 0 1px 8px rgba(20,20,16,0.05);
                --glow-cyan:       none;
                --glow-pink:       none;

                --series-1: #2a78d6;
                --series-2: #eb6834;
                --series-3: #1baf7a;
                --series-4: #eda100;
                --series-5: #e87ba4;
                --series-6: #008300;
                --series-7: #4a3aa7;

                --seq-1: #cde2fb;
                --seq-2: #9ec5f4;
                --seq-3: #5598e7;
                --seq-4: #2a78d6;
                --seq-5: #184f95;
            }
            :root[data-theme="classic"] body { background: var(--page); font-family: system-ui, -apple-system, "Segoe UI", sans-serif; }
            :root[data-theme="classic"] body::before,
            :root[data-theme="classic"] .horizon { display: none; }
            :root[data-theme="classic"] h1,
            :root[data-theme="classic"] .section-title { font-family: system-ui, -apple-system, "Segoe UI", sans-serif; letter-spacing: normal; }
            :root[data-theme="classic"] .section-title::before { content: ""; }
            :root[data-theme="classic"] .subtitle::before,
            :root[data-theme="classic"] .subtitle::after { content: ""; }
            :root[data-theme="classic"] .streak-badge,
            :root[data-theme="classic"] .bar-fill,
            :root[data-theme="classic"] .legend-key,
            :root[data-theme="classic"] .trend-bars .seg-active { box-shadow: none; animation: none; }
            :root[data-theme="classic"] .donut,
            :root[data-theme="classic"] #tooltip { filter: none; box-shadow: var(--shadow); }
            :root[data-theme="classic"] #tooltip { font-family: system-ui, -apple-system, "Segoe UI", sans-serif; background: var(--text-primary); color: var(--surface); }
            :root[data-theme="classic"] #tooltip .tt-value { color: var(--surface); }
            :root[data-theme="classic"] .stat-tile .value,
            :root[data-theme="classic"] .donut-center .value { font-family: system-ui, -apple-system, "Segoe UI", sans-serif; }

            @media print {
                .horizon, #tooltip, #theme-toggle, #export-btn, body::before { display: none !important; }
                body { background: #fff; color: #000; padding: 10px; }
                .card, .stat-tile { box-shadow: none; border: 1px solid #ccc; break-inside: avoid; }
            }

            * { box-sizing: border-box; }
            html, body { overflow-x: hidden; }
            body {
                font-family: 'VT323', ui-monospace, "Segoe UI", monospace;
                font-size: 20px;
                margin: 0;
                padding: 22px 30px 38px;
                background:
                    radial-gradient(ellipse 900px 500px at 50% -8%, rgba(255,47,176,.20), transparent 60%),
                    radial-gradient(ellipse 700px 400px at 90% 10%, rgba(0,255,242,.10), transparent 60%),
                    linear-gradient(180deg, var(--void) 0%, var(--page) 45%, var(--page) 100%);
                color: var(--text-primary);
                position: relative;
            }

            /* CRT-Scanlines, dezent über der ganzen Seite */
            body::before {
                content: ""; position: fixed; inset: 0; pointer-events: none; z-index: 200;
                background: repeating-linear-gradient(to bottom, rgba(255,255,255,.035) 0px, rgba(255,255,255,.035) 1px, transparent 1px, transparent 3px);
                mix-blend-mode: overlay;
            }
            /* Retro-Horizont-Grid am unteren Bildschirmrand (fixiert, hinter dem Inhalt) */
            .horizon {
                position: fixed; left: 0; right: 0; bottom: 0; height: 260px; z-index: 0; pointer-events: none;
                background:
                    linear-gradient(0deg, rgba(255,47,176,.16) 0%, transparent 65%),
                    repeating-linear-gradient(90deg, rgba(0,255,242,.16) 0 2px, transparent 2px 46px),
                    repeating-linear-gradient(0deg, rgba(0,255,242,.10) 0 1px, transparent 1px 26px);
                -webkit-mask-image: linear-gradient(to top, black, transparent);
                        mask-image: linear-gradient(to top, black, transparent);
                transform: perspective(280px) rotateX(62deg);
                transform-origin: bottom;
            }

            h1, h2 { font-weight: 400; }

            .header { position: relative; z-index: 1; display: flex; align-items: flex-start; justify-content: space-between; margin-bottom: 10px; flex-wrap: wrap; gap: 8px; }
            .header-right { display: flex; flex-direction: column; align-items: flex-end; gap: 6px; }
            .header-buttons { display: flex; gap: 8px; }
            .header-btn {
                font-family: 'VT323', monospace; font-size: 15px; color: var(--text-secondary);
                background: var(--void); border: 1px solid var(--border); border-radius: 6px;
                padding: 4px 10px; cursor: pointer;
            }
            .header-btn:hover { color: var(--text-primary); border-color: var(--series-1); }
            h1 {
                font-family: 'Press Start 2P', monospace; font-size: 24px; margin: 0; letter-spacing: 1px;
                color: var(--text-primary); text-shadow: var(--glow-cyan);
            }
            h1 .accent { color: var(--series-2); text-shadow: var(--glow-pink); }
            .subtitle { color: var(--series-1); font-size: 19px; text-shadow: 0 0 6px rgba(0,255,242,.5); }
            .subtitle::before { content: "> "; opacity: .8; }
            .subtitle::after { content: "▌"; margin-left: 3px; animation: blink 1.1s steps(1) infinite; }
            @keyframes blink { 50% { opacity: 0; } }

            .now-playing { font-size: 15px; color: var(--text-secondary); display: none; align-items: center; gap: 6px; }
            .now-playing.visible { display: flex; }
            .now-playing .note { animation: notebounce 1.2s ease-in-out infinite; }
            @keyframes notebounce { 0%, 100% { transform: translateY(0); } 50% { transform: translateY(-2px); } }

            .achievements-row { position: relative; z-index: 1; display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 16px; }
            .achievement {
                display: flex; align-items: center; gap: 6px; font-size: 14px;
                border: 1px solid var(--border); border-radius: 999px; padding: 4px 12px;
                background: var(--void); color: var(--text-muted);
            }
            .achievement.unlocked { color: var(--text-primary); border-color: var(--border-hot); box-shadow: 0 0 8px rgba(255,47,176,.2); }
            .achievement .icon { filter: grayscale(1); opacity: .5; }
            .achievement.unlocked .icon { filter: none; opacity: 1; }

            .range-form { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; margin-bottom: 12px; }
            .range-form input[type="date"] {
                font-family: 'VT323', monospace; font-size: 15px; color: var(--text-primary);
                background: var(--void); border: 1px solid var(--gridline); border-radius: 5px; padding: 4px 8px;
                color-scheme: dark;
            }
            :root[data-theme="classic"] .range-form input[type="date"] { color-scheme: light; }

            .stat-row { position: relative; z-index: 1; display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 10px; }
            .stat-tile {
                background: linear-gradient(160deg, var(--surface), var(--page-2));
                border: 1px solid var(--border); border-radius: 6px; padding: 10px 14px; box-shadow: var(--shadow);
                position: relative; overflow: hidden;
            }
            .stat-tile::before {
                content: ""; position: absolute; inset: 0 0 auto 0; height: 2px;
                background: linear-gradient(90deg, var(--series-1), var(--series-2));
            }
            .stat-tile .value { font-family: 'VT323', monospace; font-size: 34px; line-height: 1; color: var(--text-primary); text-shadow: 0 0 10px rgba(0,255,242,.3); }
            .stat-tile .label { font-size: 15px; color: var(--text-secondary); margin-top: 4px; text-transform: uppercase; letter-spacing: .03em; }

            /* Hero-Kachel: die eine Zahl, um die sich der Status dreht, deutlich größer als der Rest. */
            .stat-tile.hero { grid-column: span 2; padding: 14px 20px; border-color: var(--border-hot); }
            .stat-tile.hero::before { background: linear-gradient(90deg, var(--series-2), var(--series-1)); height: 3px; }
            .stat-tile.hero .value { font-size: 50px; text-shadow: var(--glow-cyan); }
            .stat-tile.hero .label { font-size: 16px; }
            @media (max-width: 560px) { .stat-tile.hero { grid-column: span 1; } }

            .section-title {
                position: relative; z-index: 1;
                font-family: 'Press Start 2P', monospace; font-size: 12px; color: var(--series-2);
                text-transform: uppercase; letter-spacing: .08em; margin: 20px 0 10px;
                text-shadow: var(--glow-pink);
            }
            .section-title::before { content: "// "; color: var(--text-muted); text-shadow: none; }
            .section-title:first-of-type { margin-top: 0; }

            /* Karten müssen nicht die halbe Breite beanspruchen - Balkenlisten passen sich per
               flex an jede Breite an, also dichter packen: 3 Spalten auf breiten Screens. */
            .grid { position: relative; z-index: 1; display: grid; grid-template-columns: repeat(3, 1fr); gap: 14px; }
            @media (max-width: 1180px) { .grid { grid-template-columns: repeat(2, 1fr); } }
            @media (max-width: 640px) { .grid { grid-template-columns: 1fr; } }

            .card {
                position: relative; z-index: 1;
                background: linear-gradient(160deg, var(--surface), var(--page-2));
                border: 1px solid var(--border); border-radius: 8px; padding: 16px 20px; box-shadow: var(--shadow);
            }
            .full + .full { margin-top: 12px; } /* nur bei gestapelten Full-Width-Karten - Grid-Kacheln nutzen den Grid-Gap */
            .card h2 { font-size: 21px; margin: 0 0 4px 0; color: var(--series-1); text-shadow: 0 0 8px rgba(0,255,242,.35); font-weight: 400; }
            .card .card-note { font-size: 15px; color: var(--text-muted); margin: 0 0 10px 0; }
            .card .card-head-row { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; flex-wrap: wrap; margin-bottom: 10px; }
            .card .card-head-row h2 { margin: 0; }
            .full { grid-column: 1 / -1; }
            .card h3 { font-size: 16px; margin: 0 0 8px 0; color: var(--text-secondary); font-weight: 400; text-transform: uppercase; letter-spacing: .04em; }
            .subgrid { display: grid; grid-template-columns: 1fr 1fr; gap: 14px 28px; margin-top: 16px; }
            @media (max-width: 640px) { .subgrid { grid-template-columns: 1fr; } }

            /* "Balken" bewusst schlank gehalten (Höhe), auch wenn drumherum alles größer wurde -
               ein dicker Track wirkt schnell klobig. */
            .bar-row { display: flex; align-items: center; padding: 4px 0; font-size: 18px; cursor: default; border-radius: 4px; }
            .bar-row:focus-visible { outline: 2px solid var(--series-1); outline-offset: 2px; }
            .bar-label { width: 155px; flex-shrink: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; color: var(--text-primary); }
            .bar-track { flex: 1; background: var(--void); border: 1px solid var(--gridline); border-radius: 3px; height: 8px; margin: 0 10px; overflow: hidden; }
            .bar-fill { height: 100%; border-radius: 2px; box-shadow: 0 0 8px currentcolor; }
            .bar-duration { width: 115px; text-align: right; color: var(--text-secondary); flex-shrink: 0; font-variant-numeric: tabular-nums; white-space: nowrap; }
            .empty { color: var(--text-muted); font-size: 17px; font-style: italic; padding: 4px 0; }

            .legend { display: flex; flex-wrap: wrap; gap: 5px 16px; margin-top: 10px; padding-top: 8px; border-top: 1px dashed var(--gridline); }
            .legend-item { display: flex; align-items: center; gap: 6px; font-size: 16px; color: var(--text-secondary); }
            .legend-key { width: 10px; height: 10px; border-radius: 2px; flex-shrink: 0; box-shadow: 0 0 6px currentcolor; }
            .legend-key.dot { border-radius: 50%; }

            .donut-wrap { display: flex; align-items: center; gap: 24px; flex-wrap: wrap; }
            .donut { width: 190px; height: 190px; border-radius: 50%; flex-shrink: 0; position: relative; filter: drop-shadow(0 0 16px rgba(0,255,242,.25)); }
            .donut::after { content: ""; position: absolute; inset: 28px; border-radius: 50%; background: var(--surface); box-shadow: inset 0 0 12px rgba(0,0,0,.5); }
            .donut-center { position: absolute; inset: 0; display: flex; align-items: center; justify-content: center; flex-direction: column; z-index: 1; }
            .donut-center .value { font-family: 'VT323', monospace; font-size: 32px; text-shadow: 0 0 8px rgba(0,255,242,.4); }
            .donut-center .label { font-size: 14px; color: var(--text-muted); text-transform: uppercase; }
            .donut-legend { flex: 1; min-width: 170px; display: flex; flex-direction: column; gap: 6px; }
            .donut-legend-row { display: flex; align-items: center; font-size: 17px; padding: 1px 4px; border-radius: 4px; cursor: default; }
            .donut-legend-row:focus-visible { outline: 2px solid var(--series-1); outline-offset: 1px; }
            .donut-legend-row .name { color: var(--text-primary); }
            .donut-legend-row .pct { margin-left: auto; color: var(--text-secondary); font-variant-numeric: tabular-nums; }

            /* Trend-Balken bewusst nicht höher gemacht (siehe .bar-track) - der Chart soll trotz
               größerer Schrift drumherum schlank bleiben. */
            .trend { display: flex; align-items: flex-end; gap: 10px; height: 100px; margin-top: 2px; }
            .trend-col { flex: 1; display: flex; flex-direction: column; align-items: center; height: 100%; }
            /* Kein max-width mehr - der Balken füllt seine Spalte, statt schmal mit viel Luft
               drumherum in der Karte zu stehen (die Spaltenbreite kommt allein vom Gap oben). */
            .trend-bars { flex: 1; width: 100%; display: flex; flex-direction: column-reverse; justify-content: flex-start; background: var(--void); border: 1px solid var(--gridline); border-radius: 4px 4px 0 0; overflow: hidden; }
            .trend-bars .seg-idle { background: var(--text-muted); opacity: .35; width: 100%; }
            .trend-bars .seg-active { background: var(--series-1); box-shadow: 0 0 10px rgba(0,255,242,.6); width: 100%; border-radius: 3px 3px 0 0; }
            .trend-bars .seg-gap { height: 2px; width: 100%; background: var(--page); }
            .trend-day { font-size: 16px; color: var(--text-muted); margin-top: 4px; }
            .trend-day.today { color: var(--series-2); text-shadow: var(--glow-pink); }

            /* Zellengröße UND Zwischenraum werden per JS an die Kartenbreite angepasst
               (renderHeatmap) - erst die Zellen bis zu einer Obergrenze wachsen lassen, danach
               den restlichen Platz auf den Gap verteilen. So füllt das Grid die Karte, ohne
               dass einzelne Zellen absurd groß (und die Karte dadurch zu hoch) werden. */
            .heatmap-wrap { overflow-x: auto; padding-bottom: 2px; }
            .heatmap { display: flex; }
            .heatmap-week { display: flex; flex-direction: column; }
            .heatmap-cell { border-radius: 3px; background: var(--void); border: 1px solid var(--gridline); flex-shrink: 0; }
            .heatmap-cell[data-has-data] { cursor: default; border-color: transparent; }
            .heatmap-legend { display: flex; align-items: center; gap: 5px; margin-top: 6px; font-size: 15px; color: var(--text-muted); }
            .heatmap-legend .heatmap-cell { width: 11px; height: 11px; }

            .streak-badge {
                display: inline-flex; align-items: center; gap: 6px; font-size: 17px; color: var(--text-primary);
                background: var(--void); border: 1px solid var(--border-hot); border-radius: 999px; padding: 6px 16px;
                box-shadow: 0 0 12px rgba(255,47,176,.25); animation: pulse 2.4s ease-in-out infinite;
            }
            @keyframes pulse { 0%, 100% { box-shadow: 0 0 8px rgba(255,47,176,.2); } 50% { box-shadow: 0 0 18px rgba(255,47,176,.45); } }

            /* Tooltip: einzige globale Instanz, per JS positioniert und befüllt. */
            #tooltip {
                position: fixed; pointer-events: none; z-index: 300;
                font-family: 'VT323', monospace;
                background: var(--void); color: var(--series-1);
                border: 1px solid var(--border); box-shadow: var(--glow-cyan);
                font-size: 18px; line-height: 1.35; padding: 8px 12px; border-radius: 5px;
                opacity: 0; transform: translateY(3px); transition: opacity .08s ease, transform .08s ease;
                max-width: 240px;
            }
            #tooltip.visible { opacity: 1; transform: translateY(0); }
            #tooltip .tt-value { font-weight: 700; color: var(--text-primary); }
            #tooltip .tt-label { opacity: .8; margin-top: 1px; }
        </style>
        </head>
        <body>
            <div class="horizon"></div>
            <div class="header">
                <h1>TIME<span class="accent">TRACKER</span></h1>
                <div class="header-right">
                    <div class="header-buttons">
                        <button class="header-btn" id="theme-toggle" type="button">🎨 Theme</button>
                        <button class="header-btn" id="export-btn" type="button">🖨 Exportieren</button>
                    </div>
                    <div class="subtitle" id="updated-at">wird geladen …</div>
                    <div class="now-playing" id="now-playing"><span class="note">🎵</span><span id="now-playing-text"></span></div>
                </div>
            </div>

            <div class="achievements-row" id="achievements"></div>

            <div class="section-title">Status</div>
            <div class="stat-row" id="kpis"></div>

            <div class="section-title">Auswertung</div>
            <div class="grid">
                <div class="card">
                    <h2>Kategorien heute</h2>
                    <div class="donut-wrap">
                        <div class="donut" id="donut">
                            <div class="donut-center"><div class="value" id="donut-total">–</div><div class="label">gesamt</div></div>
                        </div>
                        <div class="donut-legend" id="donut-legend"></div>
                    </div>
                </div>

                <div class="card">
                    <h2>Anwendungen heute</h2>
                    <p class="card-note">Top-Anwendungen nach aktiver Zeit.</p>
                    <div id="today-apps"></div>
                </div>

                <div class="card">
                    <h2>Letzte 7 Tage — aktiv vs. inaktiv</h2>
                    <div class="trend" id="trend"></div>
                    <div class="legend">
                        <div class="legend-item"><span class="legend-key" style="background:var(--series-1); color:var(--series-1)"></span>Aktiv</div>
                        <div class="legend-item"><span class="legend-key" style="background:var(--text-muted); color:var(--text-muted); opacity:.4"></span>Inaktiv</div>
                    </div>
                </div>

                <div class="card">
                    <h2>Kategorien diese Woche</h2>
                    <div id="week-categories"></div>
                    <div class="legend" id="week-legend"></div>
                </div>

                <div class="card">
                    <h2>Aktivitätsnachweis</h2>
                    <p class="card-note">
                        Reine Aggregatzahlen — es wird nicht erfasst, welche Taste gedrückt oder wohin geklickt wurde.
                        Die Distanz ist eine grobe Schätzung anhand der System-DPI, keine physische Messung.
                    </p>
                    <div class="stat-row" id="activity-kpis"></div>
                </div>

                <div class="card">
                    <div class="card-head-row">
                        <h2>Letzte 13 Wochen</h2>
                        <div class="streak-badge" id="streak-badge"></div>
                    </div>
                    <div class="heatmap-wrap"><div class="heatmap" id="heatmap"></div></div>
                    <div class="heatmap-legend">
                        <span>Weniger</span>
                        <span class="heatmap-cell"></span>
                        <span class="heatmap-cell" style="background:var(--seq-1)"></span>
                        <span class="heatmap-cell" style="background:var(--seq-2)"></span>
                        <span class="heatmap-cell" style="background:var(--seq-3)"></span>
                        <span class="heatmap-cell" style="background:var(--seq-4)"></span>
                        <span class="heatmap-cell" style="background:var(--seq-5)"></span>
                        <span>Mehr</span>
                    </div>
                </div>

                <div class="card">
                    <div class="card-head-row">
                        <h2>Meistgehört – Songs</h2>
                        <div class="streak-badge" id="spotify-summary-badge" style="animation:none;"></div>
                    </div>
                    <p class="card-note">Letzte 7 Tage, per Spotify-Web-API. Leer, solange nicht verbunden (Tray-Menü).</p>
                    <div id="spotify-tracks"></div>
                </div>

                <div class="card">
                    <h2>Meistgehört – Künstler</h2>
                    <p class="card-note">Letzte 7 Tage.</p>
                    <div id="spotify-artists"></div>
                </div>

                <div class="card full">
                    <h2>Spotify – Alltime</h2>
                    <p class="card-note" id="spotify-alltime-range">Gesamter erfasster Hörverlauf.</p>
                    <div class="stat-row" id="spotify-alltime-kpis"></div>
                    <div class="subgrid">
                        <div>
                            <h3>Top-Songs (Alltime)</h3>
                            <div id="spotify-alltime-tracks"></div>
                        </div>
                        <div>
                            <h3>Top-Künstler (Alltime)</h3>
                            <div id="spotify-alltime-artists"></div>
                        </div>
                    </div>
                </div>

                <div class="card full">
                    <h2>Freier Zeitraum</h2>
                    <p class="card-note">Kategorien-Aufschlüsselung für einen selbst gewählten Zeitraum.</p>
                    <div class="range-form">
                        <input type="date" id="range-from" />
                        <span>bis</span>
                        <input type="date" id="range-to" />
                        <button class="header-btn" id="range-apply" type="button">Anzeigen</button>
                    </div>
                    <div id="range-results"></div>
                </div>
            </div>

            <div id="tooltip"></div>

            <script>
                const TOKEN = new URLSearchParams(location.search).get("token") || "";
                function api(path) {
                    const separator = path.includes("?") ? "&" : "?";
                    return path + separator + "token=" + encodeURIComponent(TOKEN);
                }

                // Kategorie -> feste CSS-Variable (nie neu zugeordnet). "Inaktiv" ist bewusst
                // Grau statt einer Kategorie-Farbe, siehe Klassendoku in DashboardServer.cs.
                const CATEGORY_COLOR_VAR = {
                    "Entwicklung": "--series-1", "Browser": "--series-2", "Kommunikation": "--series-3",
                    "Büro": "--series-4", "System": "--series-5", "Unterhaltung": "--series-6",
                    "Sonstiges": "--series-7"
                };
                function colorFor(categoryName) {
                    const varName = CATEGORY_COLOR_VAR[categoryName];
                    return varName ? `var(${varName})` : "var(--text-muted)";
                }

                function formatDuration(totalSeconds) {
                    const h = Math.floor(totalSeconds / 3600);
                    const m = Math.floor((totalSeconds % 3600) / 60);
                    if (h > 0) return `${h} Std. ${m} Min.`;
                    if (m > 0) return `${m} Min.`;
                    return `${totalSeconds} Sek.`;
                }

                function formatDistance(meters) {
                    return meters >= 1000 ? `${(meters / 1000).toFixed(2)} km` : `${Math.round(meters)} m`;
                }

                // --- Tooltip (eine globale Instanz, siehe interaction.md: Marke ist das Hit-Target) ---
                const tooltipEl = document.getElementById("tooltip");
                function showTooltip(evt, valueText, labelText) {
                    tooltipEl.textContent = "";
                    const value = document.createElement("div");
                    value.className = "tt-value";
                    value.textContent = valueText;
                    const label = document.createElement("div");
                    label.className = "tt-label";
                    label.textContent = labelText;
                    tooltipEl.appendChild(value);
                    tooltipEl.appendChild(label);
                    tooltipEl.classList.add("visible");
                    positionTooltip(evt);
                }
                function positionTooltip(evt) {
                    const pad = 14;
                    let x = evt.clientX + pad, y = evt.clientY + pad;
                    const rect = tooltipEl.getBoundingClientRect();
                    if (x + rect.width > window.innerWidth) x = evt.clientX - rect.width - pad;
                    if (y + rect.height > window.innerHeight) y = evt.clientY - rect.height - pad;
                    tooltipEl.style.left = Math.max(4, x) + "px";
                    tooltipEl.style.top = Math.max(4, y) + "px";
                }
                function hideTooltip() { tooltipEl.classList.remove("visible"); }

                // Macht ein Element hover- und tastaturfokussierbar mit Tooltip (gleicher Inhalt
                // bei Hover wie bei Tastatur-Fokus, siehe interaction.md).
                function makeInteractive(el, valueText, labelText) {
                    el.tabIndex = 0;
                    el.addEventListener("mouseenter", e => showTooltip(e, valueText, labelText));
                    el.addEventListener("mousemove", positionTooltip);
                    el.addEventListener("mouseleave", hideTooltip);
                    el.addEventListener("focus", () => {
                        const r = el.getBoundingClientRect();
                        showTooltip({ clientX: r.left, clientY: r.bottom }, valueText, labelText);
                    });
                    el.addEventListener("blur", hideTooltip);
                }

                // --- Balkenlisten (Anwendungen heute / Kategorien diese Woche) ---
                function renderBars(containerId, entries, colored) {
                    const container = document.getElementById(containerId);
                    container.textContent = "";
                    if (!entries.length) {
                        const empty = document.createElement("div");
                        empty.className = "empty";
                        empty.textContent = "Noch keine Daten.";
                        container.appendChild(empty);
                        return;
                    }
                    const max = Math.max(...entries.map(e => e.seconds));
                    for (const entry of entries) {
                        const percent = max > 0 ? (entry.seconds / max * 100) : 0;

                        const row = document.createElement("div");
                        row.className = "bar-row";

                        const label = document.createElement("div");
                        label.className = "bar-label";
                        label.textContent = entry.name;

                        const track = document.createElement("div");
                        track.className = "bar-track";
                        const fill = document.createElement("div");
                        fill.className = "bar-fill";
                        fill.style.width = percent + "%";
                        const fillColor = colored ? colorFor(entry.name) : "var(--series-1)";
                        fill.style.background = fillColor;
                        fill.style.color = fillColor; // fürs box-shadow: 0 0 8px currentcolor (Neon-Glow)
                        track.appendChild(fill);

                        const duration = document.createElement("div");
                        duration.className = "bar-duration";
                        duration.textContent = formatDuration(entry.seconds);

                        row.append(label, track, duration);
                        makeInteractive(row, formatDuration(entry.seconds), entry.name);
                        container.appendChild(row);
                    }
                }

                function renderWeekLegend(entries) {
                    const legend = document.getElementById("week-legend");
                    legend.textContent = "";
                    for (const entry of entries) {
                        const item = document.createElement("div");
                        item.className = "legend-item";
                        const key = document.createElement("span");
                        key.className = "legend-key";
                        key.style.background = colorFor(entry.name);
                        key.style.color = colorFor(entry.name); // Neon-Glow (box-shadow: currentcolor)
                        const name = document.createElement("span");
                        name.textContent = entry.name;
                        item.append(key, name);
                        legend.appendChild(item);
                    }
                }

                // --- Donut (Kategorien heute) ---
                function renderDonut(entries) {
                    const donut = document.getElementById("donut");
                    const legend = document.getElementById("donut-legend");
                    const total = entries.reduce((sum, e) => sum + e.seconds, 0);
                    document.getElementById("donut-total").textContent = total > 0 ? formatDuration(total) : "–";

                    legend.textContent = "";
                    if (!total) {
                        donut.style.background = "var(--gridline)";
                        const empty = document.createElement("div");
                        empty.className = "empty";
                        empty.textContent = "Noch keine Daten.";
                        legend.appendChild(empty);
                        return;
                    }

                    let cursor = 0;
                    const stops = [];
                    for (const entry of entries) {
                        const pct = entry.seconds / total * 100;
                        const color = colorFor(entry.name);
                        stops.push(`${color} ${cursor}% ${cursor + pct}%`);
                        cursor += pct;

                        const row = document.createElement("div");
                        row.className = "donut-legend-row";
                        const key = document.createElement("span");
                        key.className = "legend-key dot";
                        key.style.background = color;
                        key.style.color = color; // Neon-Glow (box-shadow: currentcolor)
                        key.style.marginRight = "8px";
                        const name = document.createElement("span");
                        name.className = "name";
                        name.textContent = entry.name;
                        const pctEl = document.createElement("span");
                        pctEl.className = "pct";
                        pctEl.textContent = pct.toFixed(0) + "%";
                        row.append(key, name, pctEl);
                        makeInteractive(row, formatDuration(entry.seconds), entry.name);
                        legend.appendChild(row);
                    }
                    donut.style.background = `conic-gradient(${stops.join(",")})`;
                }

                // --- KPI-Kacheln ---
                function renderStatRow(containerId, tiles) {
                    const container = document.getElementById(containerId);
                    container.textContent = "";
                    for (const tile of tiles) {
                        const el = document.createElement("div");
                        el.className = "stat-tile" + (tile.hero ? " hero" : "");
                        const value = document.createElement("div");
                        value.className = "value";
                        value.textContent = tile.value;
                        const label = document.createElement("div");
                        label.className = "label";
                        label.textContent = tile.label;
                        el.append(value, label);
                        container.appendChild(el);
                    }
                }

                // Bewusst NICHT dupliziert, was die Kategorien-Aufschlüsselung (Donut) gleich
                // darunter ohnehin zeigt (Top-Kategorie, Inaktiv-Anteil) - "Status" beantwortet
                // andere Fragen: wie viel, im Vergleich wozu, wie gut ausgenutzt.
                function renderKpis(todayCategories, trend, weekComparison) {
                    const activeToday = todayCategories.filter(c => c.name !== "Inaktiv").reduce((s, c) => s + c.seconds, 0);
                    const idleToday = (todayCategories.find(c => c.name === "Inaktiv") || { seconds: 0 }).seconds;
                    const weekActive = trend.reduce((s, d) => s + d.activeSeconds, 0);
                    const avgDailyActive = trend.length > 0 ? weekActive / trend.length : 0;
                    const vsAverage = avgDailyActive > 0 ? Math.round((activeToday / avgDailyActive - 1) * 100) : 0;
                    const trackedToday = activeToday + idleToday;
                    const productivityPct = trackedToday > 0 ? Math.round((activeToday / trackedToday) * 100) : null;

                    let weekLabel = "Aktiv diese Woche";
                    if (weekComparison && weekComparison.lastWeekActiveSeconds > 0) {
                        const vsLastWeek = Math.round((weekComparison.thisWeekActiveSeconds / weekComparison.lastWeekActiveSeconds - 1) * 100);
                        weekLabel += ` · ${vsLastWeek >= 0 ? "+" : ""}${vsLastWeek}% ggü. letzte Woche`;
                    }

                    renderStatRow("kpis", [
                        {
                            value: formatDuration(activeToday),
                            label: avgDailyActive > 0
                                ? `Aktiv heute · ${vsAverage >= 0 ? "+" : ""}${vsAverage}% ggü. Ø diese Woche`
                                : "Aktiv heute",
                            hero: true
                        },
                        { value: formatDuration(weekActive), label: weekLabel },
                        { value: productivityPct !== null ? `${productivityPct}%` : "–", label: "Anteil aktiv (heute)" },
                    ]);
                }

                function renderActivityKpis(activity) {
                    renderStatRow("activity-kpis", [
                        { value: activity.today.clicks.toLocaleString("de-DE"), label: "Mausklicks heute" },
                        { value: activity.today.keystrokes.toLocaleString("de-DE"), label: "Tastenanschläge heute" },
                        { value: formatDistance(activity.today.distanceMeters), label: "Mausdistanz heute" },
                        { value: formatDistance(activity.week.distanceMeters), label: "Mausdistanz 7 Tage" },
                    ]);
                }

                // --- Trend (7 Tage, gestapelt: aktiv + inaktiv) ---
                function renderTrend(days) {
                    const container = document.getElementById("trend");
                    container.textContent = "";
                    const max = Math.max(1, ...days.map(d => d.activeSeconds + d.idleSeconds));
                    const todayIso = new Date().toISOString().slice(0, 10);

                    for (const day of days) {
                        const activePct = (day.activeSeconds / max) * 100;
                        const idlePct = (day.idleSeconds / max) * 100;
                        const isToday = day.date === todayIso;

                        const col = document.createElement("div");
                        col.className = "trend-col";

                        const bars = document.createElement("div");
                        bars.className = "trend-bars";
                        const active = document.createElement("div");
                        active.className = "seg-active";
                        active.style.height = activePct + "%";
                        const gap = document.createElement("div");
                        gap.className = "seg-gap";
                        const idle = document.createElement("div");
                        idle.className = "seg-idle";
                        idle.style.height = idlePct + "%";
                        bars.append(idle, gap, active);

                        const dayLabel = document.createElement("div");
                        dayLabel.className = "trend-day" + (isToday ? " today" : "");
                        dayLabel.textContent = day.label;

                        col.append(bars, dayLabel);
                        makeInteractive(bars, formatDuration(day.activeSeconds), `${day.date} — ${formatDuration(day.idleSeconds)} inaktiv`);
                        container.appendChild(col);
                    }
                }

                // --- Heatmap (13 Wochen aktive Zeit, sequenzielle Rampe) ---
                function heatColor(activeSeconds, max) {
                    if (activeSeconds <= 0) return null;
                    const bucket = Math.min(5, Math.ceil((activeSeconds / max) * 5));
                    return `var(--seq-${bucket})`;
                }

                function renderHeatmap(days) {
                    const container = document.getElementById("heatmap");
                    container.textContent = "";
                    const max = Math.max(1, ...days.map(d => d.activeSeconds));

                    // Auf einen Montag als ersten Wochentag ausrichten, damit die Spalten sauber
                    // Kalenderwochen abbilden (leere Zellen am Anfang der ersten Woche auffüllen).
                    const firstDate = new Date(days[0].date + "T00:00:00");
                    const leadingEmpty = (firstDate.getDay() + 6) % 7; // 0 = Montag
                    const cells = Array(leadingEmpty).fill(null).concat(days);
                    const weekCount = Math.ceil(cells.length / 7);

                    // Zellgröße an die verfügbare Kartenbreite anpassen (bis zu einer Obergrenze,
                    // damit die Karte nicht unnötig hoch wird) - übriger Platz geht in den Gap,
                    // damit das Grid die Karte wirklich ausfüllt statt klein in der Ecke zu hängen.
                    const available = container.parentElement.clientWidth || 260;
                    const minGap = 3;
                    const cellSize = Math.max(10, Math.min(22, Math.floor((available - (weekCount - 1) * minGap) / weekCount)));
                    const usedByCells = weekCount * cellSize;
                    const gap = weekCount > 1
                        ? Math.min(11, Math.max(minGap, (available - usedByCells) / (weekCount - 1)))
                        : minGap;
                    container.style.gap = gap + "px";

                    for (let i = 0; i < cells.length; i += 7) {
                        const week = document.createElement("div");
                        week.className = "heatmap-week";
                        week.style.gap = gap + "px";
                        for (let j = 0; j < 7; j++) {
                            const day = cells[i + j];
                            const cell = document.createElement("div");
                            cell.className = "heatmap-cell";
                            cell.style.width = cellSize + "px";
                            cell.style.height = cellSize + "px";
                            if (day) {
                                const color = heatColor(day.activeSeconds, max);
                                if (color) cell.style.background = color;
                                cell.dataset.hasData = "true";
                                makeInteractive(cell, formatDuration(day.activeSeconds), day.date);
                            }
                            week.appendChild(cell);
                        }
                        container.appendChild(week);
                    }
                }

                function renderStreak(streak) {
                    const badge = document.getElementById("streak-badge");
                    badge.textContent = streak.hasLimits
                        ? (streak.days > 0
                            ? `🔥 ${streak.days} Tag${streak.days === 1 ? "" : "e"} in Folge alle Limits eingehalten`
                            : "Limits gestern überschritten – heute neu starten")
                        : "Kein Streak (keine Kategorie-Limits gesetzt)";
                }

                function renderSpotifySummary(summary) {
                    const badge = document.getElementById("spotify-summary-badge");
                    if (!summary.trackCount) {
                        badge.textContent = "";
                        badge.style.display = "none";
                        return;
                    }
                    badge.style.display = "inline-flex";
                    const minutes = Math.round(summary.totalSeconds / 60);
                    badge.textContent = `🎵 ${summary.trackCount} Song${summary.trackCount === 1 ? "" : "s"} · ${minutes} Min.`;
                }

                function renderSpotifyAllTime(stats) {
                    const rangeEl = document.getElementById("spotify-alltime-range");
                    if (!stats.dayCount) {
                        rangeEl.textContent = "Noch keine Spotify-Daten erfasst (Tray-Menü: „Spotify verbinden …“).";
                        renderStatRow("spotify-alltime-kpis", []);
                        renderBars("spotify-alltime-tracks", [], false);
                        renderBars("spotify-alltime-artists", [], false);
                        return;
                    }

                    const fmtDate = iso => new Date(iso + "T00:00:00").toLocaleDateString("de-DE");
                    rangeEl.textContent = `${fmtDate(stats.firstDate)} – ${fmtDate(stats.lastDate)} · ${stats.dayCount} Tag${stats.dayCount === 1 ? "" : "e"} mit Hördaten`;

                    renderStatRow("spotify-alltime-kpis", [
                        { value: formatDuration(stats.totalSeconds), label: `Hörzeit gesamt · ${Math.round(stats.totalSeconds / 60).toLocaleString("de-DE")} Min.`, hero: true },
                        { value: stats.trackCount.toLocaleString("de-DE"), label: "Unterschiedliche Songs" },
                        { value: stats.artistCount.toLocaleString("de-DE"), label: "Unterschiedliche Künstler" },
                        { value: `${stats.avgMinutesPerActiveDay} Min.`, label: "Ø pro Hör-Tag" },
                    ]);

                    renderBars("spotify-alltime-tracks", stats.topTracks, false);
                    renderBars("spotify-alltime-artists", stats.topArtists, false);
                }

                function renderNowPlaying(nowPlaying) {
                    const el = document.getElementById("now-playing");
                    const text = document.getElementById("now-playing-text");
                    if (!nowPlaying || !nowPlaying.isPlaying) {
                        el.classList.remove("visible");
                        return;
                    }
                    text.textContent = `${nowPlaying.track} – ${nowPlaying.artist}`;
                    el.classList.add("visible");
                }

                function renderAchievements(achievements) {
                    const container = document.getElementById("achievements");
                    container.textContent = "";
                    for (const a of achievements) {
                        const chip = document.createElement("div");
                        chip.className = "achievement" + (a.unlocked ? " unlocked" : "");
                        const icon = document.createElement("span");
                        icon.className = "icon";
                        icon.textContent = a.icon;
                        const label = document.createElement("span");
                        label.textContent = a.label;
                        chip.append(icon, label);
                        chip.title = a.unlocked ? "Freigeschaltet" : "Noch nicht erreicht";
                        container.appendChild(chip);
                    }
                }

                // --- Theme-Umschalter (Retro <-> Klassisch), Wahl bleibt über localStorage erhalten ---
                function applyTheme(theme) {
                    if (theme === "classic") {
                        document.documentElement.setAttribute("data-theme", "classic");
                    } else {
                        document.documentElement.removeAttribute("data-theme");
                    }
                }
                const savedTheme = localStorage.getItem("timetracker-theme");
                if (savedTheme) applyTheme(savedTheme);
                document.getElementById("theme-toggle").addEventListener("click", () => {
                    const isClassic = document.documentElement.getAttribute("data-theme") === "classic";
                    const next = isClassic ? "retro" : "classic";
                    applyTheme(next);
                    localStorage.setItem("timetracker-theme", next);
                });

                document.getElementById("export-btn").addEventListener("click", () => window.print());

                // --- Freier Zeitraum ---
                async function loadCustomRange() {
                    const from = document.getElementById("range-from").value;
                    const to = document.getElementById("range-to").value;
                    const container = document.getElementById("range-results");
                    if (!from || !to) return;

                    try {
                        const data = await fetch(api(`/api/range?from=${from}&to=${to}`)).then(r => r.json());
                        if (data.error) {
                            container.textContent = "";
                            const err = document.createElement("div");
                            err.className = "empty";
                            err.textContent = data.error;
                            container.appendChild(err);
                            return;
                        }
                        renderBars("range-results", data.entries, true);
                    } catch (e) {
                        console.error("Freier Zeitraum fehlgeschlagen:", e);
                    }
                }
                document.getElementById("range-apply").addEventListener("click", loadCustomRange);
                // Sinnvolle Vorbelegung: die letzten 7 Tage, direkt beim ersten Laden anzeigen.
                (function initRangeDefaults() {
                    const today = new Date();
                    const from = new Date(today); from.setDate(from.getDate() - 6);
                    document.getElementById("range-to").value = today.toISOString().slice(0, 10);
                    document.getElementById("range-from").value = from.toISOString().slice(0, 10);
                })();

                async function refresh() {
                    try {
                        const [today, apps, week, trend, activity, heatmap, streak, spotifyTracks, spotifyArtists, spotifySummary, spotifyAllTime, nowPlaying, weekComparison, achievements] = await Promise.all([
                            fetch(api("/api/today")).then(r => r.json()),
                            fetch(api("/api/today-apps")).then(r => r.json()),
                            fetch(api("/api/week")).then(r => r.json()),
                            fetch(api("/api/trend")).then(r => r.json()),
                            fetch(api("/api/activity")).then(r => r.json()),
                            fetch(api("/api/heatmap")).then(r => r.json()),
                            fetch(api("/api/streak")).then(r => r.json()),
                            fetch(api("/api/spotify-tracks")).then(r => r.json()),
                            fetch(api("/api/spotify-artists")).then(r => r.json()),
                            fetch(api("/api/spotify-summary")).then(r => r.json()),
                            fetch(api("/api/spotify-alltime")).then(r => r.json()),
                            fetch(api("/api/now-playing")).then(r => r.json()),
                            fetch(api("/api/week-comparison")).then(r => r.json()),
                            fetch(api("/api/achievements")).then(r => r.json()),
                        ]);
                        renderDonut(today);
                        renderBars("today-apps", apps, false);
                        renderBars("week-categories", week, true);
                        renderWeekLegend(week);
                        renderTrend(trend);
                        renderKpis(today, trend, weekComparison);
                        renderActivityKpis(activity);
                        renderHeatmap(heatmap);
                        renderStreak(streak);
                        renderBars("spotify-tracks", spotifyTracks.map(t => ({ name: `${t.name} – ${t.artist}`, seconds: t.seconds })), false);
                        renderBars("spotify-artists", spotifyArtists, false);
                        renderSpotifySummary(spotifySummary);
                        renderSpotifyAllTime(spotifyAllTime);
                        renderNowPlaying(nowPlaying);
                        renderAchievements(achievements);
                        document.getElementById("updated-at").textContent =
                            "aktualisiert " + new Date().toLocaleTimeString("de-DE");
                    } catch (e) {
                        console.error("Dashboard-Refresh fehlgeschlagen:", e);
                    }
                }

                refresh();
                loadCustomRange();
                setInterval(refresh, 10000);
            </script>
        </body>
        </html>
        """;
}
