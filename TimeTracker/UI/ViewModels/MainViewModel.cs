using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.UI.ViewModels;

/// <summary>Navigation, Statuszeile und periodisches Aktualisieren der sichtbaren Seite.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromSeconds(30);

    private readonly TrackingService _tracking;
    private readonly SpotifyTrackingService _spotify;
    private readonly AppCommands _commands;
    private readonly DispatcherTimer _refreshTimer;

    public MainViewModel(
        OverviewViewModel overview, TimelineViewModel timeline, AppsViewModel apps, CategoriesViewModel categories,
        ProjectsViewModel projects, ActivityViewModel activity, SpotifyViewModel spotify, SettingsViewModel settings,
        TrackingService tracking, SpotifyTrackingService spotifyTracking, ThemeService theme, AppCommands commands)
    {
        Pages = [overview, timeline, apps, categories, projects, activity, spotify];
        SettingsPage = settings;
        _tracking = tracking;
        _spotify = spotifyTracking;
        _commands = commands;
        _currentPage = overview;

        _refreshTimer = new DispatcherTimer { Interval = AutoRefreshInterval };
        _refreshTimer.Tick += (_, _) =>
        {
            UpdateStatus();
            if (CurrentPage.AutoRefresh)
                SafeRefresh(CurrentPage);
        };

        _tracking.StateChanged += UpdateStatus;
        _spotify.NowPlayingChanged += UpdateStatus;
        // Diagrammfarben hängen vom Theme ab - nach einem Wechsel neu aufbauen.
        theme.ThemeChanged += () => SafeRefresh(CurrentPage);
    }

    public IReadOnlyList<PageViewModel> Pages { get; }
    public PageViewModel SettingsPage { get; }

    [ObservableProperty] private PageViewModel _currentPage;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isPaused;

    /// <summary>Für die Navigationsliste: Einstellungen sind unten separat angeordnet.</summary>
    public PageViewModel? SelectedMainPage
    {
        get => CurrentPage == SettingsPage ? null : CurrentPage;
        set
        {
            if (value is not null)
                CurrentPage = value;
        }
    }

    /// <summary>Eigene (einelementige) Liste für den unten angeordneten Einstellungen-Eintrag.</summary>
    public IReadOnlyList<PageViewModel> SettingsPages => [SettingsPage];

    public PageViewModel? SelectedSettingsPage
    {
        get => CurrentPage == SettingsPage ? SettingsPage : null;
        set
        {
            if (value is not null)
                CurrentPage = value;
        }
    }

    partial void OnCurrentPageChanged(PageViewModel value)
    {
        OnPropertyChanged(nameof(SelectedMainPage));
        OnPropertyChanged(nameof(SelectedSettingsPage));
        SafeRefresh(value);
    }

    public void Navigate(AppPage page) =>
        CurrentPage = page == AppPage.Settings ? SettingsPage : Pages.First(p => p.Page == page);

    public void OnWindowShown()
    {
        UpdateStatus();
        SafeRefresh(CurrentPage);
        _refreshTimer.Start();
    }

    public void OnWindowClosed() => _refreshTimer.Stop();

    [RelayCommand]
    private void Refresh() => SafeRefresh(CurrentPage);

    [RelayCommand]
    private void TogglePause()
    {
        _tracking.SetPaused(!_tracking.IsPaused);
        UpdateStatus();
    }

    [RelayCommand]
    private void OpenDashboard() => _commands.OpenDashboard();

    private void UpdateStatus()
    {
        IsPaused = _tracking.IsPaused;
        StatusText = _tracking.IsPaused ? "Erfassung pausiert"
            : _tracking.CurrentMeetingApp is { } meeting ? $"Im Meeting ({meeting})"
            : _tracking.IsIdle ? "Inaktiv – keine Eingabe"
            : _tracking.CurrentWindow?.ProcessName is { } app ? $"Erfasst: {app}"
            : "Erfassung läuft";
        if (_spotify.NowPlaying is { } song)
            StatusText += $"   ·   ♪ {song.Track} – {song.Artist}";
    }

    private void SafeRefresh(PageViewModel page)
    {
        try
        {
            page.Refresh();
        }
        catch (Exception ex)
        {
            // Eine fehlerhafte Auswertung soll nicht die ganze App mitreißen.
            StatusText = $"Fehler beim Laden: {ex.Message}";
        }
    }
}
