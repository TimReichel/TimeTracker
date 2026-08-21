using System.Collections.ObjectModel;
using System.Windows;
using TimeTracker.Services;

namespace TimeTracker;

public sealed class TitleDisplayEntry
{
    public required string Title { get; init; }
    public required string FormattedDuration { get; init; }
}

public sealed class TitlesViewModel
{
    public string HeaderText { get; init; } = "";
    public ObservableCollection<TitleDisplayEntry> Entries { get; } = new();
}

public partial class TitlesWindow : Window
{
    public TitlesWindow(string processName, DateOnly date, IReadOnlyList<TitleUsageEntry> titles)
    {
        InitializeComponent();

        var viewModel = new TitlesViewModel
        {
            HeaderText = $"{processName} – Fenstertitel am {date:dd.MM.yyyy}"
        };

        foreach (var entry in titles)
        {
            viewModel.Entries.Add(new TitleDisplayEntry
            {
                Title = entry.WindowTitle,
                FormattedDuration = FormatDuration(entry.Seconds)
            });
        }

        DataContext = viewModel;
    }

    private static string FormatDuration(long totalSeconds)
    {
        var time = TimeSpan.FromSeconds(totalSeconds);
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} Std. {time.Minutes} Min."
            : $"{time.Minutes} Min. {time.Seconds} Sek.";
    }
}
