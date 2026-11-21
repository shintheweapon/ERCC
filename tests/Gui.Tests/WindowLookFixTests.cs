using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Two things part 3's hand run found (5c part 4, fixed on the user's word):
/// <list type="bullet">
/// <item>after a theme switch, the main window's title bar kept its old colour until the window's activation changed;
/// a switched window's caption must match a window opened in that theme;</item>
/// <item>in English the Confidence header read "Confidenc"; every column header's title must fit beside its funnel,
/// inside the column, in both languages and both lists.</item>
/// </list>
/// The pictures come from PrintWindow, which draws a covered window as it is, so this runs without the screen.
/// </summary>
public sealed class WindowLookFixTests : IDisposable
{
    static readonly CultureInfo EnglishSystem = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    MainWindow Open(string theme, string language)
    {
        var window = new MainWindow(new FixedSource(Samples.Outcomes()), new AppSettings { Theme = theme, Language = language },
            Path.Combine(samples.Folder, "settings.json"), EnglishSystem, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 40,
            Top = 40,
        };
        window.Show();
        Sta.Settle();
        return window;
    }

    /// <summary>The caption's colour: the middle of the title bar, 10 pixels down, where no text or button is.</summary>
    static Color Caption(Window window)
    {
        var picture = new FormatConvertedBitmap(ScreenshotTests.Capture(new WindowInteropHelper(window).Handle), PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        picture.CopyPixels(new Int32Rect(picture.PixelWidth / 2, 10, 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    [Theory]
    [InlineData("light", "dark")]
    [InlineData("dark", "light")]
    public void AfterAThemeSwitchTheTitleBarIsTheNewThemes(string from, string to) => Sta.Run(() =>
    {
        // The expected colour comes from a window opened in the new theme, not from the code that switches.
        var fresh = Open(to, AppSettings.EnglishLanguage);
        var expected = Caption(fresh);
        fresh.Close();
        var before = Open(from, AppSettings.EnglishLanguage);
        var old = Caption(before);
        Assert.NotEqual(expected, old);
        before.ApplySettings(new AppSettings { Theme = to, Language = AppSettings.EnglishLanguage });
        Sta.Settle();
        var after = Caption(before);
        before.Close();
        Assert.True(after == expected, $"after switching from {from} to {to} the caption is {after}, a window opened {to} has {expected}");
    });

    [Theory]
    [InlineData(AppSettings.EnglishLanguage, null)]
    [InlineData(AppSettings.ChineseLanguage, null)]
    [InlineData(AppSettings.ChineseLanguage, AppSettings.EnglishLanguage)]
    public void EveryColumnTitleFitsBesideItsFunnel(string opened, string? switchedTo) => Sta.Run(() =>
    {
        var window = Open("light", opened);
        string language = switchedTo ?? opened;
        try
        {
            if (switchedTo != null)
            {
                window.ApplySettings(new AppSettings { Theme = "light", Language = switchedTo });
                Sta.Settle();
            }
            foreach (int tab in new[] { 0, 1 })
            {
                window.ShowTab(tab);
                Sta.Settle();
                var list = (ResultList)window.FindName(tab == 0 ? "FlverList" : "MapList");
                foreach (var header in list.FilterHeaders.Append(list.TickFilterHeader).Where(h => h.IsVisible))
                {
                    var (title, funnel) = header.Parts;
                    var column = Ancestor<DataGridColumnHeader>(header);
                    // The width the title needs, measured with nothing to hold it in.
                    var free = new TextBlock { Text = title.Text, FontFamily = title.FontFamily, FontSize = title.FontSize, FontWeight = title.FontWeight };
                    free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    // The room the header's panel gives the title: what is left beside the funnel and its margin.
                    double room = LayoutInformation.GetLayoutSlot(title).Width;
                    double funnelLeft = funnel.TranslatePoint(new Point(), column).X;
                    string name = $"\"{title.Text}\" ({language}, tab {tab})";
                    Assert.True(free.DesiredSize.Width <= room + 0.5, $"{name} needs {free.DesiredSize.Width:0.#}, has {room:0.#} beside its funnel");
                    Assert.True(funnelLeft + funnel.ActualWidth <= column.ActualWidth + 0.5,
                        $"{name}: the funnel ends at {funnelLeft + funnel.ActualWidth:0.#}, past the column's {column.ActualWidth:0.#}");
                }
            }
        }
        finally
        {
            window.Close();
        }
    });

    static T Ancestor<T>(DependencyObject child) where T : DependencyObject
    {
        for (var node = VisualTreeHelper.GetParent(child); node != null; node = VisualTreeHelper.GetParent(node))
            if (node is T found)
                return found;
        throw new InvalidOperationException($"no {typeof(T).Name} above the header");
    }
}
