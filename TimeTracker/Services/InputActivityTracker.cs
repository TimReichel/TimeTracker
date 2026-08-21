using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TimeTracker.Services;

/// <summary>
/// Zählt Mausklicks, zurückgelegte Mausdistanz und Tastenanschläge über globale Low-Level-Hooks,
/// als "Aktivitätsnachweis" zusätzlich zur reinen Fenster-Zeiterfassung.
///
/// WICHTIG (Datenschutz): Es wird bewusst NICHT protokolliert, welche Taste gedrückt oder wohin
/// geklickt wurde - die Hook-Callbacks lesen keinen Tasten-/Zeichencode aus und schreiben nichts
/// dergleichen weg, sie erhöhen lediglich einen Zähler. Es gibt also keine Erfassung von
/// Tasteninhalten (kein Keylogging) - nur Aggregatzahlen (Anzahl Klicks/Anschläge, Distanz in Pixeln).
/// </summary>
public sealed class InputActivityTracker : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>
    /// Grobe Schätzung ("Mausmeter"), keine physische Messung: nutzt die System-DPI (Windows 10+)
    /// statt einer festen Annahme. Multi-Monitor-Setups mit unterschiedlicher DPI pro Bildschirm
    /// werden weiterhin nicht einzeln berücksichtigt (es zählt die System-weite DPI).
    /// </summary>
    private static double PixelsPerMeter
    {
        get
        {
            try
            {
                var dpi = GetDpiForSystem();
                return (dpi > 0 ? dpi : 96.0) / 0.0254;
            }
            catch
            {
                return 96.0 / 0.0254; // Fallback für ältere Windows-Versionen ohne diese API.
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public Point Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    // Referenzen auf die Delegates müssen gehalten werden, sonst räumt der GC sie weg,
    // während der Hook noch aktiv ist -> Absturz beim nächsten Tastendruck/Klick.
    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private long _clickCount;
    private long _keystrokeCount;
    private double _distancePixels;
    private Point? _lastPoint;
    private readonly object _distanceLock = new();

    /// <summary>Ob die Hooks erfolgreich installiert werden konnten.</summary>
    public bool IsActive { get; private set; }

    public InputActivityTracker()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;

        try
        {
            using var currentProcess = Process.GetCurrentProcess();
            var moduleHandle = GetModuleHandle(currentProcess.MainModule?.ModuleName);

            _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
            IsActive = _keyboardHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;
        }
        catch
        {
            // Falls die Hooks aus irgendeinem Grund nicht installiert werden können (z. B.
            // Gruppenrichtlinie), läuft der Rest der App unbeeinträchtigt weiter - es gibt
            // dann eben keine Aktivitäts-Statistik.
            IsActive = false;
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
        {
            Interlocked.Increment(ref _keystrokeCount);
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = wParam.ToInt32();
            if (message is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN)
            {
                Interlocked.Increment(ref _clickCount);
            }
            else if (message == WM_MOUSEMOVE)
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                lock (_distanceLock)
                {
                    if (_lastPoint is { } last)
                    {
                        var dx = data.Pt.X - last.X;
                        var dy = data.Pt.Y - last.Y;
                        _distancePixels += Math.Sqrt(dx * dx + dy * dy);
                    }

                    _lastPoint = data.Pt;
                }
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>
    /// Liest die seit dem letzten Aufruf akkumulierten Werte aus und setzt sie zurück
    /// (wird von <see cref="TrackingService"/> periodisch abgerufen und in die DB geschrieben).
    /// </summary>
    public (int Clicks, int Keystrokes, double DistanceMeters) ConsumeAndReset()
    {
        var clicks = (int)Interlocked.Exchange(ref _clickCount, 0);
        var keystrokes = (int)Interlocked.Exchange(ref _keystrokeCount, 0);

        double distancePixels;
        lock (_distanceLock)
        {
            distancePixels = _distancePixels;
            _distancePixels = 0;
        }

        return (clicks, keystrokes, distancePixels / PixelsPerMeter);
    }

    public void Dispose()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }
}
