using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using TimeTracker.Dashboard;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;
using TimeTracker.UI.Views;

namespace TimeTracker.UI;

/// <summary>Seiten des Hauptfensters (für "direkt zu Seite X öffnen" aus Tray-Menü und Buttons).</summary>
public enum AppPage { Overview, Apps, Categories, Activity, Spotify, Settings }

/// <summary>
/// Aktionen, die an mehreren Stellen ausgelöst werden (Tray-Menü, Hauptfenster, Einstellungen) -
/// eine Implementierung statt verstreuter Kopien.
/// </summary>
public sealed class AppCommands
{
    private readonly IServiceProvider _services;
    private readonly DashboardServer _dashboard;
    private readonly BackupService _backup;
    private readonly WeeklyReportService _weeklyReport;
    private readonly SpotifyAuthService _spotifyAuth;
    private readonly SpotifyTrackingService _spotifyTracking;
    private readonly SettingsService _settings;
    private MainWindow? _mainWindow;

    public AppCommands(
        IServiceProvider services, DashboardServer dashboard, BackupService backup, WeeklyReportService weeklyReport,
        SpotifyAuthService spotifyAuth, SpotifyTrackingService spotifyTracking, SettingsService settings)
    {
        _services = services;
        _dashboard = dashboard;
        _backup = backup;
        _weeklyReport = weeklyReport;
        _spotifyAuth = spotifyAuth;
        _spotifyTracking = spotifyTracking;
        _settings = settings;
    }

    /// <summary>Kurze Rückmeldung als Tray-Benachrichtigung (von TrayController gesetzt).</summary>
    public event Action<string, string>? Notification;

    public void Notify(string title, string message) => Notification?.Invoke(title, message);

    public Window? MainWindowIfOpen => _mainWindow is { IsLoaded: true } ? _mainWindow : null;

    public void ShowMainWindow(AppPage? page = null)
    {
        if (_mainWindow is null || !_mainWindow.IsLoaded)
        {
            _mainWindow = _services.GetRequiredService<MainWindow>();
            _mainWindow.Closed += (_, _) => _mainWindow = null;
        }

        if (page is { } p)
            _services.GetRequiredService<ViewModels.MainViewModel>().Navigate(p);

        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    public void OpenDashboard()
    {
        try
        {
            _dashboard.Start();
            OpenExternal(_dashboard.Url);
        }
        catch (Exception ex)
        {
            ShowError($"Dashboard konnte nicht gestartet werden (Port {_dashboard.Port} belegt?): {ex.Message}");
        }
    }

    public void CreateWeeklyReport()
    {
        try
        {
            OpenExternal(_weeklyReport.GenerateNow());
        }
        catch (Exception ex)
        {
            ShowError($"Wochenbericht konnte nicht erstellt werden: {ex.Message}");
        }
    }

    public void BackupDatabaseInteractive()
    {
        var dialog = new SaveFileDialog
        {
            FileName = $"timetracker-backup-{DateTime.Now:yyyy-MM-dd}.db",
            Filter = "SQLite-Datenbank (*.db)|*.db",
            AddExtension = true,
        };
        if (dialog.ShowDialog(MainWindowIfOpen) != true)
            return;

        try
        {
            _backup.BackupTo(dialog.FileName);
            Notify("Sicherung abgeschlossen", Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            ShowError($"Sicherung fehlgeschlagen: {ex.Message}");
        }
    }

    public void OpenBackupFolder() => OpenExternal(_backup.BackupFolder);

    /// <summary>Spotify-Login im Browser. Liefert true bei Erfolg.</summary>
    public async Task<bool> ConnectSpotifyAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.Current.SpotifyClientId))
        {
            ShowInfo("Bitte zuerst in den Einstellungen eine Spotify-Client-ID eintragen.");
            return false;
        }

        try
        {
            if (!await _spotifyAuth.ConnectAsync())
            {
                ShowInfo("Der Spotify-Login wurde nicht abgeschlossen.");
                return false;
            }
            _spotifyTracking.Start();
            Notify("Spotify verbunden", "Gehörte Songs werden ab jetzt erfasst.");
            return true;
        }
        catch (Exception ex)
        {
            ShowError($"Spotify-Login fehlgeschlagen: {ex.Message}");
            return false;
        }
    }

    public void DisconnectSpotify()
    {
        _spotifyTracking.Stop();
        _spotifyAuth.Disconnect();
    }

    public static void OpenExternal(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });

    public void ShowError(string message) => Box(message, MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowInfo(string message) => Box(message, MessageBoxButton.OK, MessageBoxImage.Information);

    public bool Confirm(string message) =>
        Box(message, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private MessageBoxResult Box(string message, MessageBoxButton buttons, MessageBoxImage image) =>
        MainWindowIfOpen is { } owner
            ? System.Windows.MessageBox.Show(owner, message, "TimeTracker", buttons, image)
            : System.Windows.MessageBox.Show(message, "TimeTracker", buttons, image);
}
