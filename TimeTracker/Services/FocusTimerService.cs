using System.Windows.Threading;

namespace TimeTracker.Services;

/// <summary>
/// Simple Pomodoro-style focus/break timer, controllable via the tray menu, the overview and Ctrl+Alt+F.
/// Notifies via an event (App.xaml.cs turns it into a tray balloon notification).
/// </summary>
public sealed class FocusTimerService
{
    private readonly DispatcherTimer _timer = new();

    // Separate timer only for progress updates (tray tooltip, countdown in the overview) -
    // independent of the actual expiry timer so its interval does not have to be reset.
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool _isBreak;
    private DateTime _endTimeUtc;

    public bool IsRunning { get; private set; }

    /// <summary>Remaining time of the running timer, or null if none is running.</summary>
    public TimeSpan? Remaining => IsRunning ? _endTimeUtc - DateTime.UtcNow : null;

    /// <summary>Total duration of the running timer (for progress displays).</summary>
    public TimeSpan Duration { get; private set; }

    /// <summary>Whether the running timer is a break (instead of focus time). Only meaningful if <see cref="IsRunning"/>.</summary>
    public bool IsBreak => _isBreak;

    /// <summary>Raised with a short message meant for the user.</summary>
    public event Action<string>? Notify;

    /// <summary>A new focus or break session has started.</summary>
    public event Action? Started;

    /// <summary>Raised periodically while the timer runs (e.g. to update the tray tooltip).</summary>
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
        Notify?.Invoke($"Focus time started – {minutes} minutes. Good luck!");
    }

    public void StartBreak(int minutes)
    {
        _isBreak = true;
        BeginCountdown(minutes);
        Notify?.Invoke($"Break started – {minutes} minutes. Treat yourself to some time off.");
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
            ? "Break over – back to work!"
            : "Focus time over – time for a break!");
    }
}
