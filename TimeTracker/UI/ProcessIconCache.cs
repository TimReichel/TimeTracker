using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TimeTracker.UI;

/// <summary>
/// Extrahiert und cacht das Programm-Icon eines Prozesses für die Anzeige in den Report-Tabellen.
/// Funktioniert nur, solange der Prozess noch läuft (Icon wird aus der .exe des laufenden
/// Prozesses gelesen) - für nicht mehr laufende Prozesse gibt es kein Icon (Spalte bleibt leer),
/// das ist kein Fehler, sondern eine bekannte Einschränkung.
/// </summary>
public static class ProcessIconCache
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? GetIcon(string processName)
    {
        if (Cache.TryGetValue(processName, out var cached))
            return cached;

        var icon = TryExtractIcon(processName);
        Cache[processName] = icon;
        return icon;
    }

    private static ImageSource? TryExtractIcon(string processName)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessesByName(processName).FirstOrDefault();
            var exePath = process?.MainModule?.FileName;
            if (exePath is null)
                return null;

            using var sysIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (sysIcon is null)
                return null;

            var bitmapSource = Imaging.CreateBitmapSourceFromHIcon(
                sysIcon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmapSource.Freeze();
            return bitmapSource;
        }
        catch
        {
            // Prozess zwischenzeitlich beendet, kein Zugriff auf MainModule (andere Rechte), o. ä.
            return null;
        }
    }
}
