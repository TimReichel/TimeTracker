using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using TimeTracker.Core;

namespace TimeTracker.Services;

/// <summary>
/// Reads via the Win32 API which process currently owns the active (focused) window
/// and what its window title is.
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
    /// Returns process name and window title of the currently active window in one call
    /// (saves a second <c>GetForegroundWindow</c> round trip).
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
                // The process exited between the query and the access.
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
