using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using TimeTracker.Services;

namespace TimeTracker;

/// <summary>
/// Startet den Tracking-Hintergrunddienst und verwaltet das Tray-Icon.
/// Kein sichtbares Fenster beim Start — der Report wird über das Tray-Menü geöffnet.
/// </summary>
public partial class App : Application
{
    // Verhindert, dass die App (z. B. durch Doppelklick + Autostart gleichzeitig) zweimal läuft -
    // sonst gäbe es zwei Tray-Icons und doppelt gezählte Tracking-Zeit.
    private const string SingleInstanceMutexName = "TimeTracker-{6F1F6A6E-6E0E-4C7A-9A3F-8C7F6D9A2E11}";
    private System.Threading.Mutex? _singleInstanceMutex;

    private TaskbarIcon? _trayIcon;
    private UsageDatabase? _database;
    private SettingsService? _settingsService;
    private TrackingService? _trackingService;
    private InputActivityTracker? _inputActivityTracker;
    private GlobalHotkeyService? _focusHotkey;
    private FocusTimerService? _focusTimerService;
    private DashboardServer? _dashboardServer;
    private SpotifyAuthService? _spotifyAuth;
    private SpotifyTrackingService? _spotifyTracking;
    private MainWindow? _mainWindow;
    private MenuItem? _autostartMenuItem;
    private MenuItem? _pauseMenuItem;
    private MenuItem? _spotifyMenuItem;
    private System.Drawing.Icon? _baseTrayIcon;
    private bool _iconShowsFocusBadge;
    private IntPtr _badgeIconHandle;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new System.Threading.Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "TimeTracker läuft bereits im Hintergrund (siehe Tray-Symbol unten rechts).",
                "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _database = new UsageDatabase();
        _settingsService = new SettingsService();

        _spotifyAuth = new SpotifyAuthService(_settingsService);
        _spotifyTracking = new SpotifyTrackingService(_spotifyAuth, _database);
        _spotifyTracking.NowPlayingChanged += UpdateTrayTooltip;
        if (_spotifyAuth.IsConnected)
            _spotifyTracking.Start();

        _dashboardServer = new DashboardServer(_database, _settingsService, _spotifyTracking);

        RunAutomaticWeeklyBackup();
        new WeeklyReportService(_database, _settingsService).RunIfDue();

        _inputActivityTracker = new InputActivityTracker();
        _trackingService = new TrackingService(_database, _settingsService, _inputActivityTracker);
        _trackingService.CategoryLimitExceeded += OnCategoryLimitExceeded;
        _trackingService.DailySummaryReady += message => ShowBalloon("Tagesabschluss", message);
        _trackingService.Start();

        _focusTimerService = new FocusTimerService();
        _focusTimerService.Notify += message => ShowBalloon("TimeTracker", message);
        _focusTimerService.ProgressChanged += UpdateTrayTooltip;

        // Strg+Alt+F: Fokus-Timer starten/stoppen, ohne übers Tray-Menü zu müssen.
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, VK_F = 0x46;
        _focusHotkey = new GlobalHotkeyService(MOD_ALT | MOD_CONTROL, VK_F);
        _focusHotkey.Pressed += () =>
        {
            if (_focusTimerService.IsRunning)
                _focusTimerService.Stop();
            else
                _focusTimerService.StartFocus(25);
        };

        SetupTrayIcon();
    }

    private void SetupTrayIcon()
    {
        var contextMenu = new ContextMenu();

        var showItem = new MenuItem { Header = "Report anzeigen" };
        showItem.Click += (_, _) => ShowReportWindow();
        contextMenu.Items.Add(showItem);

        var dashboardItem = new MenuItem { Header = "Dashboard im Browser öffnen" };
        dashboardItem.Click += (_, _) => OpenDashboard();
        contextMenu.Items.Add(dashboardItem);

        var settingsItem = new MenuItem { Header = "Einstellungen …" };
        settingsItem.Click += (_, _) => ShowSettingsWindow();
        contextMenu.Items.Add(settingsItem);

        contextMenu.Items.Add(new Separator());

        _pauseMenuItem = new MenuItem { Header = "Tracking pausieren", IsCheckable = true };
        _pauseMenuItem.Click += (_, _) =>
        {
            if (_pauseMenuItem.IsChecked)
                _trackingService?.Pause();
            else
                _trackingService?.Resume();
            UpdateTrayTooltip();
        };
        contextMenu.Items.Add(_pauseMenuItem);

        contextMenu.Items.Add(new Separator());

        var focusMenu = new MenuItem { Header = "Fokus-Timer" };
        var focusStart = new MenuItem { Header = "25 Min. Fokus starten" };
        focusStart.Click += (_, _) => _focusTimerService?.StartFocus(25);
        var breakStart = new MenuItem { Header = "5 Min. Pause starten" };
        breakStart.Click += (_, _) => _focusTimerService?.StartBreak(5);
        var focusStop = new MenuItem { Header = "Timer stoppen" };
        focusStop.Click += (_, _) => _focusTimerService?.Stop();
        focusMenu.Items.Add(focusStart);
        focusMenu.Items.Add(breakStart);
        focusMenu.Items.Add(focusStop);
        contextMenu.Items.Add(focusMenu);

        contextMenu.Items.Add(new Separator());

        _autostartMenuItem = new MenuItem
        {
            Header = "Mit Windows starten",
            IsCheckable = true,
            IsChecked = AutostartManager.IsEnabled()
        };
        _autostartMenuItem.Click += (_, _) =>
        {
            if (_autostartMenuItem.IsChecked && IsRunningFromBuildOutputFolder())
            {
                var proceed = MessageBox.Show(
                    "Diese TimeTracker.exe liegt in einem bin\\Debug- oder bin\\Release-Ordner "
                    + "(also einem Build-Zwischenstand, kein veröffentlichtes Programm). Der Autostart-Eintrag "
                    + "zeigt genau auf diese Datei - nach einem Neubau/Löschen des Ordners funktioniert er nicht mehr.\n\n"
                    + "Für einen stabilen Autostart empfiehlt sich \"dotnet publish\" in einen festen Ordner.\n\n"
                    + "Trotzdem mit diesem Pfad fortfahren?",
                    "TimeTracker", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (proceed != MessageBoxResult.Yes)
                {
                    _autostartMenuItem.IsChecked = false;
                    return;
                }
            }

            try
            {
                AutostartManager.SetEnabled(_autostartMenuItem.IsChecked);
            }
            catch (Exception ex)
            {
                // Kann z. B. an einer Gruppenrichtlinie scheitern, die Schreibzugriff auf den
                // Run-Key verbietet - darf die App nicht mitreißen (unbehandelte Exceptions auf
                // dem UI-Thread beenden den ganzen Hintergrunddienst).
                MessageBox.Show(
                    $"Autostart konnte nicht geändert werden: {ex.Message}",
                    "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
                _autostartMenuItem.IsChecked = AutostartManager.IsEnabled();
            }

            UpdateTrayTooltip();
        };
        contextMenu.Items.Add(_autostartMenuItem);

        var backupItem = new MenuItem { Header = "Datenbank sichern …" };
        backupItem.Click += (_, _) => BackupDatabase();
        contextMenu.Items.Add(backupItem);

        var reportItem = new MenuItem { Header = "Wochenbericht erstellen & öffnen" };
        reportItem.Click += (_, _) => CreateAndOpenWeeklyReport();
        contextMenu.Items.Add(reportItem);

        contextMenu.Items.Add(new Separator());

        _spotifyMenuItem = new MenuItem();
        _spotifyMenuItem.Click += async (_, _) => await OnSpotifyMenuClickAsync();
        contextMenu.Items.Add(_spotifyMenuItem);
        UpdateSpotifyMenuItem();

        contextMenu.Items.Add(new Separator());

        var exitItem = new MenuItem { Header = "Beenden" };
        exitItem.Click += (_, _) => ExitApplication();
        contextMenu.Items.Add(exitItem);

        _baseTrayIcon = LoadTrayIcon();
        _trayIcon = new TaskbarIcon
        {
            Icon = _baseTrayIcon,
            ContextMenu = contextMenu
        };
        _trayIcon.TrayLeftMouseUp += (_, _) => ShowReportWindow();

        UpdateTrayTooltip();
    }

    private static bool IsRunningFromBuildOutputFolder()
    {
        var path = Environment.ProcessPath ?? "";
        return path.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon is null)
            return;

        var autostartStatus = AutostartManager.IsEnabled() ? "an" : "aus";
        var pausedSuffix = _trackingService?.IsPaused == true ? " – PAUSIERT" : "";
        var focusSuffix = "";
        var focusActive = false;
        var isBreak = false;
        if (_focusTimerService?.Remaining is { } remaining && remaining > TimeSpan.Zero)
        {
            focusActive = true;
            isBreak = _focusTimerService.IsBreak;
            var kind = isBreak ? "Pause" : "Fokus";
            focusSuffix = $" – {kind}: noch {(int)remaining.TotalMinutes + 1} Min.";
        }

        var nowPlayingSuffix = "";
        if (_spotifyTracking?.NowPlaying is { } nowPlaying)
        {
            var text = $"{nowPlaying.Track} – {nowPlaying.Artist}";
            if (text.Length > 60)
                text = text[..57] + "...";
            nowPlayingSuffix = $"\n🎵 {text}";
        }

        // Shell_NotifyIcon begrenzt den Tooltip auf 128 Zeichen - defensiv kürzen, damit
        // Windows den Text nicht selbst irgendwo hart abschneidet.
        var tooltip = $"TimeTracker – läuft im Hintergrund (Autostart: {autostartStatus}){pausedSuffix}{focusSuffix}{nowPlayingSuffix}";
        if (tooltip.Length > 127)
            tooltip = tooltip[..124] + "...";
        _trayIcon.ToolTipText = tooltip;
        UpdateTrayIconBadge(focusActive, isBreak);
    }

    /// <summary>Überlagert das Tray-Icon mit einem kleinen farbigen Punkt, solange ein Fokus-/Pausen-Timer läuft.</summary>
    private void UpdateTrayIconBadge(bool focusActive, bool isBreak)
    {
        if (_trayIcon is null || _baseTrayIcon is null)
            return;

        if (!focusActive)
        {
            if (_iconShowsFocusBadge)
            {
                _trayIcon.Icon = _baseTrayIcon;
                _iconShowsFocusBadge = false;

                if (_badgeIconHandle != IntPtr.Zero)
                {
                    DestroyIcon(_badgeIconHandle);
                    _badgeIconHandle = IntPtr.Zero;
                }
            }
            return;
        }

        using var baseBitmap = _baseTrayIcon.ToBitmap();
        using var badgeBitmap = new System.Drawing.Bitmap(baseBitmap.Width, baseBitmap.Height);
        using (var graphics = System.Drawing.Graphics.FromImage(badgeBitmap))
        {
            graphics.DrawImage(baseBitmap, 0, 0);
            var color = isBreak ? System.Drawing.Color.DodgerBlue : System.Drawing.Color.OrangeRed;
            using var brush = new System.Drawing.SolidBrush(color);
            var badgeSize = baseBitmap.Width / 2;
            graphics.FillEllipse(brush, baseBitmap.Width - badgeSize, baseBitmap.Height - badgeSize, badgeSize, badgeSize);
        }

        // Das alte Badge-Handle erst NACH dem Zuweisen des neuen Icons zerstören (nicht sofort) -
        // TaskbarIcon könnte das HICON noch für einen Neuzeichen-Vorgang referenzieren.
        var previousHandle = _badgeIconHandle;
        _badgeIconHandle = badgeBitmap.GetHicon();
        _trayIcon.Icon = System.Drawing.Icon.FromHandle(_badgeIconHandle);
        _iconShowsFocusBadge = true;

        if (previousHandle != IntPtr.Zero)
            DestroyIcon(previousHandle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private void OnCategoryLimitExceeded(string category, int limitMinutes)
    {
        ShowBalloon("Tageslimit erreicht", $"„{category}“ hat heute die {limitMinutes}-Minuten-Marke erreicht.");
    }

    private void ShowBalloon(string title, string message)
    {
        _trayIcon?.ShowBalloonTip(title, message, BalloonIcon.Info);
    }

    private void OpenDashboard()
    {
        if (_dashboardServer is null)
            return;

        _dashboardServer.Start();
        Process.Start(new ProcessStartInfo(_dashboardServer.Url) { UseShellExecute = true });
    }

    /// <summary>
    /// Sichert die Datenbank automatisch, wenn das letzte Backup mehr als 7 Tage her ist
    /// (oder noch nie stattfand). Behält nur die letzten 8 automatischen Backups.
    /// Ein Fehlschlag hier ist nicht kritisch und darf den App-Start nicht verhindern.
    /// </summary>
    private void RunAutomaticWeeklyBackup()
    {
        if (_database is null || _settingsService is null)
            return;

        try
        {
            var settings = _settingsService.Current;
            var today = DateOnly.FromDateTime(DateTime.Now);

            if (!SettingsService.IsDue(settings.LastAutoBackupDate, today, intervalDays: 7))
                return;

            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TimeTracker", "Backups");
            Directory.CreateDirectory(folder);

            var backupPath = Path.Combine(folder, $"usage-{today:yyyyMMdd}.db");
            _database.BackupTo(backupPath);

            // Zusätzlich in den OneDrive-Ordner kopieren, falls vorhanden - "Cloud-Backup" ohne
            // eigene Cloud-Anbindung, einfach über den bereits synchronisierten lokalen Ordner.
            var oneDrivePath = Environment.GetEnvironmentVariable("OneDrive") ?? Environment.GetEnvironmentVariable("OneDriveConsumer");
            if (!string.IsNullOrEmpty(oneDrivePath) && Directory.Exists(oneDrivePath))
            {
                try
                {
                    var cloudFolder = Path.Combine(oneDrivePath, "TimeTracker-Backups");
                    Directory.CreateDirectory(cloudFolder);
                    File.Copy(backupPath, Path.Combine(cloudFolder, Path.GetFileName(backupPath)), overwrite: true);
                }
                catch
                {
                    // OneDrive-Kopie ist ein Bonus - ein Fehlschlag (z. B. Ordner gerade gesperrt) ist unkritisch.
                }
            }

            settings.LastAutoBackupDate = today.ToString("yyyy-MM-dd");
            _settingsService.Save();

            // Nur die letzten 8 automatischen Backups behalten (~2 Monate bei wöchentlichem Takt).
            var existingBackups = Directory.GetFiles(folder, "usage-*.db")
                .OrderByDescending(f => f)
                .Skip(8);
            foreach (var oldBackup in existingBackups)
            {
                try { File.Delete(oldBackup); } catch { /* nicht kritisch */ }
            }
        }
        catch
        {
            // Backup ist ein Komfort-Feature, kein Muss.
        }
    }

    private void BackupDatabase()
    {
        if (_database is null)
            return;

        var dialog = new SaveFileDialog
        {
            FileName = $"timetracker-backup-{DateTime.Now:yyyy-MM-dd}.db",
            Filter = "SQLite-Datenbank (*.db)|*.db",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true)
            return;

        try
        {
            _database.BackupTo(dialog.FileName);
            ShowBalloon("TimeTracker", "Datenbank-Sicherung abgeschlossen.");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Sicherung fehlgeschlagen: {ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CreateAndOpenWeeklyReport()
    {
        if (_database is null || _settingsService is null)
            return;

        try
        {
            var path = new WeeklyReportService(_database, _settingsService).GenerateNow();
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Wochenbericht konnte nicht erstellt werden: {ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateSpotifyMenuItem()
    {
        if (_spotifyMenuItem is null || _spotifyAuth is null)
            return;

        _spotifyMenuItem.Header = _spotifyAuth.IsConnected
            ? "Spotify trennen"
            : "Spotify verbinden …";
    }

    private async Task OnSpotifyMenuClickAsync()
    {
        if (_spotifyAuth is null || _settingsService is null)
            return;

        if (_spotifyAuth.IsConnected)
        {
            _spotifyTracking?.Stop();
            _spotifyAuth.Disconnect();
            UpdateSpotifyMenuItem();
            ShowBalloon("TimeTracker", "Spotify getrennt.");
            return;
        }

        if (string.IsNullOrWhiteSpace(_settingsService.Current.SpotifyClientId))
        {
            MessageBox.Show(
                "Erst eine Spotify-Client-ID in den Einstellungen eintragen (developer.spotify.com/dashboard, "
                + $"Redirect-URI: {SpotifyAuthService.RedirectUri}).",
                "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var connected = await _spotifyAuth.ConnectAsync();
            if (connected)
            {
                _spotifyTracking?.Start();
                ShowBalloon("TimeTracker", "Spotify verbunden – Songs werden ab jetzt getrackt.");
            }
            else
            {
                MessageBox.Show("Spotify-Login nicht abgeschlossen.", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Spotify-Login fehlgeschlagen: {ex.Message}", "TimeTracker", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            UpdateSpotifyMenuItem();
        }
    }

    private void ShowSettingsWindow()
    {
        if (_settingsService is null || _database is null)
            return;

        var window = new SettingsWindow(_settingsService, _database);
        window.ShowDialog();
    }

    /// <summary>
    /// Lädt das selbst gezeichnete Uhr-Icon (Assets/tray.ico) aus den eingebetteten Ressourcen.
    /// Fällt auf das Windows-Standardsymbol zurück, falls das Laden fehlschlägt.
    /// </summary>
    private static System.Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/tray.ico");
            var resourceStream = GetResourceStream(uri)
                ?? throw new InvalidOperationException("Tray-Icon-Ressource nicht gefunden.");
            return new System.Drawing.Icon(resourceStream.Stream);
        }
        catch
        {
            return System.Drawing.SystemIcons.Application;
        }
    }

    private void ShowReportWindow()
    {
        if (_database is null || _settingsService is null)
            return;

        if (_mainWindow is null || !_mainWindow.IsLoaded)
        {
            _mainWindow = new MainWindow(_database, _settingsService);
        }

        _mainWindow.Show();
        _mainWindow.Activate();
        _mainWindow.WindowState = WindowState.Normal;
    }

    private void ExitApplication()
    {
        _trackingService?.Stop();
        _spotifyTracking?.Stop();
        _dashboardServer?.Stop();
        _inputActivityTracker?.Dispose();
        _focusHotkey?.Dispose();
        _trayIcon?.Dispose();
        if (_badgeIconHandle != IntPtr.Zero)
            DestroyIcon(_badgeIconHandle);
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
