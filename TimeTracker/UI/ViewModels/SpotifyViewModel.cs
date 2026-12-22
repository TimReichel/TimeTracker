using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TimeTracker.Core;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;
using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>Gehörte Musik (Spotify-Web-API): letzte 7 Tage und seit dem letzten Spotify Wrapped.</summary>
public sealed partial class SpotifyViewModel : PageViewModel
{
    private readonly StatisticsService _stats;
    private readonly SpotifyAuthService _auth;
    private readonly SpotifyTrackingService _tracking;
    private readonly SettingsService _settings;
    private readonly ChartFactory _charts;
    private readonly AppCommands _commands;

    public SpotifyViewModel(
        StatisticsService stats, SpotifyAuthService auth, SpotifyTrackingService tracking,
        SettingsService settings, ChartFactory charts, AppCommands commands)
    {
        _stats = stats;
        _auth = auth;
        _tracking = tracking;
        _settings = settings;
        _charts = charts;
        _commands = commands;
        _tracking.NowPlayingChanged += UpdateNowPlaying;
    }

    public override string Title => "Musik";
    public override SymbolRegular Icon => SymbolRegular.MusicNote224;
    public override AppPage Page => AppPage.Spotify;

    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private bool _hasClientId;
    [ObservableProperty] private string? _nowPlaying;
    [ObservableProperty] private string _weekSummary = "";
    [ObservableProperty] private IReadOnlyList<BarItem> _weekTracks = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _weekArtists = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _weekGenres = [];
    [ObservableProperty] private IReadOnlyList<KpiTile> _allTimeKpis = [];
    [ObservableProperty] private string _allTimeSince = "";
    [ObservableProperty] private IReadOnlyList<BarItem> _allTimeTracks = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _allTimeArtists = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _allTimeGenres = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _allTimeDecades = [];
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private string _metaInfo = "";

    // Wochen-Snapshot (Montag-Sonntag), 0 = diese Woche
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(NextWeekCommand))] private int _snapshotOffset;
    [ObservableProperty] private string _snapshotLabel = "";
    [ObservableProperty] private IReadOnlyList<KpiTile> _snapshotKpis = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _snapshotTracks = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _snapshotArtists = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _snapshotGenres = [];

    /// <summary>Erklärung fürs Hör-Alter (Tooltip) - eigene Schätzung, nicht Spotifys Formel.</summary>
    public string ListeningAgeExplanation =>
        $"Eigene Schätzung im Stil von Spotify Wrapped: Musik prägt einen am stärksten mit etwa 11–21. "
        + $"Hör-Alter = Jahr − Median-Erscheinungsjahr deiner Hörzeit + {MusicProfileCalculator.ReminiscenceAge}. "
        + "Remaster und Compilations können das Erscheinungsjahr verfälschen.";

    public override void Refresh()
    {
        IsConnected = _auth.IsConnected;
        HasClientId = !string.IsNullOrWhiteSpace(_settings.Current.SpotifyClientId);
        UpdateNowPlaying();

        var today = _stats.Today;
        var weekStart = today.AddDays(-6);
        var (count, seconds) = _stats.GetSpotifySummary(weekStart, today);
        var weekProfile = _stats.GetMusicProfile(weekStart, today);
        WeekSummary = count > 0
            ? $"{count} Songs · {Formatting.DurationShort(seconds)}" + (weekProfile.ListeningAge is { } weekAge ? $" · Hör-Alter {weekAge}" : "")
            : "";
        WeekTracks = TrackBars(_stats.GetTopTracks(weekStart, today, 10));
        WeekArtists = ArtistBars(weekStart, today, 10);
        WeekGenres = GenreBars(weekProfile, 10);

        // Zählt ab dem letzten Spotify-Wrapped-Release: so sieht man, wo man im laufenden Wrapped-Jahr steht.
        var wrappedStart = _stats.SpotifyWrappedStart;
        var all = _stats.GetSpotifySinceWrapped();
        var wrappedProfile = _stats.GetMusicProfile(wrappedStart, today);
        HasData = IsConnected || all.TotalSeconds > 0;
        AllTimeKpis =
        [
            new("Hörzeit", Formatting.DurationShort(all.TotalSeconds), $"{Formatting.Number(all.TotalSeconds / 60)} Minuten", Hero: true),
            new("Songs", Formatting.Number(all.TrackCount)),
            new("Künstler", Formatting.Number(all.ArtistCount)),
            new("Ø pro Hör-Tag", all.DayCount > 0 ? Formatting.DurationShort(all.TotalSeconds / all.DayCount) : "–", $"an {all.DayCount} Tagen"),
            AgeTile(wrappedProfile, overall: _stats.GetMusicProfile(DateOnly.MinValue, today)),
        ];
        AllTimeSince = $"Seit Wrapped {wrappedStart.Year} · {Formatting.Date(wrappedStart)}";
        AllTimeTracks = TrackBars(_stats.GetTopTracks(wrappedStart, today, 10));
        AllTimeArtists = ArtistBars(wrappedStart, today, 10);
        AllTimeGenres = GenreBars(wrappedProfile, 10);
        AllTimeDecades = _charts.Bars(wrappedProfile.Decades.Select(d => (d.Label, (string?)null, d.Seconds)),
            _charts.Theme.PrimaryBrush, shareOf: wrappedProfile.DatedSeconds);

        var (resolved, total) = _stats.GetSpotifyMetaProgress();
        MetaInfo = total == 0 ? ""
            : resolved < total
                ? $"Erscheinungsjahr & Genres: {resolved} von {total} Songs geprüft – der Rest wird im Hintergrund nachgetragen (etwa 4 pro Minute)."
                : $"Erscheinungsjahr & Genres für alle {total} Songs geprüft. Ältere Songs wurden per Suche zugeordnet und sind daher ungefähr.";

        RefreshSnapshot();
    }

    private void RefreshSnapshot()
    {
        var (from, to) = _stats.SpotifyWeek(SnapshotOffset);
        var week = System.Globalization.ISOWeek.GetWeekOfYear(from.ToDateTime(TimeOnly.MinValue));
        SnapshotLabel = $"KW {week} · {from:dd.MM.} – {from.AddDays(6):dd.MM.yyyy}" + (SnapshotOffset == 0 ? " (läuft)" : "");
        var stats = _stats.GetSpotifyStats(from, to);
        var profile = _stats.GetMusicProfile(from, to);
        SnapshotKpis =
        [
            new("Hörzeit", Formatting.DurationShort(stats.TotalSeconds), $"{Formatting.Number(stats.TotalSeconds / 60)} Minuten"),
            new("Songs", Formatting.Number(stats.TrackCount)),
            new("Künstler", Formatting.Number(stats.ArtistCount)),
            AgeTile(profile, overall: null),
        ];
        SnapshotTracks = TrackBars(_stats.GetTopTracks(from, to, 5));
        SnapshotArtists = ArtistBars(from, to, 5);
        SnapshotGenres = GenreBars(profile, 5);
    }

    partial void OnSnapshotOffsetChanged(int value) => RefreshSnapshot();

    [RelayCommand]
    private void PreviousWeek() => SnapshotOffset--;

    [RelayCommand(CanExecute = nameof(CanGoNextWeek))]
    private void NextWeek() => SnapshotOffset++;

    private bool CanGoNextWeek() => SnapshotOffset < 0;

    private KpiTile AgeTile(MusicProfile profile, MusicProfile? overall)
    {
        if (profile.ListeningAge is not { } age)
            return new("Hör-Alter", "–", "noch keine Erscheinungsjahre");
        var detail = $"Median-Jahr {profile.MedianReleaseYear}";
        if (overall?.ListeningAge is { } overallAge && overallAge != age)
            detail += $" · insgesamt {overallAge}";
        if (profile.DatedShare < 0.95)
            detail += $" · {MusicProfileCalculator.ShareText(profile.DatedShare)} der Hörzeit";
        var label = profile.DatedShare < MusicProfileCalculator.ProvisionalShare ? "Hör-Alter (vorläufig)" : "Hör-Alter";
        return new(label, $"{age} Jahre", detail);
    }

    private List<BarItem> ArtistBars(DateOnly from, DateOnly to, int count) =>
        _charts.Bars(_stats.GetTopArtists(from, to, count).Select(a => (a.Name, (string?)null, a.Seconds)), _charts.Theme.SecondaryBrush);

    /// <summary>Genres mit Anteil an der Hörzeit, für die Genres bekannt sind (ein Song kann mehrere Genres haben).</summary>
    private List<BarItem> GenreBars(MusicProfile profile, int count) =>
        _charts.Bars(profile.Genres.Take(count).Select(g => (Formatting.GenreName(g.Name), (string?)null, g.Seconds)),
            _charts.Theme.TertiaryBrush, shareOf: profile.GenreSeconds);

    private List<BarItem> TrackBars(IEnumerable<SpotifyTrackEntry> tracks) =>
        _charts.Bars(tracks.Select(t => (t.TrackName, (string?)t.ArtistName, t.Seconds)), _charts.Theme.PrimaryBrush);

    private void UpdateNowPlaying() =>
        NowPlaying = _tracking.NowPlaying is { } song ? $"{song.Track} – {song.Artist}" : null;

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (await _commands.ConnectSpotifyAsync())
            Refresh();
    }

    [RelayCommand]
    private void OpenSettings() => _commands.ShowMainWindow(AppPage.Settings);
}
