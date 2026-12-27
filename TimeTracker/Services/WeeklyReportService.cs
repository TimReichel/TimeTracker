using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using TimeTracker.Core;

namespace TimeTracker.Services;

/// <summary>
/// Creates once a week (checked on startup) or on request a self-contained, print-friendly
/// HTML snapshot of the last 7 days. No email sending (would need SMTP credentials) - the file
/// can be opened in the browser and printed or saved as PDF from there.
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

    /// <summary>Creates the report if the last one is at least 7 days old. Returns the path or null.</summary>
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
            return null; // Convenience feature - must not disturb the startup.
        }
    }

    /// <summary>Creates a report for the last 7 days right away.</summary>
    public string GenerateNow()
    {
        var today = _statistics.Today;
        var path = Generate(today.AddDays(-6), today);
        _settings.Update(s => s.LastWeeklyReportDate = Formatting.Iso(today));
        return path;
    }

    private string Generate(DateOnly from, DateOnly to)
    {
        var path = Path.Combine(_paths.Reports, $"weekly-report-{Formatting.Iso(to)}.html");

        var categories = _statistics.GetCategories(from, to, includeIdle: false);
        var apps = _statistics.GetApps(from, to).Take(10).ToList();
        var tracks = _statistics.GetTopTracks(from, to, 10);
        var days = _statistics.GetDailyTotals(from, to);
        var activity = _statistics.GetActivity(from, to);
        var activeSeconds = categories.Sum(c => c.Seconds);

        var html = new StringBuilder();
        html.Append($$"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8">
            <title>TimeTracker weekly report {{Formatting.DateShort(from)}} – {{Formatting.Date(to)}}</title>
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
            <h1>Weekly report</h1>
            <div class="muted">{{Formatting.Date(from)}} – {{Formatting.Date(to)}}</div>
            <div class="kpis">
              <div class="kpi"><b>{{Formatting.DurationShort(activeSeconds)}}</b><span>active in total</span></div>
              <div class="kpi"><b>{{Formatting.DurationShort(activeSeconds / 7)}}</b><span>avg. per day</span></div>
              <div class="kpi"><b>{{Formatting.Number(activity.Keystrokes)}}</b><span>keystrokes</span></div>
            </div>
            <h2>Active time per day</h2>
            <div class="days">
            """);

        var maxDay = Math.Max(1, days.Max(d => d.ActiveSeconds));
        foreach (var day in days)
        {
            var height = day.ActiveSeconds * 100.0 / maxDay;
            html.Append($"""<div class="day" title="{Formatting.Duration(day.ActiveSeconds)}"><div class="col" style="height:{Css(height)}%"></div><small>{Formatting.WeekdayShort(day.Date)}</small></div>""");
        }
        html.Append("</div>");

        AppendBars(html, "Categories", categories.Select(c => (c.Name, c.Seconds, c.ColorLight)));
        AppendBars(html, "Top applications", apps.Select(a => (a.Name, a.Seconds, "#2a78d6")));
        if (tracks.Count > 0)
            AppendMusic(html, from, to, tracks);

        html.Append("</body></html>");
        File.WriteAllText(path, html.ToString());
        return path;
    }

    /// <summary>Music section: listening time, listening age, top songs, artists and genres.</summary>
    private void AppendMusic(StringBuilder html, DateOnly from, DateOnly to, List<SpotifyTrackEntry> tracks)
    {
        var stats = _statistics.GetSpotifyStats(from, to);
        var profile = _statistics.GetMusicProfile(from, to);
        var age = profile.ListeningAge is { } a ? $"{a} years" : "–";
        var ageHint = profile.MedianReleaseYear is { } y ? $"listening age (median {y})" : "listening age";
        if (profile.ListeningAge is not null && profile.DatedShare < MusicProfileCalculator.ProvisionalShare)
            ageHint += $" – provisional, {MusicProfileCalculator.ShareText(profile.DatedShare)} dated";

        html.Append($"""
            <h2>Music</h2>
            <div class="kpis">
              <div class="kpi"><b>{Formatting.DurationShort(stats.TotalSeconds)}</b><span>listening time · {Formatting.Number(stats.TrackCount)} songs</span></div>
              <div class="kpi"><b>{Formatting.Number(stats.ArtistCount)}</b><span>artists</span></div>
              <div class="kpi"><b>{age}</b><span>{WebUtility.HtmlEncode(ageHint)}</span></div>
            </div>
            """);
        AppendBars(html, "Most played songs", tracks.Select(t => ($"{t.TrackName} – {t.ArtistName}", t.Seconds, "#7c5cff")));
        AppendBars(html, "Top artists", _statistics.GetTopArtists(from, to, 5).Select(x => (x.Name, x.Seconds, "#9c9ca8")));
        AppendBars(html, "Top genres", profile.Genres.Take(5).Select(g => (Formatting.GenreName(g.Name), g.Seconds, "#0d9488")));
    }

    /// <summary>CSS needs a decimal point - not the comma of the current culture.</summary>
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
