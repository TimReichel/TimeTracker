using System.Diagnostics;
using System.Windows.Threading;
using TimeTracker.Core;
using TimeTracker.Data;

namespace TimeTracker.Services;

/// <summary>
/// Polls the active window every 5 s and credits the elapsed time to the process (incl.
/// window title). Idle time is recorded under <see cref="CategoryMapper.IdleProcessName"/>
/// instead of being discarded; while a call runs in a meeting app, the time counts as a meeting. Keeps the
/// timeline, reports reached daily limits and goals, longer absences and, once in the evening,
/// a daily summary.
///
/// Threading: Win32 queries and all access to the settings run on the UI thread
/// (DispatcherTimer); only the SQLite access runs in the background so the UI thread does not
/// wait for the disk every 5 s.
/// </summary>
public sealed class TrackingService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    // Record the actually elapsed time instead of a fixed 5 s (a blocked UI thread would otherwise
    // swallow ticks), but cap it: after standby/hibernation the gap must not
    // be credited to the currently active window afterwards.
    private static readonly TimeSpan MaxCreditedPerPoll = TimeSpan.FromSeconds(15);

    private const int ExtrasEveryNPolls = 12; // check limits/goals/daily summary about once a minute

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

    /// <summary>Most recently detected active window (null when idle/paused).</summary>
    public ActiveWindowInfo? CurrentWindow { get; private set; }

    /// <summary>Meeting app whose call is currently running (microphone in use), otherwise null.</summary>
    public string? CurrentMeetingApp { get; private set; }

    /// <summary>A category reached its daily limit (category, limit in minutes). UI thread.</summary>
    public event Action<string, int>? CategoryLimitExceeded;

    /// <summary>A category reached its daily goal (category, goal in minutes). UI thread.</summary>
    public event Action<string, int>? CategoryGoalReached;

    /// <summary>Daily summary text, once per day from <see cref="AppSettings.DailySummaryHour"/>. UI thread.</summary>
    public event Action<string>? DailySummaryReady;

    /// <summary>Return after an absence of at least <see cref="AppSettings.AwayPromptMinutes"/>. UI thread.</summary>
    public event Action<AwayPeriod>? AwayEnded;

    /// <summary>Another window (process or title) in the foreground; null when idle/paused. UI thread.</summary>
    public event Action<ActiveWindowInfo?>? WindowChanged;

    /// <summary>Pause/resume, switch between active/idle or start/end of a meeting.</summary>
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
        // Someone only listening in a meeting types nothing - that is still not an absence.
        IsIdle = CurrentMeetingApp is null
                 && IdleTimeDetector.GetIdleTime() >= TimeSpan.FromMinutes(settings.IdleThresholdMinutes);

        var window = IsIdle ? null : ActiveWindowTracker.GetActiveWindowInfo();
        if (window?.ProcessName is { } name && settings.ExcludedProcesses.Contains(name))
            window = null; // explicitly excluded - count neither as active nor as idle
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

        // What gets recorded? A meeting beats the foreground window and idle. Browser titles first go
        // through the privacy filter so disallowed tab names never end up in the DB.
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
                    // The same category logic (incl. title rules) as the overview and the dashboard.
                    var categories = _statistics.GetCategories(today, today, includeIdle: false);
                    _timer.Dispatcher.BeginInvoke(() => EvaluateExtras(today, categories));
                }
            }
            catch
            {
                // e.g. DB briefly locked (backup, virus scanner) - the next poll keeps writing.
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

    /// <summary>Evaluate limits, goals and the daily summary - on the UI thread because settings
    /// are read and written here.</summary>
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

        var top = categories[0]; // sorted descending
        _settings.Update(s => s.LastDailySummaryDate = todayText);
        DailySummaryReady?.Invoke(
            $"Active today: {Formatting.Duration(activeSeconds)} – most time: {top.Name} ({Formatting.DurationShort(top.Seconds)})");
    }
}
