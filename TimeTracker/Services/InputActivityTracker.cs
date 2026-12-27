using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TimeTracker.Services;

/// <summary>
/// Counts mouse clicks, mouse distance travelled and keystrokes via global low-level hooks,
/// as "proof of activity" in addition to the plain window time tracking.
///
/// IMPORTANT (privacy): it is deliberately NOT recorded which key was pressed or where
/// was clicked - the hook callbacks read no key or character code and write nothing
/// of the kind, they merely increment a counter. So there is no recording of
/// key contents (no keylogging) - only aggregate numbers (number of clicks/keystrokes, distance in pixels).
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
    /// Rough estimate ("mouse meters"), not a physical measurement: uses the system DPI (Windows 10+)
    /// instead of a fixed assumption. Multi-monitor setups with different DPI per screen
    /// are still not handled individually (the system-wide DPI counts).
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
                return 96.0 / 0.0254; // Fallback for older Windows versions without this API.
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

    // References to the delegates must be kept, otherwise the GC collects them
    // while the hook is still active -> crash on the next key press/click.
    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private long _clickCount;
    private long _keystrokeCount;
    private double _distancePixels;
    private Point? _lastPoint;
    private readonly object _distanceLock = new();

    /// <summary>Whether the hooks could be installed successfully.</summary>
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
            // If the hooks cannot be installed for some reason (e.g.
            // group policy), the rest of the app keeps running unaffected - there is
            // simply no activity statistics then.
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
    /// Reads the values accumulated since the last call and resets them
    /// (fetched periodically by <see cref="TrackingService"/> and written to the DB).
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
