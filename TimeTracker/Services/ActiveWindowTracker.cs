using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TimeTracker.Services;

public record ActiveWindowInfo(string? ProcessName, string? Title);

/// <summary>
/// Liest per Win32-API aus, welcher Prozess gerade das aktive (fokussierte) Fenster besitzt
/// und wie dessen Fenstertitel lautet.
/// </summary>
public static class ActiveWindowTracker
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    /// <summary>
    /// Liefert Prozessname und Fenstertitel des aktuell aktiven Fensters in einem Aufruf
    /// (spart einen zweiten <c>GetForegroundWindow</c>-Roundtrip).
    /// </summary>
    public static ActiveWindowInfo GetActiveWindowInfo()
    {
        var hWnd = GetForegroundWindow();
        if (hWnd == IntPtr.Zero)
            return new ActiveWindowInfo(null, null);

        string? processName = null;
        GetWindowThreadProcessId(hWnd, out var pid);
        if (pid != 0)
        {
            try
            {
                using var process = Process.GetProcessById((int)pid);
                processName = process.ProcessName;
            }
            catch (ArgumentException)
            {
                // Prozess ist zwischen Abfrage und Zugriff beendet worden.
            }
        }

        string? title = null;
        var length = GetWindowTextLength(hWnd);
        if (length > 0)
        {
            var builder = new StringBuilder(length + 1);
            GetWindowText(hWnd, builder, builder.Capacity);
            title = builder.ToString();
        }

        return new ActiveWindowInfo(processName, string.IsNullOrWhiteSpace(title) ? null : title);
    }
}
