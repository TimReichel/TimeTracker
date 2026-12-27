using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TimeTracker.UI;

/// <summary>
/// Extracts and caches the program icon of a process for display in the report tables.
/// Only works while the process is still running (the icon is read from the .exe of the running
/// process) - processes that no longer run get no icon (the column stays empty),
/// which is not a bug but a known limitation.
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
            // Process exited in the meantime, no access to MainModule (different rights), or similar.
            return null;
        }
    }
}
