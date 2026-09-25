using System.Windows.Threading;

namespace TimeTracker.Services;

/// <summary>
/// Einfacher Pomodoro-artiger Fokus-/Pausen-Timer, steuerbar über Tray-Menü, Übersicht und Strg+Alt+F.
/// Benachrichtigt per Event (App.xaml.cs zeigt daraus eine Tray-Balloon-Notification).
/// </summary>
public sealed class FocusTimerService
{
    private readonly DispatcherTimer _timer = new();

    // Separater Timer nur für Fortschritts-Updates (Tray-Tooltip, Countdown in der Übersicht) -
    // unabhängig vom eigentlichen Ablauf-Timer, damit dessen Interval nicht neu gesetzt werden muss.
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool _isBreak;
    private DateTime _endTimeUtc;

    public bool IsRunning { get; private set; }

    /// <summary>Verbleibende Zeit des laufenden Timers, oder null wenn keiner läuft.</summary>
    public TimeSpan? Remaining => IsRunning ? _endTimeUtc - DateTime.UtcNow : null;

    /// <summary>Gesamtdauer des laufenden Timers (für Fortschrittsanzeigen).</summary>
    public TimeSpan Duration { get; private set; }

    /// <summary>Ob der laufende Timer eine Pause (statt Fokus-Zeit) ist. Nur aussagekräftig, wenn <see cref="IsRunning"/>.</summary>
    public bool IsBreak => _isBreak;

    /// <summary>Wird mit einer kurzen, für den Nutzer bestimmten Nachricht ausgelöst.</summary>
    public event Action<string>? Notify;

    /// <summary>Eine neue Fokus- oder Pausen-Session hat begonnen.</summary>
    public event Action? Started;

    /// <summary>Wird periodisch ausgelöst, solange der Timer läuft (z. B. um den Tray-Tooltip zu aktualisieren).</summary>
    public event Action? ProgressChanged;

    public FocusTimerService()
    {
        _timer.Tick += OnTick;
        _progressTimer.Tick += (_, _) => ProgressChanged?.Invoke();
    }

    public void StartFocus(int minutes)
    {
        _isBreak = false;
        BeginCountdown(minutes);
        Notify?.Invoke($"Fokus-Zeit gestartet – {minutes} Minuten. Viel Erfolg!");
    }

    public void StartBreak(int minutes)
    {
        _isBreak = true;
        BeginCountdown(minutes);
        Notify?.Invoke($"Pause gestartet – {minutes} Minuten. Gönn dir eine Auszeit.");
    }

    public void Stop()
    {
        _timer.Stop();
        _progressTimer.Stop();
        IsRunning = false;
        ProgressChanged?.Invoke();
    }

    private void BeginCountdown(int minutes)
    {
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMinutes(minutes);
        _endTimeUtc = DateTime.UtcNow.AddMinutes(minutes);
        Duration = TimeSpan.FromMinutes(minutes);
        IsRunning = true;
        _timer.Start();
        _progressTimer.Start();
        Started?.Invoke();
        ProgressChanged?.Invoke();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _timer.Stop();
        _progressTimer.Stop();
        IsRunning = false;
        ProgressChanged?.Invoke();
        Notify?.Invoke(_isBreak
            ? "Pause vorbei – zurück an die Arbeit!"
            : "Fokus-Zeit beendet – Zeit für eine Pause!");
    }
}
