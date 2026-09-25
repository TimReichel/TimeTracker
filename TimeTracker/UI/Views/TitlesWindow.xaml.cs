using TimeTracker.UI.Controls;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.Views;

/// <summary>Fenstertitel einer Anwendung im gewählten Zeitraum (z. B. welche Browser-Tabs).</summary>
public partial class TitlesWindow : FluentWindow
{
    public TitlesWindow(string processName, string rangeLabel, IReadOnlyList<BarItem> titles)
    {
        InitializeComponent();
        HeaderText.Text = processName;
        SubText.Text = $"{rangeLabel} · {titles.Count} verschiedene Fenstertitel";
        Items.ItemsSource = titles;
    }
}
