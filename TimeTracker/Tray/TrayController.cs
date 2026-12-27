using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;
using TimeTracker.UI;

namespace TimeTracker.Tray;

/// <summary>
/// Tray icon with menu, tooltip (status, focus countdown, current song) and a coloured dot
/// while a focus (orange) or break timer (blue) is running.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly TrackingService _tracking;
    private readonly FocusTimerService _focus;
    private readonly SpotifyTrackingService _spotify;
    private readonly SettingsService _settings;
    private readonly AppCommands _commands;

    private TaskbarIcon? _icon;
    private System.Drawing.Icon? _baseIcon;
    private MenuItem? _pauseItem;
    private MenuItem? _focusStartItem;
    private MenuItem? _breakStartItem;
    private MenuItem? _focusStopItem;
    private IntPtr _badgeHandle;
    private (bool Active, bool IsBreak) _badgeState;

    public event Action? ExitRequested;

    public TrayController(
        TrackingService tracking, FocusTimerService focus, SpotifyTrackingService spotify,
        SettingsService settings, AppCommands commands)
    {
        _tracking = tracking;
        _focus = focus;
        _spotify = spotify;
        _settings = settings;
        _commands = commands;
    }

    public void Show()
    {
        _baseIcon = LoadIcon();
        _icon = new TaskbarIcon
        {
            Icon = _baseIcon,
            ContextMenu = BuildMenu(),
        };
        _icon.TrayLeftMouseUp += (_, _) => _commands.ShowMainWindow();

        _commands.Notification += ShowBalloon;
        _tracking.StateChanged += Refresh;
        _focus.ProgressChanged += Refresh;
        _spotify.NowPlayingChanged += Refresh;
        _settings.Changed += Refresh;
        Refresh();
    }

    public void ShowBalloon(string title, string message) => _icon?.ShowBalloonTip(title, message, BalloonIcon.Info);

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();

        menu.Items.Add(Item("Open TimeTracker", () => _commands.ShowMainWindow(), bold: true));
        menu.Items.Add(Item("Dashboard in browser", _commands.OpenDashboard));
        menu.Items.Add(new Separator());

        _focusStartItem = Item("", () => _focus.StartFocus(_settings.Current.FocusMinutes));
        _breakStartItem = Item("", () => _focus.StartBreak(_settings.Current.BreakMinutes));
        _focusStopItem = Item("Stop timer", _focus.Stop);
        var focusMenu = new MenuItem { Header = "Focus timer" };
        focusMenu.Items.Add(_focusStartItem);
        focusMenu.Items.Add(_breakStartItem);
        focusMenu.Items.Add(_focusStopItem);
        menu.Items.Add(focusMenu);

        _pauseItem = new MenuItem { Header = "Pause tracking", IsCheckable = true };
        _pauseItem.Click += (_, _) => _tracking.SetPaused(_pauseItem.IsChecked);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new Separator());

        menu.Items.Add(Item("Today's timeline", () => _commands.ShowMainWindow(AppPage.Timeline)));
        menu.Items.Add(Item("Review (month/year)", _commands.OpenReview));
        menu.Items.Add(Item("Create weekly report", _commands.CreateWeeklyReport));
        menu.Items.Add(Item("Back up database …", _commands.BackupDatabaseInteractive));
        menu.Items.Add(Item("Settings", () => _commands.ShowMainWindow(AppPage.Settings)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Exit", () => ExitRequested?.Invoke()));

        menu.Opened += (_, _) => Refresh();
        return menu;
    }

    private static MenuItem Item(string header, Action action, bool bold = false)
    {
        var item = new MenuItem { Header = header };
        if (bold)
            item.FontWeight = FontWeights.SemiBold;
        item.Click += (_, _) => action();
        return item;
    }

    private void Refresh()
    {
        if (_icon is null)
            return;
        if (!_icon.Dispatcher.CheckAccess())
        {
            _icon.Dispatcher.BeginInvoke(Refresh);
            return;
        }

        var settings = _settings.Current;
        _pauseItem!.IsChecked = _tracking.IsPaused;
        _focusStartItem!.Header = $"Start {settings.FocusMinutes} min focus (Ctrl+Alt+F)";
        _breakStartItem!.Header = $"Start {settings.BreakMinutes} min break";
        _focusStopItem!.IsEnabled = _focus.IsRunning;

        var lines = new List<string>
        {
            _tracking.IsPaused ? "TimeTracker – paused"
                : _tracking.CurrentMeetingApp is { } meeting ? $"TimeTracker – Meeting ({meeting})"
                : _tracking.IsIdle ? "TimeTracker – idle" : "TimeTracker – tracking",
        };
        if (_focus.Remaining is { } remaining && remaining > TimeSpan.Zero)
            lines.Add($"{(_focus.IsBreak ? "Break" : "Focus")}: {(int)remaining.TotalMinutes + 1} min left");
        if (_spotify.NowPlaying is { } song)
            lines.Add(Truncate($"♪ {song.Track} – {song.Artist}", 60));

        // Shell_NotifyIcon limits the tooltip to 128 characters.
        _icon.ToolTipText = Truncate(string.Join("\n", lines), 127);
        UpdateBadge(_focus.IsRunning, _focus.IsBreak);
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private void UpdateBadge(bool active, bool isBreak)
    {
        if (_icon is null || _baseIcon is null || _badgeState == (active, isBreak))
            return;
        _badgeState = (active, isBreak);

        var previousHandle = _badgeHandle;
        if (!active)
        {
            _icon.Icon = _baseIcon;
            _badgeHandle = IntPtr.Zero;
        }
        else
        {
            using var baseBitmap = _baseIcon.ToBitmap();
            using var bitmap = new System.Drawing.Bitmap(baseBitmap.Width, baseBitmap.Height);
            using (var g = System.Drawing.Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.DrawImage(baseBitmap, 0, 0);
                using var brush = new System.Drawing.SolidBrush(isBreak
                    ? System.Drawing.ColorTranslator.FromHtml("#3987e5")
                    : System.Drawing.ColorTranslator.FromHtml("#eb6834"));
                var size = baseBitmap.Width / 2;
                g.FillEllipse(brush, baseBitmap.Width - size, baseBitmap.Height - size, size, size);
            }
            _badgeHandle = bitmap.GetHicon();
            _icon.Icon = System.Drawing.Icon.FromHandle(_badgeHandle);
        }

        // Free the old HICON only after assigning the new one - TaskbarIcon might otherwise
        // still reference it for a repaint.
        if (previousHandle != IntPtr.Zero)
            DestroyIcon(previousHandle);
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/TimeTracker;component/Assets/tray.ico"));
            if (resource is not null)
                return new System.Drawing.Icon(resource.Stream);
        }
        catch
        {
            // fallback below
        }
        return System.Drawing.SystemIcons.Application;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _icon?.Dispose();
        if (_badgeHandle != IntPtr.Zero)
            DestroyIcon(_badgeHandle);
    }
}
