using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using TimeTracker.Core;
using TimeTracker.Services;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace TimeTracker.UI;

/// <summary>
/// Light/dark for the WPF UI in the "Command Center" design (like Hub and LinuxMGMT): WPF-UI as the
/// base, with our own surface, brand and chart colours on top (resources "Cc…", see Styles.xaml).
/// Violet = brand/active states, lime = the one main action or "today".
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
        // No Mica: the background (dot grid + violet glow) comes from the window itself.
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light, WindowBackdropType.None, false);
        ApplyPalette(dark);
    }

    // ------------------------------------------------------------------ Command Center palette

    public static readonly Color Brand = Color.FromRgb(0x7c, 0x5c, 0xff);
    public static readonly Color Lime = Color.FromRgb(0xc6, 0xf4, 0x32);

    /// <summary>Sets the accent colour (violet instead of the Windows accent) and our own "Cc…" brushes.</summary>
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

    /// <summary>With "System", automatically follows the Windows colour mode while the window is open.</summary>
    public void Watch(Window window)
    {
        // WPF-UI requires a loaded window (needs the HWND).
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

    // ------------------------------------------------------------------ Chart colours

    // Violet ramp (brand-100 … brand-700, dark brand-900 … brand-200).
    private static readonly string[] SequentialLight = ["#e6e0ff", "#cfc4ff", "#9a82ff", "#7c5cff", "#5836d1"];
    private static readonly string[] SequentialDark = ["#372183", "#5836d1", "#7c5cff", "#9a82ff", "#cfc4ff"];

    public Brush CategoryBrush(CategoryUsage category) => Hex(IsDark ? category.ColorDark : category.ColorLight);

    public Brush CategoryBrush(string category, IEnumerable<string> customCategories)
    {
        var swatch = CategoryPalette.For(category, customCategories);
        return Hex(IsDark ? swatch.Dark : swatch.Light);
    }

    /// <summary>Colour for single-colour series (applications, songs): brand violet.</summary>
    public Brush PrimaryBrush => Hex("#7c5cff");

    /// <summary>Second series (artists, clicks): neutral grey as in LinuxMGMT - a data series, not a state.</summary>
    public Brush SecondaryBrush => Hex("#9c9ca8");

    /// <summary>Third series (genres): teal - stands out from violet and grey.</summary>
    public Brush TertiaryBrush => Hex(IsDark ? "#2dd4bf" : "#0d9488");

    public Brush IdleBrush => Hex(IsDark ? CategoryPalette.Idle.Dark : CategoryPalette.Idle.Light);

    /// <summary>Step 1-5 of the sequential ramp; 0 = no data (neutral background).</summary>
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
