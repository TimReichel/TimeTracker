using TimeTracker.UI.ViewModels;
using Wpf.Ui.Controls;

namespace TimeTracker.UI.Views;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainViewModel viewModel, ThemeService theme)
    {
        InitializeComponent();
        DataContext = viewModel;

        theme.Watch(this);
        Loaded += (_, _) => viewModel.OnWindowShown();
        Closed += (_, _) => viewModel.OnWindowClosed();
    }
}
