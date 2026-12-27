using System.Globalization;

namespace TimeTracker.Core;

/// <summary>Consistent display formats for durations, distances, numbers and dates.</summary>
public static class Formatting
{
    /// <summary>Culture for all user-facing numbers and dates.</summary>
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    /// <summary>"2 h 5 min" or "5 min 3 s" - verbose, for lists and tooltips.</summary>
    public static string Duration(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} h {time.Minutes} min"
            : $"{time.Minutes} min {time.Seconds} s";
    }

    /// <summary>"2:05 h" or "5 min" - compact, for KPI tiles and axes.</summary>
    public static string DurationShort(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00} h"
            : $"{time.Minutes} min";
    }

    public static string Distance(double meters) =>
        meters >= 1000
            ? (meters / 1000).ToString("N2", Culture) + " km"
            : meters.ToString("N0", Culture) + " m";

    public static string Number(long value) => value.ToString("N0", Culture);

    /// <summary>Spotify genres come in lower case ("alternative rock", "k-pop") - capitalise word starts for display.</summary>
    public static string GenreName(string genre) =>
        string.Concat(SplitKeep(genre).Select(part =>
            part.Length > 0 && char.IsLetter(part[0]) ? char.ToUpper(part[0], Culture) + part[1..] : part));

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

    public static string Percent(double fraction) => (fraction * 100).ToString("N0", Culture) + "%";

    /// <summary>"Dec 22, 2026".</summary>
    public static string Date(DateOnly date) => date.ToString("MMM d, yyyy", Culture);

    /// <summary>"Dec 22" - for ranges within one year.</summary>
    public static string DateShort(DateOnly date) => date.ToString("MMM d", Culture);

    /// <summary>"Monday, December 22".</summary>
    public static string DateLong(DateOnly date) => date.ToString("dddd, MMMM d", Culture);

    public static string WeekdayShort(DateOnly date) => date.ToString("ddd", Culture);

    /// <summary>ISO date for database and JSON.</summary>
    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
