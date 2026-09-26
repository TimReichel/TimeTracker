using System.Diagnostics;
using System.Windows.Threading;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>
/// Fragt alle 5 s das aktive Fenster ab und schreibt die vergangene Zeit dem Prozess (inkl.
/// Fenstertitel) gut. Idle-Zeit wird unter <see cref="CategoryMapper.IdleProcessName"/> verbucht
/// statt verworfen; läuft ein Anruf in einer Meeting-App, zählt die Zeit als Meeting. Führt die
/// Zeitleiste mit, meldet erreichte Tageslimits und -ziele, längere Abwesenheiten und einmal abends
/// eine Tageszusammenfassung.
///
/// Threading: Win32-Abfragen und alle Zugriffe auf die Einstellungen laufen auf dem UI-Thread
/// (DispatcherTimer); nur die SQLite-Zugriffe laufen im Hintergrund, damit der UI-Thread nicht
/// alle 5 s auf die Festplatte wartet.
/// </summary>
public sealed class TrackingService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    // Tatsächlich vergangene Zeit statt fixer 5 s verbuchen (ein blockierter UI-Thread verschluckt
    // sonst Ticks), aber nach oben begrenzen: nach Standby/Ruhezustand soll die Lücke nicht
    // nachträglich dem gerade aktiven Fenster gutgeschrieben werden.
    private static readonly TimeSpan MaxCreditedPerPoll = TimeSpan.FromSeconds(15);

    private const int ExtrasEveryNPolls = 12; // Limits/Ziele/Tagesabschluss ~ jede Minute prüfen

    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly InputActivityTracker _inputActivity;
    private readonly StatisticsService _statistics;
    private readonly SessionRecorder _sessions;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _sinceLastPoll = new();
    private readonly AwayTracker _away = new();
    private double _fractionalSeconds;
    private int _pollCount;

    public bool IsIdle { get; private set; }
    public bool IsPaused { get; private set; }

    /// <summary>Zuletzt erkanntes aktives Fenster (null bei Idle/Pause).</summary>
    public ActiveWindowInfo? CurrentWindow { get; private set; }

    /// <summary>Meeting-App, deren Anruf gerade läuft (Mikrofon in Benutzung), sonst null.</summary>
    public string? CurrentMeetingApp { get; private set; }

    /// <summary>Kategorie hat ihr Tageslimit erreicht (Kategorie, Limit in Minuten). UI-Thread.</summary>
    public event Action<string, int>? CategoryLimitExceeded;

    /// <summary>Kategorie hat ihr Tagesziel erreicht (Kategorie, Ziel in Minuten). UI-Thread.</summary>
    public event Action<string, int>? CategoryGoalReached;

    /// <summary>Tagesabschluss-Text, einmal pro Tag ab <see cref="AppSettings.DailySummaryHour"/>. UI-Thread.</summary>
    public event Action<string>? DailySummaryReady;

    /// <summary>Rückkehr nach einer Abwesenheit von mindestens <see cref="AppSettings.AwayPromptMinutes"/>. UI-Thread.</summary>
    public event Action<AwayPeriod>? AwayEnded;

    /// <summary>Anderes Fenster (Prozess oder Titel) im Vordergrund; null bei Idle/Pause. UI-Thread.</summary>
    public event Action<ActiveWindowInfo?>? WindowChanged;

    /// <summary>Pause/Fortsetzen, Wechsel aktiv/inaktiv oder Beginn/Ende eines Meetings.</summary>
    public event Action? StateChanged;

    public TrackingService(
        UsageDatabase database, SettingsService settings, InputActivityTracker inputActivity,
        StatisticsService statistics, SessionRecorder sessions)
    {
        _database = database;
        _settings = settings;
        _inputActivity = inputActivity;
        _statistics = statistics;
        _sessions = sessions;
        _timer = new DispatcherTimer { Interval = PollInterval };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start()
    {
        _sinceLastPoll.Restart();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void SetPaused(bool paused)
    {
        IsPaused = paused;
        SetWindow(null);
        _away.Reset();
        _sessions.Break();
        StateChanged?.Invoke();
    }

    private void Poll()
    {
        var now = DateTime.Now;
        var elapsed = _sinceLastPoll.Elapsed;
        _sinceLastPoll.Restart();
        var (clicks, keystrokes, meters) = _inputActivity.ConsumeAndReset();

        if (IsPaused)
            return;

        var credited = Math.Min(elapsed.TotalSeconds, MaxCreditedPerPoll.TotalSeconds) + _fractionalSeconds;
        var seconds = (int)credited;
        _fractionalSeconds = credited - seconds;

        var settings = _settings.Current;
        var wasIdle = IsIdle;
        var previousMeeting = CurrentMeetingApp;

        CurrentMeetingApp = settings.MeetingDetectionEnabled ? MeetingDetector.GetActiveMeetingApp(settings.MeetingApps) : null;
        // Wer im Meeting nur zuhört, tippt nichts - das ist trotzdem keine Abwesenheit.
        IsIdle = CurrentMeetingApp is null
                 && IdleTimeDetector.GetIdleTime() >= TimeSpan.FromMinutes(settings.IdleThresholdMinutes);

        var window = IsIdle ? null : ActiveWindowTracker.GetActiveWindowInfo();
        if (window?.ProcessName is { } name && settings.ExcludedProcesses.Contains(name))
            window = null; // explizit ausgenommen - weder als aktiv noch als inaktiv zählen
        SetWindow(window);

        if (IsIdle)
        {
            _away.AddIdle(now, seconds);
        }
        else if (_away.IsAway && _away.End(TimeSpan.FromMinutes(settings.AwayPromptMinutes)) is { } period)
        {
            AwayEnded?.Invoke(period);
        }

        if (wasIdle != IsIdle || previousMeeting != CurrentMeetingApp)
            StateChanged?.Invoke();

        // Was wird verbucht? Meeting schlägt Vordergrundfenster und Idle. Browser-Titel laufen vorher
        // durch den Datenschutz-Filter, damit nicht erlaubte Tab-Namen gar nicht erst in der DB landen.
        var (process, title) = CurrentMeetingApp is { } meeting ? (CategoryMapper.MeetingProcessName, meeting)
            : IsIdle ? (CategoryMapper.IdleProcessName, (string?)null)
            : window?.ProcessName is { } active ? (active, settings.FilterWindowTitle(active, window.Title))
            : ((string?)null, (string?)null);

        var today = DateOnly.FromDateTime(now);
        var checkExtras = process is not null && process != CategoryMapper.IdleProcessName && ++_pollCount % ExtrasEveryNPolls == 0;

        if (process is null)
            _sessions.Break();

        _ = Task.Run(() =>
        {
            try
            {
                if (clicks > 0 || keystrokes > 0 || meters > 0)
                    _database.AddActivity(today, clicks, keystrokes, meters);

                if (seconds <= 0 || process is null)
                    return;

                _database.AddSeconds(process, seconds, today);
                if (title is not null)
                    _database.AddTitleSeconds(process, title, seconds, today);
                _sessions.Record(now, seconds, process, title);

                if (checkExtras)
                {
                    // Dieselbe Kategorie-Logik (inkl. Titel-Regeln) wie Übersicht und Dashboard.
                    var categories = _statistics.GetCategories(today, today, includeIdle: false);
                    _timer.Dispatcher.BeginInvoke(() => EvaluateExtras(today, categories));
                }
            }
            catch
            {
                // z. B. DB kurz gesperrt (Backup, Virenscanner) - der nächste Poll schreibt weiter.
            }
        });
    }

    private void SetWindow(ActiveWindowInfo? window)
    {
        var changed = window?.ProcessName != CurrentWindow?.ProcessName || window?.Title != CurrentWindow?.Title;
        CurrentWindow = window;
        if (changed)
            WindowChanged?.Invoke(window);
    }

    /// <summary>Limits, Ziele und Tagesabschluss auswerten - auf dem UI-Thread, weil hier Einstellungen
    /// gelesen und geschrieben werden.</summary>
    private void EvaluateExtras(DateOnly today, List<CategoryUsage> categories)
    {
        var settings = _settings.Current;
        var todayText = Formatting.Iso(today);
        var byCategory = categories.ToDictionary(c => c.Name, c => c.Seconds, StringComparer.OrdinalIgnoreCase);

        foreach (var (category, limitMinutes) in settings.CategoryLimitMinutes.ToList())
        {
            if (limitMinutes <= 0 || byCategory.GetValueOrDefault(category) < limitMinutes * 60L)
                continue;
            if (settings.LastLimitNotificationDate.GetValueOrDefault(category) == todayText)
                continue;

            _settings.Update(s => s.LastLimitNotificationDate[category] = todayText);
            CategoryLimitExceeded?.Invoke(category, limitMinutes);
        }

        foreach (var (category, goalMinutes) in settings.CategoryGoalMinutes.ToList())
        {
            if (goalMinutes <= 0 || byCategory.GetValueOrDefault(category) < goalMinutes * 60L)
                continue;
            if (settings.LastGoalNotificationDate.GetValueOrDefault(category) == todayText)
                continue;

            _settings.Update(s => s.LastGoalNotificationDate[category] = todayText);
            CategoryGoalReached?.Invoke(category, goalMinutes);
        }

        if (!settings.DailySummaryEnabled || DateTime.Now.Hour < settings.DailySummaryHour
            || settings.LastDailySummaryDate == todayText)
            return;

        var activeSeconds = categories.Sum(c => c.Seconds);
        if (activeSeconds == 0)
            return;

        var top = categories[0]; // absteigend sortiert
        _settings.Update(s => s.LastDailySummaryDate = todayText);
        DailySummaryReady?.Invoke(
            $"Heute aktiv: {Formatting.Duration(activeSeconds)} – meiste Zeit: {top.Name} ({Formatting.DurationShort(top.Seconds)})");
    }
}
