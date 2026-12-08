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
    [ObservableProperty] private IReadOnlyList<KpiTile> _allTimeKpis = [];
    [ObservableProperty] private string _allTimeSince = "";
    [ObservableProperty] private IReadOnlyList<BarItem> _allTimeTracks = [];
    [ObservableProperty] private IReadOnlyList<BarItem> _allTimeArtists = [];
    [ObservableProperty] private bool _hasData;

    public override void Refresh()
    {
        IsConnected = _auth.IsConnected;
        HasClientId = !string.IsNullOrWhiteSpace(_settings.Current.SpotifyClientId);
        UpdateNowPlaying();

        var today = _stats.Today;
        var weekStart = today.AddDays(-6);
        var (count, seconds) = _stats.GetSpotifySummary(weekStart, today);
        WeekSummary = count > 0 ? $"{count} Songs · {Formatting.DurationShort(seconds)}" : "";
        WeekTracks = TrackBars(_stats.GetTopTracks(weekStart, today, 10));
        WeekArtists = _charts.Bars(_stats.GetTopArtists(weekStart, today, 10).Select(a => (a.Name, (string?)null, a.Seconds)), _charts.Theme.SecondaryBrush);

        // Zählt ab dem letzten Spotify-Wrapped-Release: so sieht man, wo man im laufenden Wrapped-Jahr steht.
        var wrappedStart = _stats.SpotifyWrappedStart;
        var all = _stats.GetSpotifySinceWrapped();
        HasData = IsConnected || all.TotalSeconds > 0;
        AllTimeKpis =
        [
            new("Hörzeit", Formatting.DurationShort(all.TotalSeconds), $"{Formatting.Number(all.TotalSeconds / 60)} Minuten", Hero: true),
            new("Songs", Formatting.Number(all.TrackCount)),
            new("Künstler", Formatting.Number(all.ArtistCount)),
            new("Ø pro Hör-Tag", all.DayCount > 0 ? Formatting.DurationShort(all.TotalSeconds / all.DayCount) : "–", $"an {all.DayCount} Tagen"),
        ];
        AllTimeSince = $"Seit Wrapped {wrappedStart.Year} · {Formatting.Date(wrappedStart)}";
        AllTimeTracks = TrackBars(_stats.GetTopTracks(wrappedStart, today, 10));
        AllTimeArtists = _charts.Bars(_stats.GetTopArtists(wrappedStart, today, 10).Select(a => (a.Name, (string?)null, a.Seconds)), _charts.Theme.SecondaryBrush);
    }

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
