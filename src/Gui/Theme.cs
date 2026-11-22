using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ERConventionChecker.Core.Settings;
using Microsoft.Win32;

namespace ERConventionChecker.Gui;

/// <summary>What the theme depends on in Windows: dark mode for apps, and high contrast.</summary>
sealed record SystemLook(bool Dark, bool HighContrast)
{
    /// <summary>Reads Windows' settings: AppsUseLightTheme 0 means dark.</summary>
    public static SystemLook Read()
    {
        bool dark = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            dark = key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
        }
        return new SystemLook(dark, SystemParameters.HighContrast);
    }
}

/// <summary>
/// The window's look: the Fluent theme mode, the tag and band colours, and the title bar. High contrast gets the
/// classic theme (ThemeMode None), because the Fluent theme is reported to fail there.
/// </summary>
static class Theme
{
    /// <summary>The resource keys of the colours the windows use, with their light and dark values.</summary>
    static readonly (string Key, Color Light, Color Dark)[] Colours =
    {
        ("Tag.Pass.Back", Rgb(0xE3F1DF), Rgb(0x1E3A1A)), ("Tag.Pass.Fore", Rgb(0x2E6B1F), Rgb(0xA6D99A)),
        ("Tag.Review.Back", Rgb(0xFFE3CC), Rgb(0x4D2600)), ("Tag.Review.Fore", Rgb(0x8A3A00), Rgb(0xFFC28F)),
        ("Tag.Fail.Back", Rgb(0xFBE3E1), Rgb(0x5C1E19)), ("Tag.Fail.Fore", Rgb(0xA1261B), Rgb(0xFFB4AB)),
        ("Tag.Inconclusive.Back", Rgb(0xFCEFD6), Rgb(0x4A3500)), ("Tag.Inconclusive.Fore", Rgb(0x7A4F00), Rgb(0xFFD480)),
        ("Tag.Info.Back", Rgb(0xECECEC), Rgb(0x3A3A3A)), ("Tag.Info.Fore", Rgb(0x4F4F4F), Rgb(0xD0D0D0)),
        // Confidence: one blue, from dark (High) to light (Low) in the light theme, and from bright to dim in the dark.
        ("Tag.High.Back", Rgb(0x1F4E9A), Rgb(0x5B8EE0)), ("Tag.High.Fore", Rgb(0xFFFFFF), Rgb(0x0B1A33)),
        ("Tag.Medium.Back", Rgb(0x4470B8), Rgb(0x2A4A7A)), ("Tag.Medium.Fore", Rgb(0xFFFFFF), Rgb(0xE3ECFA)),
        ("Tag.Low.Back", Rgb(0xD6E3F7), Rgb(0x1E2E48)), ("Tag.Low.Fore", Rgb(0x1F4E9A), Rgb(0xA9C4EE)),
        ("Band.Back", Rgb(0xFCEFD6), Rgb(0x4A3500)), ("Band.Fore", Rgb(0x5C3C00), Rgb(0xFFE2A8)),
        // The shades of file groups in the result list, by turns.
        ("Group.Shade.Even", Rgb(0xFBFBFB), Rgb(0x262626)), ("Group.Shade.Odd", Rgb(0xEDF1F6), Rgb(0x30343B)),
        // Fluent's key for the edge of buttons (and of the grid and drop-down lists, which share it), made stronger
        // than its faint default so buttons stand out from the window. Fluent's button template was seen to draw its
        // edge from this key, not from ButtonBorderBrush. The fill and the disabled look stay Fluent's.
        (EdgeKey, Rgb(0x8A8A8A), Rgb(0x8C8C8C)),
    };

    /// <summary>The Fluent resource key of the control edge colour this theme sets.</summary>
    public const string EdgeKey = "ControlElevationBorderBrush";

    /// <summary>
    /// Fluent keys set in the dark theme only. Fluent colours a selected DataGrid cell with the lightest shade of the
    /// Windows accent and black text in dark, which is glaring (a pale pink for a red accent); here it is a calm slate
    /// with white text, and an accent bar in the tick cell marks the selection (<c>TickCellDark</c> in the main window's
    /// XAML). The light theme keeps Fluent's own value, which follows the accent, so these keys are removed there.
    /// </summary>
    static readonly (string Key, Color Dark)[] DarkOnly =
    {
        ("DataGridRowSelectedBackgroundThemeBrush", Rgb(0x3B4A61)),
        ("DataGridRowSelectedForegroundThemeBrush", Rgb(0xFFFFFF)),
    };
    /// <summary>The colour pairs (background, text) that must read clearly, by key prefix.</summary>
    public static IEnumerable<string> PairPrefixes =>
        Colours.Where(c => c.Key.EndsWith(".Back", StringComparison.Ordinal)).Select(c => c.Key[..^".Back".Length]);

    /// <summary>A colour of a theme, by its key.</summary>
    public static Color ColourOf(string key, bool dark)
    {
        var entry = Colours.Single(c => c.Key == key);
        return dark ? entry.Dark : entry.Light;
    }

    /// <summary>Whether a setting shows dark: "dark", or "system" while Windows is in dark mode.</summary>
    public static bool IsDark(string setting, SystemLook system) =>
        !system.HighContrast && setting switch
        {
            AppSettings.DarkTheme => true,
            AppSettings.LightTheme => false,
            _ => system.Dark,
        };

    /// <summary>The Fluent theme mode for a setting; None (classic) under high contrast.</summary>
    public static ThemeMode ModeFor(string setting, SystemLook system) =>
        system.HighContrast ? ThemeMode.None
        : setting switch
        {
            AppSettings.DarkTheme => ThemeMode.Dark,
            AppSettings.LightTheme => ThemeMode.Light,
            _ => ThemeMode.System,
        };

    /// <summary>Sets a window's theme mode and colours, and its title bar once it has a handle.</summary>
    public static bool Apply(Window window, string setting, SystemLook system)
    {
        bool dark = IsDark(setting, system);
        foreach (var (key, light, darkColour) in Colours)
            window.Resources[key] = Frozen(dark ? darkColour : light);
        foreach (var (key, darkColour) in DarkOnly)
        {
            if (dark)
                window.Resources[key] = Frozen(darkColour);
            else
                window.Resources.Remove(key);
        }
        // Set after the colours: on a window whose resources come from XAML, a later change to them was seen to reset
        // ThemeMode to None (found by the window tests).
        window.ThemeMode = ModeFor(setting, system);
        SetTitleBar(window, dark);
        return dark;
    }

    /// <summary>
    /// Asks Windows for a dark or light title bar (DWMWA_USE_IMMERSIVE_DARK_MODE, Windows 10 2004 and later). A window
    /// without a handle yet, or a Windows that doesn't know the attribute, keeps its title bar as it is.
    /// </summary>
    public static void SetTitleBar(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
            return;
        int value = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref value, sizeof(int));
        // A shown window kept its caption's old colour until its activation changed (found by the part 3 hand run;
        // SWP_FRAMECHANGED didn't redraw it). Telling the frame it is inactive, then as it really is, draws it again.
        bool active = GetForegroundWindow() == handle;
        SendMessage(handle, WmNcActivate, (IntPtr)(active ? 0 : 1), IntPtr.Zero);
        SendMessage(handle, WmNcActivate, (IntPtr)(active ? 1 : 0), IntPtr.Zero);
    }

    const int WmNcActivate = 0x0086;

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    static SolidColorBrush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }
}
