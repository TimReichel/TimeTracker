using TimeTracker.Core;

namespace TimeTracker.Services;

/// <summary>
/// Gibt während einer laufenden Fokus-Session (nicht in der Pause) einen dezenten Hinweis, wenn eine
/// Anwendung aus einer ablenkenden Kategorie nach vorne kommt - einmal pro Anwendung und Session,
/// damit es ein Stupser bleibt und kein Dauerfeuer wird.
/// </summary>
public sealed class DistractionGuard
{
    private readonly SettingsService _settings;
    private readonly FocusTimerService _focus;
    private readonly HashSet<string> _warnedThisSession = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Hinweistext für eine Benachrichtigung. UI-Thread.</summary>
    public event Action<string>? Distracted;

    public DistractionGuard(SettingsService settings, FocusTimerService focus, TrackingService tracking)
    {
        _settings = settings;
        _focus = focus;
        _focus.Started += _warnedThisSession.Clear;
        tracking.WindowChanged += OnWindowChanged;
    }

    /// <summary>Die Anzahl der Hinweise in der laufenden bzw. letzten Fokus-Session.</summary>
    public int CountThisSession => _warnedThisSession.Count;

    private void OnWindowChanged(ActiveWindowInfo? window)
    {
        if (!_focus.IsRunning || _focus.IsBreak || window?.ProcessName is not { } process)
            return;

        var category = GetDistractionCategory(process, window.Title, _settings.Current);
        if (category is null || !_warnedThisSession.Add(process))
            return;

        var minutes = _focus.Remaining is { } remaining ? (int)Math.Ceiling(remaining.TotalMinutes) : 0;
        Distracted?.Invoke($"Fokus läuft noch {minutes} Min. – {process} zählt zu „{category}“.");
    }

    /// <summary>Die ablenkende Kategorie des Fensters (inkl. Titel-Regeln), oder null.</summary>
    public static string? GetDistractionCategory(string processName, string? title, AppSettings settings)
    {
        if (!settings.FocusDistractionHintEnabled || settings.FocusDistractionCategories.Count == 0)
            return null;

        var category = CategoryMapper.MatchTitleRule(title, settings.TitleCategoryRules)
                       ?? CategoryMapper.GetCategory(processName, settings.CategoryOverrides);
        return settings.FocusDistractionCategories.Contains(category) ? category : null;
    }
}
