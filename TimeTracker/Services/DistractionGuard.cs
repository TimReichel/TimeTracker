using TimeTracker.Core;

namespace TimeTracker.Services;

/// <summary>
/// During a running focus session (not during a break), gives a subtle hint when an
/// application from a distracting category comes to the front - once per application and session,
/// so it stays a nudge and does not turn into constant nagging.
/// </summary>
public sealed class DistractionGuard
{
    private readonly SettingsService _settings;
    private readonly FocusTimerService _focus;
    private readonly HashSet<string> _warnedThisSession = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Hint text for a notification. UI thread.</summary>
    public event Action<string>? Distracted;

    public DistractionGuard(SettingsService settings, FocusTimerService focus, TrackingService tracking)
    {
        _settings = settings;
        _focus = focus;
        _focus.Started += _warnedThisSession.Clear;
        tracking.WindowChanged += OnWindowChanged;
    }

    /// <summary>The number of hints in the current or last focus session.</summary>
    public int CountThisSession => _warnedThisSession.Count;

    private void OnWindowChanged(ActiveWindowInfo? window)
    {
        if (!_focus.IsRunning || _focus.IsBreak || window?.ProcessName is not { } process)
            return;

        var category = GetDistractionCategory(process, window.Title, _settings.Current);
        if (category is null || !_warnedThisSession.Add(process))
            return;

        var minutes = _focus.Remaining is { } remaining ? (int)Math.Ceiling(remaining.TotalMinutes) : 0;
        Distracted?.Invoke($"Focus still running for {minutes} min – {process} counts as \"{category}\".");
    }

    /// <summary>The distracting category of the window (incl. title rules), or null.</summary>
    public static string? GetDistractionCategory(string processName, string? title, AppSettings settings)
    {
        if (!settings.FocusDistractionHintEnabled || settings.FocusDistractionCategories.Count == 0)
            return null;

        var category = CategoryMapper.MatchTitleRule(title, settings.TitleCategoryRules)
                       ?? CategoryMapper.GetCategory(processName, settings.CategoryOverrides);
        return settings.FocusDistractionCategories.Contains(category) ? category : null;
    }
}
