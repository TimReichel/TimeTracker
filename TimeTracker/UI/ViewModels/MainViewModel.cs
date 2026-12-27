using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.UI.ViewModels;

/// <summary>Navigation, status line and periodic refresh of the visible page.</summary>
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
        // Chart colours depend on the theme - rebuild after a change.
        theme.ThemeChanged += () => SafeRefresh(CurrentPage);
    }

    public IReadOnlyList<PageViewModel> Pages { get; }
    public PageViewModel SettingsPage { get; }

    [ObservableProperty] private PageViewModel _currentPage;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isPaused;

    /// <summary>For the navigation list: settings are placed separately at the bottom.</summary>
    public PageViewModel? SelectedMainPage
    {
        get => CurrentPage == SettingsPage ? null : CurrentPage;
        set
        {
            if (value is not null)
                CurrentPage = value;
        }
    }

    /// <summary>Separate (single-item) list for the settings entry at the bottom.</summary>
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
        StatusText = _tracking.IsPaused ? "Tracking paused"
            : _tracking.CurrentMeetingApp is { } meeting ? $"In a meeting ({meeting})"
            : _tracking.IsIdle ? "Idle – no input"
            : _tracking.CurrentWindow?.ProcessName is { } app ? $"Tracking: {app}"
            : "Tracking running";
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
            // A faulty analysis must not take the whole app down.
            StatusText = $"Error while loading: {ex.Message}";
        }
    }
}
