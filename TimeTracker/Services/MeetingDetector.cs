using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace TimeTracker.Services;

/// <summary>
/// Detects running calls via the Windows privacy logging of the microphone: under
/// HKCU\...\CapabilityAccessManager\ConsentStore\microphone each app has an entry for when it last
/// used the microphone; "LastUsedTimeStop = 0" means "using it right now". That is the same source
/// Windows uses for the microphone icon in the taskbar - no guessing from window titles, and it
/// also works when the meeting window is in the background. Nothing is recorded
/// or listened to, only this status is read.
///
/// If an app crashes while using the microphone, "Stop = 0" stays forever (found on real
/// PCs, some months old). So an entry only counts if it is younger than
/// <see cref="MaxCallLength"/> and the program (for classic desktop programs) is still running.
/// </summary>
public static class MeetingDetector
{
    /// <summary>No call lasts longer - older "using right now" entries are leftovers.</summary>
    public static readonly TimeSpan MaxCallLength = TimeSpan.FromHours(12);

    private const string MicrophoneKey =
        @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// <summary>Name of the meeting app currently using the microphone, or null.</summary>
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
            // Registry not readable (policy or similar) - then simply no meeting detection.
        }
        return null;
    }

    private static IEnumerable<string> AppsUsingMicrophone(RegistryKey root, DateTime nowUtc)
    {
        // Store apps (e.g. the new Teams) directly below, classic programs under "NonPackaged".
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

    /// <summary>"Using right now": start set, no stop, and the start lies at most
    /// <see cref="MaxCallLength"/> back. Timestamps are FILETIME (UTC).</summary>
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

    /// <summary>Which configured entry matches (substring, case-insensitive)?</summary>
    internal static string? MatchMeetingApp(string appName, IEnumerable<string> meetingApps) =>
        meetingApps.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m) && appName.Contains(m.Trim(), StringComparison.OrdinalIgnoreCase));
}
