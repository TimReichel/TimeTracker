using System.Globalization;

namespace TimeTracker.Core;

/// <summary>Einheitliche deutsche Anzeigeformate für Dauer, Distanz und Zahlen (vorher drei Kopien).</summary>
public static class Formatting
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>"2 Std. 5 Min." bzw. "5 Min. 3 Sek." - ausführlich, für Listen und Tooltips.</summary>
    public static string Duration(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} Std. {time.Minutes} Min."
            : $"{time.Minutes} Min. {time.Seconds} Sek.";
    }

    /// <summary>"2:05 Std." bzw. "5 Min." - kompakt, für Kennzahl-Kacheln und Achsen.</summary>
    public static string DurationShort(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00} Std."
            : $"{time.Minutes} Min.";
    }

    public static string Distance(double meters) =>
        meters >= 1000
            ? (meters / 1000).ToString("N2", German) + " km"
            : meters.ToString("N0", German) + " m";

    public static string Number(long value) => value.ToString("N0", German);

    /// <summary>Spotify-Genres kommen klein geschrieben ("alternative rock", "k-pop") - für die Anzeige Wortanfänge groß.</summary>
    public static string GenreName(string genre) =>
        string.Concat(SplitKeep(genre).Select(part =>
            part.Length > 0 && char.IsLetter(part[0]) ? char.ToUpper(part[0], German) + part[1..] : part));

    private static IEnumerable<string> SplitKeep(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is ' ' or '-')
            {
                yield return text[start..i];
                yield return text[i].ToString();
                start = i + 1;
            }
        }
        yield return text[start..];
    }

    public static string Percent(double fraction) => (fraction * 100).ToString("N0", German) + " %";

    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", German);

    public static string DateLong(DateOnly date) => date.ToString("dddd, d. MMMM", German);

    public static string WeekdayShort(DateOnly date) => date.ToString("ddd", German).TrimEnd('.');

    /// <summary>ISO-Datum für Datenbank und JSON.</summary>
    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
