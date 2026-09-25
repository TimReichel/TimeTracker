using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TimeTracker.UI.Controls;
using TimeTracker.UI.ViewModels;

namespace TimeTracker.UI.Views;

public partial class AppsView : UserControl
{
    public AppsView() => InitializeComponent();

    private AppsViewModel? ViewModel => DataContext as AppsViewModel;

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemAt(e.OriginalSource) is { } item)
            ViewModel?.ShowTitlesCommand.Execute(item);
    }

    /// <summary>Kontextmenü pro Zeile: Fenstertitel, Kategorie zuweisen, von der Erfassung ausschließen.</summary>
    private void List_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel is not { } vm || ItemAt(e.OriginalSource) is not { } item)
            return;
        List.SelectedItem = item;

        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = item.Label, IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(new Separator());

        var titles = new MenuItem { Header = "Fenstertitel anzeigen" };
        titles.Click += (_, _) => vm.ShowTitlesCommand.Execute(item);
        menu.Items.Add(titles);

        var assign = new MenuItem { Header = "Kategorie zuweisen" };
        foreach (var category in vm.Categories)
        {
            var entry = new MenuItem { Header = category, IsCheckable = true, IsChecked = category == item.Detail };
            entry.Click += (_, _) => vm.AssignCategory(item, category);
            assign.Items.Add(entry);
        }
        menu.Items.Add(assign);

        var exclude = new MenuItem { Header = "Nicht mehr erfassen …" };
        exclude.Click += (_, _) => vm.ExcludeCommand.Execute(item);
        menu.Items.Add(exclude);

        menu.PlacementTarget = List;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static BarItem? ItemAt(object source)
    {
        for (var current = source as DependencyObject; current is not null;
             current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is ListBoxItem { DataContext: BarItem item })
                return item;
        }
        return null;
    }
}
