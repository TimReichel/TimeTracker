using System.Windows;
using TimeTracker.Core;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.Views;

/// <summary>
/// Kleines Fenster unten rechts nach einer längeren Abwesenheit: "Was hast du in der Zeit gemacht?"
/// Es nimmt keinen Fokus (man tippt ja gerade weiter), bleibt aber sichtbar, bis man antwortet.
/// Dasselbe Fenster dient in der Zeitleiste zum nachträglichen Zuordnen eines inaktiven Blocks.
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
            HeaderText.Text = "Inaktive Zeit zuordnen";
            PeriodText.Text = $"{Formatting.DateLong(DateOnly.FromDateTime(period.Start))}, {range} ({length}). Was war in der Zeit?";
            HintText.Text = "";
            ShowActivated = true;
            Topmost = false;
        }
        else
        {
            PeriodText.Text = $"Du warst von {range} weg ({length}). Was hast du in der Zeit gemacht?";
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
