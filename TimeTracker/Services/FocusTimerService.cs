using System.Windows.Threading;

namespace TimeTracker.Services;

/// <summary>
/// Einfacher Pomodoro-artiger Fokus-/Pausen-Timer, steuerbar über das Tray-Menü.
/// Benachrichtigt per Event (App.xaml.cs zeigt daraus eine Tray-Balloon-Notification).
/// </summary>
public sealed class FocusTimerService
{
    private readonly DispatcherTimer _timer = new();

    // Separater, grober Timer nur für Fortschritts-Updates (z. B. Tray-Tooltip) - unabhängig
    // vom eigentlichen Ablauf-Timer, damit dessen Interval nicht ständig neu gesetzt werden muss.
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    private bool _isBreak;
    private DateTime _endTimeUtc;

    public bool IsRunning { get; private set; }

    /// <summary>Verbleibende Zeit des laufenden Timers, oder null wenn keiner läuft.</summary>
    public TimeSpan? Remaining => IsRunning ? _endTimeUtc - DateTime.UtcNow : null;

    /// <summary>Ob der laufende Timer eine Pause (statt Fokus-Zeit) ist. Nur aussagekräftig, wenn <see cref="IsRunning"/>.</summary>
    public bool IsBreak => _isBreak;

    /// <summary>Wird mit einer kurzen, für den Nutzer bestimmten Nachricht ausgelöst.</summary>
    public event Action<string>? Notify;

    /// <summary>Wird periodisch ausgelöst, solange der Timer läuft (z. B. um den Tray-Tooltip zu aktualisieren).</summary>
    public event Action? ProgressChanged;

    public FocusTimerService()
    {
        _timer.Tick += OnTick;
        _progressTimer.Tick += (_, _) => ProgressChanged?.Invoke();
    }

    public void StartFocus(int minutes = 25)
    {
        _isBreak = false;
        BeginCountdown(minutes);
        Notify?.Invoke($"Fokus-Zeit gestartet – {minutes} Minuten. Viel Erfolg!");
    }

    public void StartBreak(int minutes = 5)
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
        IsRunning = true;
        _timer.Start();
        _progressTimer.Start();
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
