# TimeTracker

A WPF tray app for Windows that runs in the background and tracks how you spend your time at the
PC — per application, per category, with its own browser dashboard, focus timer, optional Spotify
song tracking and more.

## Features

- **Time tracking** per active window/process (including a window-title breakdown, e.g. browser tabs)
- **Categories**: built-in mapping (Development, Browser, Communication, Office, System,
  Entertainment, Other) + your own overrides + window-title rules that take precedence
- **Daily limits** per category with a tray notification when exceeded
- **Daily goals** (minimum time per category, e.g. "at least 1 h Learning") with a notification
  and their own streak
- **Timeline**: the day as a Gantt lane (what ran when, where the breaks were), in the app and in
  the dashboard; recorded since version 2.1
- **Log time away**: after a longer idle period (default 15 min) a small window asks what you
  were doing (meeting, phone call, offline work, learning) – idle blocks can also be assigned
  later in the timeline
- **Meeting detection**: if Teams/Zoom/Webex & co. are using the microphone (Windows privacy
  log, the same source as the microphone icon), the time counts as a meeting – even in the
  background or when only listening. Discord is deliberately not preset (voice chat while
  gaming), but can be added
- **Projects**: rules on window title/application name (e.g. the repo name in the VS Code title),
  per-project analysis and an hours export as CSV per day (decimal hours)
- **Distraction hint** in the focus timer: once per application and session, when an app from a
  distracting category (default: Entertainment) comes to the front
- **Review** ("Wrapped") per month or year in the browser: top app, strongest day, most
  productive hour, longest streak, soundtrack, keystrokes, projects
- **Idle detection** (configurable threshold), idle time is recorded separately
- **Focus timer** (Pomodoro-style), also via a global hotkey (Ctrl+Alt+F)
- **Activity proof**: mouse clicks, keystrokes (count only, no keylogging), roughly estimated
  mouse distance
- **Spotify song tracking** (optional, see below): which songs/artists were listened to for how
  long, regardless of whether Spotify is the active window; listening age, top genres, decades
  and a weekly snapshot
- **Browser dashboard** (`localhost:51234`, token-protected): retro synthwave look with a
  switchable classic theme, category donut, 13-week heatmap, custom date range, achievements,
  week comparison, export as PDF (browser print dialog)
- **Automatic backups** (weekly, plus optionally to OneDrive if present)
- **Weekly reports** as a standalone HTML file, automatically or manually via the tray menu
- **Autostart** with Windows (with a warning if started from a build folder instead of a
  published version)

## Installation (without compiling yourself)

1. Download `TimeTracker-<version>-win-x64.zip` from
   [Releases](https://github.com/TimReichel/TimeTracker/releases/latest) and extract it –
   ideally into a fixed folder (e.g. `%LOCALAPPDATA%\TimeTracker`), because autostart points to
   exactly this file.
2. Start `TimeTracker.exe`. No .NET installation is required.
3. The .exe is not signed: on first start Windows SmartScreen shows "Windows protected your PC"
   → **More info** → **Run anyway**.

The app then runs in the notification area of the taskbar (tray). Data stays local under
`%APPDATA%\TimeTracker`.

### Updates

From version 2.5 on, TimeTracker updates itself: shortly after startup and every 6 hours it
checks the [latest release](https://github.com/TimReichel/TimeTracker/releases/latest),
downloads the ZIP, verifies it against the published SHA-256 checksum, replaces its .exe and
restarts as soon as you are not using it (no focus timer running, tracking not paused, main window closed). Your
data is not touched. You can switch this off or check manually under **Settings → General**.

If the folder is read-only (e.g. under `C:\Program Files`) or you run a build from source, you
only get a notification that a new version is available. Versions up to 2.4 have no updater:
install 2.5 once by hand.

## Build & Run

Requirements: .NET 10 SDK, Windows (WPF).

```powershell
dotnet build TimeTracker.sln
dotnet test TimeTracker.sln
```

Start the app directly:

```powershell
dotnet run --project TimeTracker
```

For a standalone, published version (recommended for autostart, as it is independent of the
build folder):

```powershell
dotnet publish TimeTracker -c Release -p:PublishProfile=win-x64
```

The result ends up in `TimeTracker\bin\Release\net10.0-windows\win-x64\publish\TimeTracker.exe`.

## Project structure

```
TimeTracker/            App (WPF, tray icon, no main window at startup)
  Core/                  Models, category mapping, aggregation, formatting
  Data/                  SQLite database
  Services/              Tracking, settings, Spotify, backups, reports, ...
  Dashboard/             Local web dashboard (HttpListener + wwwroot)
  UI/                    Main window, pages and view models
TimeTracker.Tests/       xUnit tests
```

No visible windows at startup — everything runs through the tray icon (right-click for the menu,
left-click opens the report).

## Setting up Spotify song tracking (optional)

1. Create a free app at [developer.spotify.com/dashboard](https://developer.spotify.com/dashboard).
   Enter **exactly** this redirect URI:
   ```
   http://127.0.0.1:51235/spotify-callback
   ```
2. Enter the resulting client ID in TimeTracker under **Settings → Spotify**.
3. Click **Connect** — a one-time login in the browser, after that it runs automatically.

Login uses OAuth 2.0 Authorization Code + PKCE — no client secret is needed or stored. The
requested access is limited to "read the currently playing song" (no playback control, no
playlists).

## Privacy notes

- All data stays local (`%APPDATA%\TimeTracker\`); there is no cloud connection except the
  optional OneDrive backup (only copies into an existing, locally synced OneDrive folder), the
  optional Spotify API access and the update check, which asks the public GitHub API for the
  latest release (no data is sent; can be switched off under **Settings → General**).
- Activity proof (mouse clicks/keystrokes) records **counters only**, never which key was pressed
  or where you clicked — no keylogging.
- The browser dashboard only runs on `localhost` and requires a token in the URL that is randomly
  generated on every program start.

## License

[MIT](LICENSE)
