namespace TimeTracker.Core;

/// <summary>
/// Datenschutz-Filter für Browser-Fenstertitel: Statt jeden Tab-Namen festzuhalten, bleiben nur Titel
/// erhalten, die einen Eintrag der Whitelist enthalten (z. B. "YouTube", "Netflix"). Alle anderen
/// Browser-Titel werden verworfen - der Tab zählt dann nur als "chrome" bzw. Browser. Wahlweise wird
/// auch bei einem Treffer nur der Seitenname statt des vollen Titels (Video-/Serienname) gespeichert.
/// </summary>
public static class BrowserTitleFilter
{
    /// <summary>Prozessnamen gängiger Browser (ohne .exe).</summary>
    public static readonly IReadOnlySet<string> BrowserProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "arc", "zen", "librewolf", "waterfox", "iexplore",
    };

    public static readonly string[] DefaultWhitelist =
        ["YouTube", "Netflix", "Twitch", "Prime Video", "Disney+", "Crunchyroll"];

    public static bool IsBrowser(string? processName) =>
        processName is not null && BrowserProcesses.Contains(processName);

    /// <summary>
    /// Liefert den Titel, der gespeichert werden darf: unverändert bei Nicht-Browsern, sonst den
    /// vollen Titel bzw. nur den Whitelist-Eintrag (<paramref name="siteNameOnly"/>) bei einem Treffer,
    /// andernfalls null. Bei mehreren Treffern gewinnt der erste Eintrag der Liste.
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
