using System.Linq;
using System.Windows.Threading;

namespace TimeTracker.Services;

/// <summary>
/// Fragt in regelmäßigen Abständen das aktive Fenster ab und schreibt die vergangene Zeit
/// dem entsprechenden Prozess (inkl. Fenstertitel) in der Datenbank gut. Idle-Zeit wird
/// separat unter <see cref="CategoryMapper.IdleProcessName"/> verbucht statt verworfen,
/// damit sie im Report sichtbar bleibt. Löst <see cref="CategoryLimitExceeded"/> aus, wenn
/// ein in den Settings gesetztes Tageslimit einer Kategorie erreicht wird.
/// </summary>
public sealed class TrackingService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    // Limits nicht bei jedem Poll prüfen (spart DB-Zugriffe) - alle ~60s reicht völlig.
    private const int LimitCheckEveryNPolls = 12;

    private readonly UsageDatabase _database;
    private readonly SettingsService _settings;
    private readonly InputActivityTracker _inputActivity;
    private readonly DispatcherTimer _timer;
    private readonly Dispatcher _dispatcher;
    private int _pollCount;

    /// <summary>Ob der letzte Poll als "idle" (Nutzer abwesend) erkannt wurde.</summary>
    public bool IsIdle { get; private set; }

    /// <summary>Ob das Tracking gerade manuell pausiert ist (z. B. für private Zeit).</summary>
    public bool IsPaused { get; private set; }

    /// <summary>Wird ausgelöst, wenn eine Kategorie ihr Tageslimit erreicht (Kategorie, Limit in Minuten).</summary>
    public event Action<string, int>? CategoryLimitExceeded;

    /// <summary>Wird einmal täglich (siehe <see cref="AppSettings.DailySummaryHour"/>) mit einer kurzen Zusammenfassung ausgelöst.</summary>
    public event Action<string>? DailySummaryReady;

    public TrackingService(UsageDatabase database, SettingsService settings, InputActivityTracker inputActivity)
    {
        _database = database;
        _settings = settings;
        _inputActivity = inputActivity;
        _dispatcher = Dispatcher.CurrentDispatcher; // Konstruktor läuft auf dem UI-Thread (App.xaml.cs)
        _timer = new DispatcherTimer
        {
            Interval = PollInterval
        };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    /// <summary>Pausiert die Zeiterfassung, bis <see cref="Resume"/> aufgerufen wird. Der Timer läuft weiter,
    /// es wird nur nichts in die Datenbank geschrieben (z. B. während privater/sensibler Nutzung).</summary>
    public void Pause() => IsPaused = true;

    public void Resume() => IsPaused = false;

    /// <summary>
    /// Läuft auf dem UI-Thread (DispatcherTimer.Tick) - bewusst nur die schnellen Win32-Abfragen
    /// (Idle-Zeit, aktives Fenster, Aktivitäts-Zähler auslesen), keine Datenbankzugriffe. Die
    /// eigentlichen SQLite-Schreibvorgänge (und die selteneren, noch teureren Limit-/
    /// Tagesabschluss-Checks) laufen über <see cref="WritePollResultAsync"/> im Hintergrund,
    /// damit der UI-Thread nicht alle 5 Sekunden für mehrere Disk-I/Os blockiert (spürbar z. B.
    /// bei Virenscanner-Last oder einer großen usage_titles-Tabelle).
    /// </summary>
    private void Poll()
    {
        if (IsPaused)
            return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var pollSeconds = (int)PollInterval.TotalSeconds;
        var idleThreshold = TimeSpan.FromMinutes(Math.Max(1, _settings.Current.IdleThresholdMinutes));

        var (clicks, keystrokes, meters) = _inputActivity.ConsumeAndReset();
        IsIdle = IdleTimeDetector.GetIdleTime() >= idleThreshold;
        var active = IsIdle ? null : ActiveWindowTracker.GetActiveWindowInfo();

        _pollCount++;
        var checkExtras = !IsIdle && _pollCount % LimitCheckEveryNPolls == 0;

        _ = Task.Run(() => WritePollResultAsync(today, pollSeconds, clicks, keystrokes, meters, active, checkExtras));
    }

    private void WritePollResultAsync(
        DateOnly today, int pollSeconds, int clicks, int keystrokes, double meters,
        ActiveWindowInfo? active, bool checkExtras)
    {
        if (clicks > 0 || keystrokes > 0 || meters > 0)
            _database.AddActivity(today, clicks, keystrokes, meters);

        if (active is null)
        {
            // IsIdle war true (aktives Fenster wurde in Poll() erst gar nicht abgefragt).
            _database.AddSeconds(CategoryMapper.IdleProcessName, pollSeconds, today);
            return;
        }

        if (active.ProcessName is null)
            return;

        if (_settings.Current.ExcludedProcesses.Contains(active.ProcessName))
            return; // Nutzer hat diesen Prozess explizit von der Zeiterfassung ausgenommen.

        _database.AddSeconds(active.ProcessName, pollSeconds, today);
        if (active.Title is not null)
            _database.AddTitleSeconds(active.ProcessName, active.Title, pollSeconds, today);

        if (checkExtras)
        {
            CheckCategoryLimits(today);
            CheckDailySummary(today);
        }
    }

    private void CheckDailySummary(DateOnly today)
    {
        var settings = _settings.Current;
        if (!settings.DailySummaryEnabled)
            return;
        if (DateTime.Now.Hour < settings.DailySummaryHour)
            return;

        var todayText = today.ToString("yyyy-MM-dd");
        if (settings.LastDailySummaryDate == todayText)
            return; // heute schon verschickt

        var usage = _database.GetUsageForDate(today);
        var activeSeconds = usage.Where(e => e.ProcessName != CategoryMapper.IdleProcessName).Sum(e => e.Seconds);
        if (activeSeconds == 0)
            return; // noch kein Tag mit Aktivität, keine leere Zusammenfassung verschicken

        var topCategory = usage
            .Where(e => e.ProcessName != CategoryMapper.IdleProcessName)
            .GroupBy(e => CategoryMapper.GetCategory(e.ProcessName, settings.CategoryOverrides))
            .Select(g => (Category: g.Key, Seconds: g.Sum(e => e.Seconds)))
            .OrderByDescending(g => g.Seconds)
            .FirstOrDefault();

        var hours = activeSeconds / 3600;
        var minutes = activeSeconds % 3600 / 60;
        var message = topCategory.Category is null
            ? $"Heute aktiv: {hours} Std. {minutes} Min."
            : $"Heute aktiv: {hours} Std. {minutes} Min. – Top-Kategorie: {topCategory.Category} ({topCategory.Seconds / 60} Min.)";

        settings.LastDailySummaryDate = todayText;
        _settings.Save();

        // CheckDailySummary läuft jetzt im Hintergrund (siehe WritePollResultAsync) - Abonnenten
        // (App.xaml.cs zeigt eine Tray-Balloon-Notification) erwarten aber den UI-Thread, sonst
        // wirft die WPF-TaskbarIcon-Bibliothek eine "falscher Thread"-Exception.
        _dispatcher.BeginInvoke(() => DailySummaryReady?.Invoke(message));
    }

    private void CheckCategoryLimits(DateOnly today)
    {
        var settings = _settings.Current;
        if (settings.CategoryLimitMinutes.Count == 0)
            return;

        var todayUsage = _database.GetUsageForDate(today);
        var secondsByCategory = todayUsage
            .GroupBy(entry => CategoryMapper.GetCategory(entry.ProcessName, settings.CategoryOverrides))
            .ToDictionary(group => group.Key, group => group.Sum(entry => entry.Seconds));

        var todayText = today.ToString("yyyy-MM-dd");

        foreach (var (category, limitMinutes) in settings.CategoryLimitMinutes)
        {
            if (limitMinutes <= 0)
                continue;
            if (!secondsByCategory.TryGetValue(category, out var seconds) || seconds < limitMinutes * 60)
                continue;
            if (settings.LastLimitNotificationDate.TryGetValue(category, out var lastDate) && lastDate == todayText)
                continue; // heute schon benachrichtigt

            settings.LastLimitNotificationDate[category] = todayText;
            _settings.Save();

            // Siehe Kommentar in CheckDailySummary - auch hier zurück auf den UI-Thread marshalen.
            // (foreach-Schleifenvariablen sind pro Iteration gescopt, category ist im Lambda sicher.)
            _dispatcher.BeginInvoke(() => CategoryLimitExceeded?.Invoke(category, limitMinutes));
        }
    }
}
