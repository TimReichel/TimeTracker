using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using TimeTracker.Core;
using TimeTracker.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace TimeTracker.UI;

/// <summary>
/// Hell/Dunkel für die WPF-Oberfläche (WPF-UI Fluent-Theme) plus die passenden Diagrammfarben -
/// die Dark-Varianten sind eigene, für den dunklen Hintergrund validierte Stufen, keine Invertierung.
/// </summary>
public sealed class ThemeService
{
    private readonly SettingsService _settings;

    public ThemeService(SettingsService settings)
    {
        _settings = settings;
        ApplicationThemeManager.Changed += (_, _) => ThemeChanged?.Invoke();
    }

    public event Action? ThemeChanged;

    public bool IsDark => ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark;

    public void Apply()
    {
        var dark = _settings.Current.Theme switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => IsSystemDark(),
        };
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light, WindowBackdropType.Mica, true);
    }

    /// <summary>Folgt bei "System" automatisch dem Windows-Farbmodus, solange das Fenster offen ist.</summary>
    public void Watch(Window window)
    {
        // WPF-UI verlangt ein geladenes Fenster (braucht das HWND).
        if (!window.IsLoaded)
        {
            window.Loaded += OnLoaded;
            return;

            void OnLoaded(object? sender, RoutedEventArgs e)
            {
                window.Loaded -= OnLoaded;
                Watch(window);
            }
        }

        if (_settings.Current.Theme == AppTheme.System)
            SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, true);
        else
            SystemThemeWatcher.UnWatch(window);
    }

    private static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }

    // ------------------------------------------------------------------ Diagrammfarben

    private static readonly string[] SequentialLight = ["#b7d3f6", "#86b6ef", "#5598e7", "#2a78d6", "#1c5cab"];
    private static readonly string[] SequentialDark = ["#104281", "#1c5cab", "#2a78d6", "#5598e7", "#9ec5f4"];

    public Brush CategoryBrush(CategoryUsage category) => Hex(IsDark ? category.ColorDark : category.ColorLight);

    public Brush CategoryBrush(string category, IEnumerable<string> customCategories)
    {
        var swatch = CategoryPalette.For(category, customCategories);
        return Hex(IsDark ? swatch.Dark : swatch.Light);
    }

    /// <summary>Farbe für einfarbige Reihen (Anwendungen, Songs): Kategorie-Slot 1.</summary>
    public Brush PrimaryBrush => Hex(IsDark ? "#3987e5" : "#2a78d6");

    /// <summary>Zweite Reihe (Künstler, Klicks): Kategorie-Slot 3.</summary>
    public Brush SecondaryBrush => Hex(IsDark ? "#199e70" : "#1baf7a");

    public Brush IdleBrush => Hex(IsDark ? CategoryPalette.Idle.Dark : CategoryPalette.Idle.Light);

    /// <summary>Stufe 1-5 der sequenziellen Blau-Rampe; 0 = keine Daten (neutraler Hintergrund).</summary>
    public Brush SequentialBrush(int step) => step <= 0
        ? (Brush)Application.Current.FindResource("ControlFillColorSecondaryBrush")
        : Hex((IsDark ? SequentialDark : SequentialLight)[Math.Clamp(step, 1, 5) - 1]);

    private static readonly Dictionary<string, SolidColorBrush> BrushCache = new();

    private static SolidColorBrush Hex(string hex)
    {
        lock (BrushCache)
        {
            if (!BrushCache.TryGetValue(hex, out var brush))
            {
                brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                brush.Freeze();
                BrushCache[hex] = brush;
            }
            return brush;
        }
    }
}
