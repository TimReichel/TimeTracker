using System.Windows;
using TimeTracker.Core;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.Views;

/// <summary>
/// Small window at the bottom right after a longer absence: "What did you do in that time?"
/// It takes no focus (you are typing again after all), but stays visible until you answer.
/// The same window is used in the timeline to assign an idle block afterwards.
/// </summary>
public partial class AwayPromptWindow : FluentWindow
{
    private readonly Action<ManualActivity, string?> _apply;

    public AwayPromptWindow(AwayPeriod period, Action<ManualActivity, string?> apply, bool fromTimeline = false)
    {
        InitializeComponent();
        _apply = apply;
        Period = period;

        var range = $"{period.Start:HH:mm}–{period.End:HH:mm}";
        var length = Formatting.DurationShort(period.TotalSeconds);
        if (fromTimeline)
        {
            HeaderText.Text = "Assign idle time";
            PeriodText.Text = $"{Formatting.DateLong(DateOnly.FromDateTime(period.Start))}, {range} ({length}). What happened in that time?";
            HintText.Text = "";
            ShowActivated = true;
            Topmost = false;
        }
        else
        {
            PeriodText.Text = $"You were away from {range} ({length}). What did you do in that time?";
        }
        Activities.ItemsSource = ManualActivity.All;

        Loaded += (_, _) =>
        {
            if (Owner is null)
                PlaceBottomRight();
        };
    }

    public AwayPeriod Period { get; }

    private void PlaceBottomRight()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }

    private void Activity_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ManualActivity activity)
            return;
        var note = NoteBox.Text.Trim();
        _apply(activity, note.Length > 0 ? note : null);
        Close();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();
}
