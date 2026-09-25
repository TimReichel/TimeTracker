using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.ViewModels;

/// <summary>Basis für die Seiten des Hauptfensters. <see cref="Refresh"/> läuft beim Anzeigen der
/// Seite, bei Themewechsel und periodisch, solange das Fenster offen ist.</summary>
public abstract partial class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
    public abstract SymbolRegular Icon { get; }
    public abstract AppPage Page { get; }

    /// <summary>Seiten mit Live-Zahlen (Übersicht) aktualisieren sich periodisch selbst.</summary>
    public virtual bool AutoRefresh => false;

    public abstract void Refresh();
}
