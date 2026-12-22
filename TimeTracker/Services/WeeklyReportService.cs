using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using TimeTracker.Core;

namespace TimeTracker.Services;

/// <summary>
/// Erzeugt einmal pro Woche (beim Start geprüft) bzw. auf Wunsch eine eigenständige, druckfreundliche
/// HTML-Momentaufnahme der letzten 7 Tage. Kein Mailversand (bräuchte SMTP-Zugangsdaten) - die Datei
/// lässt sich im Browser öffnen und von dort drucken oder als PDF speichern.
/// </summary>
public sealed class WeeklyReportService
{
    private readonly StatisticsService _statistics;
    private readonly SettingsService _settings;
    private readonly AppPaths _paths;

    public WeeklyReportService(StatisticsService statistics, SettingsService settings, AppPaths paths)
    {
        _statistics = statistics;
        _settings = settings;
        _paths = paths;
    }

    /// <summary>Erzeugt den Bericht, wenn der letzte mindestens 7 Tage her ist. Liefert den Pfad oder null.</summary>
    public string? RunIfDue()
    {
        var today = _statistics.Today;
        if (!SettingsService.IsDue(_settings.Current.LastWeeklyReportDate, today, intervalDays: 7))
            return null;

        try
        {
            return GenerateNow();
        }
        catch
        {
            return null; // Komfort-Feature - darf den Start nicht stören.
        }
    }

    /// <summary>Erzeugt sofort einen Bericht für die letzten 7 Tage.</summary>
    public string GenerateNow()
    {
        var today = _statistics.Today;
        var path = Generate(today.AddDays(-6), today);
        _settings.Update(s => s.LastWeeklyReportDate = Formatting.Iso(today));
        return path;
    }

    private string Generate(DateOnly from, DateOnly to)
    {
        var path = Path.Combine(_paths.Reports, $"wochenbericht-{Formatting.Iso(to)}.html");

        var categories = _statistics.GetCategories(from, to, includeIdle: false);
        var apps = _statistics.GetApps(from, to).Take(10).ToList();
        var tracks = _statistics.GetTopTracks(from, to, 10);
        var days = _statistics.GetDailyTotals(from, to);
        var activity = _statistics.GetActivity(from, to);
        var activeSeconds = categories.Sum(c => c.Seconds);

        var html = new StringBuilder();
        html.Append($$"""
            <!doctype html>
            <html lang="de"><head><meta charset="utf-8">
            <title>TimeTracker Wochenbericht {{from:dd.MM.}} – {{to:dd.MM.yyyy}}</title>
            <style>
              :root { color-scheme: light; }
              body { font-family: system-ui, "Segoe UI", sans-serif; max-width: 760px; margin: 40px auto; padding: 0 20px; color: #0b0b0b; background: #fcfcfb; }
              h1 { font-size: 24px; margin: 0 0 4px; } h2 { font-size: 16px; margin: 32px 0 10px; }
              .muted { color: #52514e; font-size: 14px; }
              .kpis { display: grid; grid-template-columns: repeat(3, 1fr); gap: 12px; margin-top: 20px; }
              .kpi { border: 1px solid rgba(11,11,11,.1); border-radius: 10px; padding: 12px 14px; }
              .kpi b { display: block; font-size: 22px; } .kpi span { color: #52514e; font-size: 13px; }
              .row { display: grid; grid-template-columns: 180px 1fr 110px; gap: 12px; align-items: center; padding: 4px 0; font-size: 14px; }
              .row .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
              .track { height: 8px; }
              .bar { height: 8px; border-radius: 0 4px 4px 0; min-width: 2px; }
              .val { text-align: right; color: #52514e; font-variant-numeric: tabular-nums; }
              .days { display: grid; grid-template-columns: repeat(7, 1fr); gap: 8px; align-items: end; height: 120px; }
              .day { display: flex; flex-direction: column; justify-content: flex-end; height: 100%; }
              .day .col { background: #2a78d6; border-radius: 4px 4px 0 0; min-height: 2px; }
              .day small { text-align: center; color: #52514e; margin-top: 4px; font-size: 12px; }
            </style></head><body>
            <h1>Wochenbericht</h1>
            <div class="muted">{{Formatting.Date(from)}} – {{Formatting.Date(to)}}</div>
            <div class="kpis">
              <div class="kpi"><b>{{Formatting.DurationShort(activeSeconds)}}</b><span>aktiv gesamt</span></div>
              <div class="kpi"><b>{{Formatting.DurationShort(activeSeconds / 7)}}</b><span>Ø pro Tag</span></div>
              <div class="kpi"><b>{{Formatting.Number(activity.Keystrokes)}}</b><span>Tastenanschläge</span></div>
            </div>
            <h2>Aktive Zeit pro Tag</h2>
            <div class="days">
            """);

        var maxDay = Math.Max(1, days.Max(d => d.ActiveSeconds));
        foreach (var day in days)
        {
            var height = day.ActiveSeconds * 100.0 / maxDay;
            html.Append($"""<div class="day" title="{Formatting.Duration(day.ActiveSeconds)}"><div class="col" style="height:{Css(height)}%"></div><small>{Formatting.WeekdayShort(day.Date)}</small></div>""");
        }
        html.Append("</div>");

        AppendBars(html, "Kategorien", categories.Select(c => (c.Name, c.Seconds, c.ColorLight)));
        AppendBars(html, "Top-Anwendungen", apps.Select(a => (a.Name, a.Seconds, "#2a78d6")));
        if (tracks.Count > 0)
            AppendMusic(html, from, to, tracks);

        html.Append("</body></html>");
        File.WriteAllText(path, html.ToString());
        return path;
    }

    /// <summary>Musik-Teil: Hörzeit, Hör-Alter, Top-Songs, -Künstler und -Genres.</summary>
    private void AppendMusic(StringBuilder html, DateOnly from, DateOnly to, List<SpotifyTrackEntry> tracks)
    {
        var stats = _statistics.GetSpotifyStats(from, to);
        var profile = _statistics.GetMusicProfile(from, to);
        var age = profile.ListeningAge is { } a ? $"{a} Jahre" : "–";
        var ageHint = profile.MedianReleaseYear is { } y ? $"Hör-Alter (Median {y})" : "Hör-Alter";
        if (profile.ListeningAge is not null && profile.DatedShare < MusicProfileCalculator.ProvisionalShare)
            ageHint += $" – vorläufig, {MusicProfileCalculator.ShareText(profile.DatedShare)} datiert";

        html.Append($"""
            <h2>Musik</h2>
            <div class="kpis">
              <div class="kpi"><b>{Formatting.DurationShort(stats.TotalSeconds)}</b><span>Hörzeit · {Formatting.Number(stats.TrackCount)} Songs</span></div>
              <div class="kpi"><b>{Formatting.Number(stats.ArtistCount)}</b><span>Künstler</span></div>
              <div class="kpi"><b>{age}</b><span>{WebUtility.HtmlEncode(ageHint)}</span></div>
            </div>
            """);
        AppendBars(html, "Meistgehörte Songs", tracks.Select(t => ($"{t.TrackName} – {t.ArtistName}", t.Seconds, "#7c5cff")));
        AppendBars(html, "Top-Künstler", _statistics.GetTopArtists(from, to, 5).Select(x => (x.Name, x.Seconds, "#9c9ca8")));
        AppendBars(html, "Top-Genres", profile.Genres.Take(5).Select(g => (Formatting.GenreName(g.Name), g.Seconds, "#0d9488")));
    }

    /// <summary>CSS braucht einen Dezimalpunkt - nicht das deutsche Komma der aktuellen Kultur.</summary>
    private static string Css(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static void AppendBars(StringBuilder html, string title, IEnumerable<(string Name, long Seconds, string Color)> rows)
    {
        var list = rows.ToList();
        if (list.Count == 0)
            return;

        var max = Math.Max(1, list.Max(r => r.Seconds));
        html.Append($"<h2>{WebUtility.HtmlEncode(title)}</h2>");
        foreach (var (name, seconds, color) in list)
        {
            html.Append($"""
                <div class="row"><div class="name" title="{WebUtility.HtmlEncode(name)}">{WebUtility.HtmlEncode(name)}</div>
                <div class="track"><div class="bar" style="width:{Css(seconds * 100.0 / max)}%;background:{color}"></div></div>
                <div class="val">{Formatting.Duration(seconds)}</div></div>
                """);
        }
    }
}
