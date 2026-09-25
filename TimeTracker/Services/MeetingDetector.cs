using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace TimeTracker.Services;

/// <summary>
/// Erkennt laufende Anrufe über die Windows-Datenschutz-Protokollierung des Mikrofons: Unter
/// HKCU\...\CapabilityAccessManager\ConsentStore\microphone steht je App, wann sie das Mikrofon
/// zuletzt benutzt hat; "LastUsedTimeStop = 0" heißt "benutzt es gerade". Das ist dieselbe Quelle,
/// aus der Windows das Mikrofon-Symbol in der Taskleiste speist - kein Fenstertitel-Raten, und es
/// funktioniert auch, wenn das Meeting-Fenster im Hintergrund liegt. Es wird nichts aufgenommen
/// oder mitgehört, nur dieser Status gelesen.
///
/// Stürzt eine App während der Mikrofon-Nutzung ab, bleibt "Stop = 0" dauerhaft stehen (auf echten
/// PCs gefunden, teils monatealt). Deshalb zählt ein Eintrag nur, wenn er jünger als
/// <see cref="MaxCallLength"/> ist und das Programm (bei klassischen Programmen) noch läuft.
/// </summary>
public static class MeetingDetector
{
    /// <summary>Länger dauert kein Anruf - ältere "benutzt gerade"-Einträge sind Überbleibsel.</summary>
    public static readonly TimeSpan MaxCallLength = TimeSpan.FromHours(12);

    private const string MicrophoneKey =
        @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// <summary>Name der Meeting-App, die gerade das Mikrofon benutzt, oder null.</summary>
    public static string? GetActiveMeetingApp(IReadOnlyCollection<string> meetingApps)
    {
        if (meetingApps.Count == 0)
            return null;

        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(MicrophoneKey);
            if (root is null)
                return null;

            foreach (var app in AppsUsingMicrophone(root, DateTime.UtcNow))
            {
                if (MatchMeetingApp(app, meetingApps) is { } match)
                    return match;
            }
        }
        catch
        {
            // Registry nicht lesbar (Richtlinie o. Ä.) - dann eben keine Meeting-Erkennung.
        }
        return null;
    }

    private static IEnumerable<string> AppsUsingMicrophone(RegistryKey root, DateTime nowUtc)
    {
        // Store-Apps (z. B. das neue Teams) direkt darunter, klassische Programme unter "NonPackaged".
        foreach (var name in root.GetSubKeyNames())
        {
            if (name == "NonPackaged")
            {
                using var nonPackaged = root.OpenSubKey(name);
                if (nonPackaged is null)
                    continue;
                foreach (var appKey in nonPackaged.GetSubKeyNames())
                {
                    var app = AppNameFromConsentKey(appKey);
                    if (IsInUse(nonPackaged, appKey, nowUtc) && IsRunning(app))
                        yield return app;
                }
            }
            else if (IsInUse(root, name, nowUtc))
            {
                yield return AppNameFromConsentKey(name);
            }
        }
    }

    private static bool IsInUse(RegistryKey parent, string name, DateTime nowUtc)
    {
        using var key = parent.OpenSubKey(name);
        return key?.GetValue("LastUsedTimeStart") is long start
               && key.GetValue("LastUsedTimeStop") is long stop
               && IsActiveEntry(start, stop, nowUtc);
    }

    /// <summary>"Benutzt gerade": Start gesetzt, kein Stop, und der Start liegt höchstens
    /// <see cref="MaxCallLength"/> zurück. Zeitstempel sind FILETIME (UTC).</summary>
    internal static bool IsActiveEntry(long startFileTime, long stopFileTime, DateTime nowUtc)
    {
        if (startFileTime <= 0 || stopFileTime != 0)
            return false;
        try
        {
            var started = DateTime.FromFileTimeUtc(startFileTime);
            return nowUtc - started <= MaxCallLength && started <= nowUtc.AddMinutes(5);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool IsRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    }

    /// <summary>
    /// "C:#Users#tim#AppData#Roaming#Zoom#bin#Zoom.exe" -> "Zoom",
    /// "MSTeams_8wekyb3d8bbwe" -> "MSTeams".
    /// </summary>
    internal static string AppNameFromConsentKey(string keyName)
    {
        if (keyName.Contains('#'))
            return Path.GetFileNameWithoutExtension(keyName.Replace('#', '\\'));

        var underscore = keyName.IndexOf('_');
        return underscore > 0 ? keyName[..underscore] : keyName;
    }

    /// <summary>Welcher konfigurierte Eintrag passt (Teilstring, ohne Groß-/Kleinschreibung)?</summary>
    internal static string? MatchMeetingApp(string appName, IEnumerable<string> meetingApps) =>
        meetingApps.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m) && appName.Contains(m.Trim(), StringComparison.OrdinalIgnoreCase));
}
