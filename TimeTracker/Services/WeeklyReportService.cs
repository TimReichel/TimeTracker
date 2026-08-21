using System.IO;
using System.Text;

namespace TimeTracker.Services;

/// <summary>
/// Erzeugt einmal wöchentlich (beim Start geprüft, ähnlich dem automatischen DB-Backup) eine
/// eigenständige HTML-Momentaufnahme der letzten 7 Tage - Kategorien, Top-Apps, Top-Songs.
/// Kein Mailversand (bräuchte SMTP-Zugangsdaten vom Nutzer) - stattdessen eine Datei, die sich
/// bei Bedarf im Browser öffnen und von dort aus drucken/als PDF speichern lässt.
/// </summary>
public sealed class WeeklyReportService
{
    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;

    public WeeklyReportService(UsageDatabase database, SettingsService settings)
    {
        _database = database;
        _settings = settings;
    }

    /// <summary>Erzeugt den Bericht, wenn der letzte mindestens 7 Tage her ist (oder noch nie erstellt wurde).
    /// Gibt den Dateipfad zurück, wenn ein Bericht erzeugt wurde, sonst null.</summary>
    public string? RunIfDue()
    {
        var settings = _settings.Current;
        var today = DateOnly.FromDateTime(DateTime.Now);

        if (settings.LastWeeklyReportDate is not null
            && DateOnly.TryParse(settings.LastWeeklyReportDate, out var lastReport)
            && today.DayNumber - lastReport.DayNumber < 7)
        {
            return null; // noch nicht fällig
        }

        try
        {
            var path = Generate(today.AddDays(-6), today);
            settings.LastWeeklyReportDate = today.ToString("yyyy-MM-dd");
            _settings.Save();
            return path;
        }
        catch
        {
            // Komfort-Feature - ein Fehlschlag darf den App-Start nicht stören.
            return null;
        }
    }

    /// <summary>Erzeugt sofort einen Bericht für die letzten 7 Tage, unabhängig vom Fälligkeitsdatum
    /// (für den manuellen Tray-Menüpunkt).</summary>
    public string GenerateNow()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var path = Generate(today.AddDays(-6), today);
        _settings.Current.LastWeeklyReportDate = today.ToString("yyyy-MM-dd");
        _settings.Save();
        return path;
    }

    private string Generate(DateOnly from, DateOnly to)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TimeTracker", "Reports");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"wochenbericht-{to:yyyy-MM-dd}.html");

        var settings = _settings.Current;
        var usage = _database.GetUsageForRange(from, to);
        var titles = _database.GetAllTitlesForRange(from, to);
        var categories = CategoryAggregator.Aggregate(usage, titles, settings.CategoryOverrides, settings.TitleCategoryRules);
        var topApps = usage.Where(e => e.ProcessName != CategoryMapper.IdleProcessName)
            .OrderByDescending(e => e.Seconds).Take(10).ToList();
        var topTracks = _database.GetSpotifyTracksForRange(from, to)
            .OrderByDescending(t => t.Seconds).Take(10).ToList();

        var activeSeconds = categories.Where(c => c.ProcessName != "Inaktiv").Sum(c => c.Seconds);

        var html = new StringBuilder();
        html.AppendLine("<!doctype html><html lang=\"de\"><head><meta charset=\"utf-8\">");
        html.AppendLine($"<title>TimeTracker Wochenbericht {from:dd.MM.} – {to:dd.MM.yyyy}</title>");
        html.AppendLine("""
            <style>
                body { font-family: system-ui, -apple-system, "Segoe UI", sans-serif; max-width: 720px; margin: 40px auto; padding: 0 20px; color: #1a1a1a; }
                h1 { font-size: 22px; } h2 { font-size: 16px; margin-top: 32px; border-bottom: 1px solid #ddd; padding-bottom: 6px; }
                table { width: 100%; border-collapse: collapse; margin-top: 8px; }
                td { padding: 5px 0; border-bottom: 1px solid #eee; }
                td:last-child { text-align: right; color: #555; white-space: nowrap; }
                .muted { color: #888; font-size: 13px; }
            </style>
            """);
        html.AppendLine("</head><body>");
        html.AppendLine($"<h1>⏱ TimeTracker – Wochenbericht</h1>");
        html.AppendLine($"<p class=\"muted\">{from:dd.MM.yyyy} – {to:dd.MM.yyyy} · aktiv gesamt: {FormatDuration(activeSeconds)}</p>");

        AppendTable(html, "Kategorien", categories.Select(c => (c.ProcessName, c.Seconds)));
        AppendTable(html, "Top-Anwendungen", topApps.Select(a => (a.ProcessName, a.Seconds)));
        if (topTracks.Count > 0)
            AppendTable(html, "Meistgehörte Songs", topTracks.Select(t => ($"{t.TrackName} – {t.ArtistName}", t.Seconds)));

        html.AppendLine("</body></html>");
        File.WriteAllText(path, html.ToString());
        return path;
    }

    private static void AppendTable(StringBuilder html, string title, IEnumerable<(string Name, long Seconds)> rows)
    {
        html.AppendLine($"<h2>{System.Net.WebUtility.HtmlEncode(title)}</h2><table>");
        foreach (var (name, seconds) in rows)
        {
            html.AppendLine(
                $"<tr><td>{System.Net.WebUtility.HtmlEncode(name)}</td><td>{FormatDuration(seconds)}</td></tr>");
        }
        html.AppendLine("</table>");
    }

    private static string FormatDuration(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(totalSeconds);
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} Std. {time.Minutes} Min."
            : $"{time.Minutes} Min.";
    }
}
