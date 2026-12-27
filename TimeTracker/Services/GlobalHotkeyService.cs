using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TimeTracker.Services;

/// <summary>
/// Registers a single system-wide hotkey (works even when TimeTracker has no
/// visible window) via an invisible message-only window that receives WM_HOTKEY.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HWND_MESSAGE = -3;
    private const int HotkeyId = 0x4A45; // "JE" - arbitrary, only needs to be unique per process.

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _source;

    /// <summary>Whether the registration succeeded (can fail if the combination is already taken).</summary>
    public bool IsRegistered { get; }

    /// <summary>Raised when the hotkey is pressed.</summary>
    public event Action? Pressed;

    /// <param name="modifiers">Combination of MOD_ALT (0x1), MOD_CONTROL (0x2), MOD_SHIFT (0x4), MOD_WIN (0x8).</param>
    /// <param name="virtualKey">Virtual key code, e.g. 0x46 for 'F'.</param>
    public GlobalHotkeyService(uint modifiers, uint virtualKey)
    {
        var parameters = new HwndSourceParameters("TimeTrackerHotkeyWindow")
        {
            WindowStyle = 0,
            ParentWindow = new IntPtr(HWND_MESSAGE)
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        try
        {
            IsRegistered = RegisterHotKey(_source.Handle, HotkeyId, modifiers, virtualKey);
        }
        catch
        {
            IsRegistered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            Pressed?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (IsRegistered)
            UnregisterHotKey(_source.Handle, HotkeyId);
        _source.Dispose();
    }
}
