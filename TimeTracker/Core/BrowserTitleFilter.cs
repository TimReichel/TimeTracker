namespace TimeTracker.Core;

/// <summary>
/// Privacy filter for browser window titles: instead of recording every tab name, only titles
/// that contain a whitelist entry (e.g. "YouTube", "Netflix") are kept. All other
/// browser titles are discarded - the tab then only counts as "chrome" or Browser. Optionally,
/// even on a match only the site name is stored instead of the full title (video/series name).
/// </summary>
public static class BrowserTitleFilter
{
    /// <summary>Process names of common browsers (without .exe).</summary>
    public static readonly IReadOnlySet<string> BrowserProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "arc", "zen", "librewolf", "waterfox", "iexplore",
    };

    public static readonly string[] DefaultWhitelist =
        ["YouTube", "Netflix", "Twitch", "Prime Video", "Disney+", "Crunchyroll"];

    public static bool IsBrowser(string? processName) =>
        processName is not null && BrowserProcesses.Contains(processName);

    /// <summary>
    /// Returns the title that may be stored: unchanged for non-browsers, otherwise the
    /// full title or only the whitelist entry (<paramref name="siteNameOnly"/>) on a match,
    /// else null. With several matches the first entry of the list wins.
    /// </summary>
    public static string? Apply(string processName, string? title, IEnumerable<string> whitelist, bool siteNameOnly)
    {
        if (!IsBrowser(processName) || string.IsNullOrEmpty(title))
            return title;

        foreach (var site in whitelist)
        {
            if (!string.IsNullOrWhiteSpace(site) && title.Contains(site.Trim(), StringComparison.OrdinalIgnoreCase))
                return siteNameOnly ? site.Trim() : title;
        }

        return null;
    }
}
