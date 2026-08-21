using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TimeTracker.Services;

/// <summary>
/// Registriert einen einzelnen systemweiten Hotkey (funktioniert auch, wenn TimeTracker keine
/// sichtbaren Fenster hat) über ein unsichtbares Message-Only-Fenster, das WM_HOTKEY empfängt.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HWND_MESSAGE = -3;
    private const int HotkeyId = 0x4A45; // "JE" - beliebig, muss nur pro Prozess eindeutig sein.

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _source;

    /// <summary>Ob die Registrierung erfolgreich war (kann fehlschlagen, falls die Kombination bereits belegt ist).</summary>
    public bool IsRegistered { get; }

    /// <summary>Wird ausgelöst, wenn der Hotkey gedrückt wird.</summary>
    public event Action? Pressed;

    /// <param name="modifiers">Kombination aus MOD_ALT (0x1), MOD_CONTROL (0x2), MOD_SHIFT (0x4), MOD_WIN (0x8).</param>
    /// <param name="virtualKey">Virtueller Tastencode, z. B. 0x46 für 'F'.</param>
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
