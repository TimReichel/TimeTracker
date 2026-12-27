using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;

namespace TimeTracker.Services.Updates;

/// <summary>
/// Automatic updates from GitHub releases: checks the latest release shortly after startup and
/// every few hours, downloads the ZIP, verifies its SHA-256 checksum and stages the new .exe next
/// to the running one. As soon as the user is not busy (no focus timer, not paused, main window
/// closed) the app swaps the files and restarts - right before exiting, because a single-file
/// app reads not-yet-loaded assemblies from its own .exe path while it runs.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string Repository = "TimReichel/TimeTracker";
    public const string ReleasesPage = $"https://github.com/{Repository}/releases/latest";
    private static readonly Uri LatestReleaseUrl = new($"https://api.github.com/repos/{Repository}/releases/latest");

    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan RestartRetryInterval = TimeSpan.FromMinutes(1);

    private readonly SettingsService _settings;
    private readonly HttpClient _http;
    private readonly string? _exePath;
    private readonly string _workDirectory;
    private readonly Func<string, Version?> _readFileVersion;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _checkTimer;
    private Timer? _restartTimer;
    private Version? _announcedVersion;
    private int _restartRequested;
    private Version? _swappedVersion;

    public UpdateService(SettingsService settings)
        : this(settings, CreateHttpClient(), Environment.ProcessPath,
               Path.Combine(Path.GetTempPath(), "TimeTracker-update"), ReadFileVersion)
    {
    }

    /// <summary>For tests: fake HTTP, a dummy .exe and a temporary working folder.</summary>
    internal UpdateService(SettingsService settings, HttpClient http, string? exePath, string workDirectory,
        Func<string, Version?> readFileVersion)
    {
        _settings = settings;
        _http = http;
        _exePath = exePath;
        _workDirectory = workDirectory;
        _readFileVersion = readFileVersion;
    }

    public static Version CurrentVersion { get; } =
        ReleaseInfo.Normalize(typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Version the user is compared against; overridable for tests.</summary>
    internal Version InstalledVersion { get; init; } = CurrentVersion;

    /// <summary>Version that is downloaded, verified and staged as "TimeTracker.exe.new".</summary>
    public Version? PendingVersion { get; private set; }

    /// <summary>Whether the user is busy right now (then the restart is postponed). Set by the app.</summary>
    public Func<bool> IsBusy { get; set; } = () => false;

    /// <summary>Message for the user (title, text). Raised on a background thread.</summary>
    public event Action<string, string>? Notification;

    /// <summary>A new version is staged and the user is not busy: call <see cref="ApplyStagedUpdate"/>,
    /// start the new .exe and exit. Background thread.</summary>
    public event Action? RestartRequested;

    public void Start()
    {
        if (_exePath is not null)
            UpdateInstaller.CleanupLeftovers(_exePath);
        _checkTimer = new Timer(_ => _ = CheckAsync(manual: false), null, FirstCheckDelay, CheckInterval);
    }

    /// <summary>Check triggered by the user (also when automatic updates are switched off).</summary>
    public Task<string> CheckNowAsync() => CheckAsync(manual: true);

    internal async Task<string> CheckAsync(bool manual)
    {
        if (!manual && !_settings.Current.AutoUpdateEnabled)
            return "Automatic updates are switched off.";
        if (_swappedVersion is { } swapped)
            return $"Version {swapped.ToString(3)} is installed and starts with the next start of TimeTracker.";
        if (PendingVersion is { } pending)
        {
            ScheduleRestart();
            return $"Version {pending.ToString(3)} is ready – TimeTracker restarts as soon as you are not using it.";
        }
        if (!await _gate.WaitAsync(0))
            return "An update check is already running.";

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var json = await _http.GetStringAsync(LatestReleaseUrl, timeout.Token);
            var release = ReleaseInfo.Parse(json);
            if (release is null || !release.IsNewerThan(InstalledVersion))
                return $"TimeTracker {InstalledVersion.ToString(3)} is up to date.";

            var version = release.Version.ToString(3);
            var reason = WhyNotInstallable(release);
            if (reason is not null)
            {
                if (manual || !Equals(_announcedVersion, release.Version))
                    Notification?.Invoke("Update available", $"TimeTracker {version} is available: {ReleasesPage}");
                _announcedVersion = release.Version;
                return $"Version {version} is available, but {reason}. Download it from GitHub: {ReleasesPage}";
            }

            await StageAsync(release);
            PendingVersion = release.Version;
            Notification?.Invoke("Update ready",
                $"TimeTracker {version} was downloaded and restarts as soon as you are not using it.");
            ScheduleRestart();
            return $"Version {version} is ready – TimeTracker restarts as soon as you are not using it.";
        }
        catch (Exception ex)
        {
            // Offline, GitHub not reachable, rate limit, broken download: just try again next time.
            Debug.WriteLine($"Update check failed: {ex}");
            return $"Update check failed: {ex.Message}";
        }
        finally
        {
            _gate.Release();
        }
    }

    private string? WhyNotInstallable(ReleaseInfo release)
    {
        if (!UpdateInstaller.IsSelfUpdatable(_exePath))
            return "this copy is not a published single-file build and cannot update itself";
        if (!UpdateInstaller.CanWrite(Path.GetDirectoryName(_exePath)!))
            return "TimeTracker's folder is read-only";
        if (release.Package is null || release.Checksum is null)
            return "the release has no update package with a checksum";
        return null;
    }

    private async Task StageAsync(ReleaseInfo release)
    {
        Directory.CreateDirectory(_workDirectory);
        var zip = Path.Combine(_workDirectory, release.Package!.Name);
        // HttpClient.Timeout does not cover reading the body of GetStreamAsync.
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        try
        {
            await using (var file = File.Create(zip))
            await using (var download = await _http.GetStreamAsync(release.Package.DownloadUrl, timeout.Token))
                await download.CopyToAsync(file, timeout.Token);

            var checksum = await _http.GetStringAsync(release.Checksum!.DownloadUrl, timeout.Token);
            if (!UpdateInstaller.VerifySha256(zip, checksum))
                throw new InvalidDataException("The checksum of the update package does not match.");

            var newExe = _exePath + ".new";
            UpdateInstaller.ExtractExe(zip, newExe);
            var fileVersion = _readFileVersion(newExe);
            if (fileVersion is null || ReleaseInfo.Normalize(fileVersion) != release.Version)
            {
                File.Delete(newExe);
                throw new InvalidDataException($"The update package contains version {fileVersion?.ToString(3) ?? "?"} instead of {release.Version.ToString(3)}.");
            }
        }
        finally
        {
            try { File.Delete(zip); } catch (IOException) { /* temp folder */ }
        }
    }

    /// <summary>Puts the staged .exe in place of the running one. Call immediately before starting
    /// it and exiting. On failure the update is dropped (downloaded again with the next check).</summary>
    public bool ApplyStagedUpdate(out string? error)
    {
        error = null;
        try
        {
            if (PendingVersion is null || _exePath is null)
                throw new InvalidOperationException("No update is staged.");
            UpdateInstaller.Swap(_exePath, _exePath + ".new");
            _swappedVersion = PendingVersion;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AbandonUpdate();
            return false;
        }
    }

    /// <summary>The restart did not happen. If the files were already swapped, the new version
    /// simply starts next time; otherwise the next check starts over.</summary>
    public void AbandonUpdate()
    {
        _restartTimer?.Dispose();
        _restartTimer = null;
        Interlocked.Exchange(ref _restartRequested, 0);
        PendingVersion = null;
    }

    private void ScheduleRestart() =>
        _restartTimer ??= new Timer(_ => TryRestart(), null, TimeSpan.FromSeconds(10), RestartRetryInterval);

    private void TryRestart()
    {
        bool busy;
        try { busy = IsBusy(); }
        catch { busy = true; }
        if (!busy && Interlocked.Exchange(ref _restartRequested, 1) == 0)
            RestartRequested?.Invoke();
    }

    private static Version? ReadFileVersion(string path) =>
        ReleaseInfo.TryParseVersion(FileVersionInfo.GetVersionInfo(path).ProductVersion);

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TimeTracker-Updater", CurrentVersion.ToString(3)));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    public void Dispose()
    {
        _checkTimer?.Dispose();
        _restartTimer?.Dispose();
        _http.Dispose();
        _gate.Dispose();
    }
}
