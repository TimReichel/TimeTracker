using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.Views;

/// <summary>Window titles of an application in the selected period (e.g. which browser tabs).</summary>
public partial class TitlesWindow : FluentWindow
{
    public TitlesWindow(string processName, string rangeLabel, IReadOnlyList<BarItem> titles)
    {
        InitializeComponent();
        HeaderText.Text = processName;
        SubText.Text = $"{rangeLabel} · {titles.Count} different window titles";
        Items.ItemsSource = titles;
    }
}
