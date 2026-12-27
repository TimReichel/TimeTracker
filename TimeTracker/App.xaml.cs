using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using TimeTracker.Core;
using TimeTracker.Dashboard;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;
using TimeTracker.Tray;
using TimeTracker.UI;
using TimeTracker.UI.ViewModels;
using TimeTracker.UI.Views;

namespace TimeTracker;

/// <summary>
/// Composition root: wires up all services, starts tracking in the background and shows the
/// tray icon. No window opens on startup.
/// </summary>
public partial class App : Application
{
    // Prevents two simultaneous instances (e.g. autostart + double-click) - otherwise duplicate
    // tray icons and time counted twice.
    private const string SingleInstanceMutexName = "TimeTracker-{6F1F6A6E-6E0E-4C7A-9A3F-8C7F6D9A2E11}";

    private Mutex? _singleInstance;
    private ServiceProvider? _services;
    private GlobalHotkeyService? _focusHotkey;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show("TimeTracker is already running (icon in the notification area of the taskbar).",
                "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
            _singleInstance = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;

        _services = ConfigureServices(new AppPaths());
        var services = _services;

        services.GetRequiredService<ThemeService>().Apply();

        var spotifyAuth = services.GetRequiredService<SpotifyAuthService>();
        if (spotifyAuth.IsConnected)
            services.GetRequiredService<SpotifyTrackingService>().Start();

        services.GetRequiredService<BackupService>().RunIfDue();
        services.GetRequiredService<WeeklyReportService>().RunIfDue();

        var tracking = services.GetRequiredService<TrackingService>();
        var tray = services.GetRequiredService<TrayController>();
        tracking.CategoryLimitExceeded += (category, minutes) =>
            tray.ShowBalloon("Daily limit reached", $"\"{category}\" reached {minutes} minutes today.");
        tracking.CategoryGoalReached += (category, minutes) =>
            tray.ShowBalloon("Daily goal reached 🎯", $"\"{category}\": {minutes} minutes done.");
        tracking.DailySummaryReady += message => tray.ShowBalloon("Daily summary", message);
        var commands = services.GetRequiredService<AppCommands>();
        tracking.AwayEnded += commands.ShowAwayPrompt;
        tracking.Start();

        var focus = services.GetRequiredService<FocusTimerService>();
        focus.Notify += message => tray.ShowBalloon("Focus timer", message);
        services.GetRequiredService<DistractionGuard>().Distracted += message => tray.ShowBalloon("Focus timer", message);

        // Ctrl+Alt+F: start/stop the focus timer without a window or tray menu.
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, VK_F = 0x46;
        _focusHotkey = new GlobalHotkeyService(MOD_ALT | MOD_CONTROL, VK_F);
        var settings = services.GetRequiredService<SettingsService>();
        _focusHotkey.Pressed += () =>
        {
            if (focus.IsRunning)
                focus.Stop();
            else
                focus.StartFocus(settings.Current.FocusMinutes);
        };

        tray.ExitRequested += ExitApplication;
        tray.Show();
    }

    /// <summary>All services; public so the UI can be built with a test data folder.</summary>
    public static ServiceProvider ConfigureServices(AppPaths paths)
    {
        var services = new ServiceCollection();

        services.AddSingleton(paths);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => new UsageDatabase(paths.Database));
        services.AddSingleton(_ => new SettingsService(paths.Settings));
        services.AddSingleton<StatisticsService>();
        services.AddSingleton<InputActivityTracker>();
        services.AddSingleton<SessionRecorder>();
        services.AddSingleton<TrackingService>();
        services.AddSingleton<DistractionGuard>();
        services.AddSingleton<ReviewService>();
        services.AddSingleton<FocusTimerService>();
        services.AddSingleton<SpotifyAuthService>();
        services.AddSingleton<SpotifyMetadataService>(sp => new SpotifyMetadataService(sp.GetRequiredService<UsageDatabase>()));
        services.AddSingleton<SpotifyTrackingService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<WeeklyReportService>();
        services.AddSingleton(sp => new DashboardApi(
            sp.GetRequiredService<StatisticsService>(),
            sp.GetRequiredService<SpotifyAuthService>(),
            sp.GetRequiredService<SpotifyTrackingService>(),
            sp.GetRequiredService<TrackingService>(),
            sp.GetRequiredService<ReviewService>()));
        services.AddSingleton<DashboardServer>();

        services.AddSingleton<ThemeService>();
        services.AddSingleton<ChartFactory>();
        services.AddSingleton<AppCommands>();
        services.AddSingleton<TrayController>();

        services.AddSingleton<OverviewViewModel>();
        services.AddSingleton<TimelineViewModel>();
        services.AddSingleton<ProjectsViewModel>();
        services.AddSingleton<AppsViewModel>();
        services.AddSingleton<CategoriesViewModel>();
        services.AddSingleton<ActivityViewModel>();
        services.AddSingleton<SpotifyViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<MainWindow>();

        return services.BuildServiceProvider();
    }

    /// <summary>An error in the UI must not end the background service.</summary>
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        MessageBox.Show($"Unexpected error: {e.Exception.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private void ExitApplication()
    {
        if (_services is not null)
        {
            _services.GetRequiredService<TrackingService>().Stop();
            _services.GetRequiredService<SpotifyTrackingService>().Stop();
        }
        _focusHotkey?.Dispose();
        _services?.Dispose(); // tray icon, dashboard server, input hooks (IDisposable singletons)
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        Shutdown();
    }
}
