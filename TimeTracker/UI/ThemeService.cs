using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using TimeTracker.Core;
using TimeTracker.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace TimeTracker.UI;

/// <summary>
/// Hell/Dunkel für die WPF-Oberfläche im Design "Command Center" (wie Hub und LinuxMGMT): WPF-UI als
/// Grundlage, darüber eigene Flächen-, Marken- und Diagrammfarben (Ressourcen "Cc…", siehe Styles.xaml).
/// Violett = Marke/aktive Zustände, Lime = die eine Hauptaktion bzw. "heute".
/// </summary>
public sealed class ThemeService
{
    private readonly SettingsService _settings;

    public ThemeService(SettingsService settings)
    {
        _settings = settings;
        ApplicationThemeManager.Changed += (theme, _) =>
        {
            ApplyPalette(theme == ApplicationTheme.Dark);
            ThemeChanged?.Invoke();
        };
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
        // Kein Mica: der Grund (Punktraster + violetter Lichtschein) kommt aus dem Fenster selbst.
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light, WindowBackdropType.None, false);
        ApplyPalette(dark);
    }

    // ------------------------------------------------------------------ Command-Center-Palette

    public static readonly Color Brand = Color.FromRgb(0x7c, 0x5c, 0xff);
    public static readonly Color Lime = Color.FromRgb(0xc6, 0xf4, 0x32);

    /// <summary>Setzt Akzentfarbe (Violett statt Windows-Akzent) und die eigenen "Cc…"-Pinsel.</summary>
    private static void ApplyPalette(bool dark)
    {
        ApplicationAccentColorManager.Apply(Brand, dark ? ApplicationTheme.Dark : ApplicationTheme.Light);

        var resources = Application.Current?.Resources;
        if (resources is null)
            return;

        void Set(string key, string hex) => resources[key] = Hex(hex);
        void Glow(string hex)
        {
            var glow = new RadialGradientBrush((Color)ColorConverter.ConvertFromString(hex), Color.FromArgb(0, 0x7c, 0x5c, 0xff));
            glow.Freeze();
            resources["CcGlowFill"] = glow;
        }
        Set("CcBrandBrush", "#7c5cff");
        Set("CcLimeBrush", "#c6f432");
        Set("CcOnLimeBrush", "#08080b");
        if (dark)
        {
            Set("CcPageBrush", "#08080b");
            Set("CcDotBrush", "#0FFFFFFF");
            Glow("#4D7C5CFF");
            Set("CcCardBrush", "#BF15151B");
            Set("CcCardStrokeBrush", "#12FFFFFF");
            Set("CcCardStrokeStrongBrush", "#24FFFFFF");
            Set("CcSubtleBrush", "#0DFFFFFF");
            Set("CcSubtleHoverBrush", "#17FFFFFF");
            Set("CcInkBrush", "#f6f6f9");
            Set("CcOnInkBrush", "#08080b");
            Set("CcBrandTextBrush", "#b3a2ff");
            Set("CcBrandSoftBrush", "#267C5CFF");
            Set("CcMutedBrush", "#9c9ca8");
        }
        else
        {
            Set("CcPageBrush", "#ededf2");
            Set("CcDotBrush", "#0F09090C");
            Glow("#1F7C5CFF");
            Set("CcCardBrush", "#ffffff");
            Set("CcCardStrokeBrush", "#1209090C");
            Set("CcCardStrokeStrongBrush", "#1F09090C");
            Set("CcSubtleBrush", "#0A09090C");
            Set("CcSubtleHoverBrush", "#1209090C");
            Set("CcInkBrush", "#08080b");
            Set("CcOnInkBrush", "#ffffff");
            Set("CcBrandTextBrush", "#6a47f0");
            Set("CcBrandSoftBrush", "#f2efff");
            Set("CcMutedBrush", "#6b6b78");
        }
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
            SystemThemeWatcher.Watch(window, WindowBackdropType.None, false);
        else
            SystemThemeWatcher.UnWatch(window);
    }

    private static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }

    // ------------------------------------------------------------------ Diagrammfarben

    // Violette Rampe (brand-100 … brand-700 bzw. dunkel brand-900 … brand-200).
    private static readonly string[] SequentialLight = ["#e6e0ff", "#cfc4ff", "#9a82ff", "#7c5cff", "#5836d1"];
    private static readonly string[] SequentialDark = ["#372183", "#5836d1", "#7c5cff", "#9a82ff", "#cfc4ff"];

    public Brush CategoryBrush(CategoryUsage category) => Hex(IsDark ? category.ColorDark : category.ColorLight);

    public Brush CategoryBrush(string category, IEnumerable<string> customCategories)
    {
        var swatch = CategoryPalette.For(category, customCategories);
        return Hex(IsDark ? swatch.Dark : swatch.Light);
    }

    /// <summary>Farbe für einfarbige Reihen (Anwendungen, Songs): Marke Violett.</summary>
    public Brush PrimaryBrush => Hex("#7c5cff");

    /// <summary>Zweite Reihe (Künstler, Klicks): neutrales Grau wie in LinuxMGMT - Datenreihe, kein Zustand.</summary>
    public Brush SecondaryBrush => Hex("#9c9ca8");

    /// <summary>Dritte Reihe (Genres): Türkis - hebt sich von Violett und Grau ab.</summary>
    public Brush TertiaryBrush => Hex(IsDark ? "#2dd4bf" : "#0d9488");

    public Brush IdleBrush => Hex(IsDark ? CategoryPalette.Idle.Dark : CategoryPalette.Idle.Light);

    /// <summary>Stufe 1-5 der sequenziellen Blau-Rampe; 0 = keine Daten (neutraler Hintergrund).</summary>
    public Brush SequentialBrush(int step) => step <= 0
        ? (Brush)Application.Current.FindResource("CcSubtleHoverBrush")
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
