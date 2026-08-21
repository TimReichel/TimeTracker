using System.Runtime.InteropServices;

namespace TimeTracker.Services;

/// <summary>
/// Ermittelt über die Win32-API, wie lange keine Maus-/Tastatureingabe mehr erfolgt ist.
/// Damit wird verhindert, dass Zeit gezählt wird, während der Nutzer eigentlich abwesend ist
/// (Fenster bleibt aktiv, aber es passiert nichts).
/// </summary>
public static class IdleTimeDetector
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    public static TimeSpan GetIdleTime()
    {
        var info = new LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>()
        };

        if (!GetLastInputInfo(ref info))
            return TimeSpan.Zero;

        var idleTicks = (uint)Environment.TickCount - info.dwTime;
        return TimeSpan.FromMilliseconds(idleTicks);
    }
}
