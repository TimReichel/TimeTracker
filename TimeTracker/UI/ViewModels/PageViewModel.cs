using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>Base for the pages of the main window. <see cref="Refresh"/> runs when the page is shown,
/// on theme changes and periodically while the window is open.</summary>
public abstract partial class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
    public abstract SymbolRegular Icon { get; }
    public abstract AppPage Page { get; }

    /// <summary>Pages with live numbers (overview) refresh themselves periodically.</summary>
    public virtual bool AutoRefresh => false;

    public abstract void Refresh();
}
