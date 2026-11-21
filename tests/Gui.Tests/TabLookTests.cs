using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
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
/// The tabs of both windows look like tabs (5c part 3, the user's choice: folder tabs as in Excel): each tab has an
/// edge on its left, top and right; the chosen tab's fill differs from the others'; and the chosen tab joins its page,
/// whose top edge shows under the other tabs and not under the chosen one. The pictures come from PrintWindow, which
/// draws a covered window as it is, so this runs without the screen. The colours compared are read from the window at
/// run time: the edge from the theme's edge brush, the page's fill from inside the page.
/// </summary>
public sealed class TabLookTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    public static IEnumerable<object[]> Looks() =>
        from window in new[] { "main", "settings" } from theme in new[] { "light", "dark" } from chosen in new[] { 0, 1 }
        select new object[] { window, theme, chosen };

    [Theory]
    [MemberData(nameof(Looks))]
    public void EachTabHasAnEdgeOnItsLeftTopAndRight(string kind, string theme, int chosen) => Look(kind, theme, chosen, look =>
    {
        foreach (var item in look.Items)
        {
            var box = look.Picture.Bounds(item);
            double dip = look.Dip;
            string name = $"{item.Header} ({theme}, tab {chosen} chosen)";
            // An edge is a line of the edge colour: down one column near each side, along one row near the top.
            Assert.True(look.Picture.ColumnNear(box.Left - dip, box.Left + 3 * dip, box.Top + 8 * dip, box.Bottom - 4 * dip, look.Edge), $"{name}: no left edge");
            Assert.True(look.Picture.ColumnNear(box.Right - 2 * dip, box.Right + 3 * dip, box.Top + 8 * dip, box.Bottom - 4 * dip, look.Edge), $"{name}: no right edge");
            Assert.True(look.Picture.RowNear(box.Top - dip, box.Top + 4 * dip, box.Left + box.Width * 0.2, box.Right - box.Width * 0.2, look.Edge), $"{name}: no top edge");
        }
    });

    [Theory]
    [MemberData(nameof(Looks))]
    public void TheChosenTabIsFilledLikeItsPageAndUnlikeTheOtherTab(string kind, string theme, int chosen) => Look(kind, theme, chosen, look =>
    {
        var chosenFill = look.Fill(look.Items[chosen]);
        var otherFill = look.Fill(look.Items[1 - chosen]);
        Assert.True(Picture.Distance(chosenFill, otherFill) > 5, $"the chosen tab's fill {chosenFill} is the other tab's {otherFill}");
        Assert.True(Picture.Distance(chosenFill, look.Page) <= 3, $"the chosen tab's fill {chosenFill} isn't the page's {look.Page}");
    });

    [Theory]
    [MemberData(nameof(Looks))]
    public void ThePageEdgeShowsUnderTheOtherTabAndNotUnderTheChosenOne(string kind, string theme, int chosen) => Look(kind, theme, chosen, look =>
    {
        double dip = look.Dip;
        var strip = look.Strip;
        var other = look.Picture.Bounds(look.Items[1 - chosen]);
        var mine = look.Picture.Bounds(look.Items[chosen]);
        Assert.True(look.Picture.RowNear(strip.Bottom - dip, strip.Bottom + 2 * dip, other.Left + other.Width * 0.2, other.Right - other.Width * 0.2, look.Edge),
            $"no page edge under the other tab ({theme}, tab {chosen} chosen)");
        for (double y = strip.Bottom - dip; y <= strip.Bottom + 3 * dip; y += 1)
        {
            var under = look.Picture.At(mine.Left + mine.Width / 2, y);
            Assert.True(Picture.Distance(under, look.Page) <= 3, $"under the chosen tab at row {y:0}: {under}, not the page's fill {look.Page} ({theme}, tab {chosen} chosen)");
        }
    });

    /// <summary>What the tests read from one window's picture.</summary>
    sealed record LookAt(Picture Picture, IReadOnlyList<TabItem> Items, Color Edge, Rect Strip, Color Page)
    {
        public double Dip => Picture.Scale;

        /// <summary>
        /// A tab's fill: the most common colour inside it, 4 units in from its sides (past its edge and accent line). A
        /// single point could land on the name's text.
        /// </summary>
        public Color Fill(TabItem item)
        {
            var box = Picture.Bounds(item);
            var counts = new Dictionary<Color, int>();
            for (double y = box.Top + 4 * Dip; y <= box.Bottom - 4 * Dip; y += 1)
                for (double x = box.Left + 4 * Dip; x <= box.Right - 4 * Dip; x += 1)
                    counts[Picture.At(x, y)] = counts.GetValueOrDefault(Picture.At(x, y)) + 1;
            return counts.MaxBy(c => c.Value).Key;
        }
    }

    void Look(string kind, string theme, int chosen, Action<LookAt> check) => Sta.Run(async () =>
    {
        var settings = new AppSettings { Theme = theme, Language = "en" };
        Window window = kind == "main"
            ? new MainWindow(new FixedSource(Samples.Outcomes()), settings, Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
            : new SettingsWindow(settings, Core.Output.Text.English, English, () => new SystemLook(false, false)) { TexconvVersion = _ => null };
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 40;
        window.Top = 40;
        window.Show();
        if (window is SettingsWindow dialog)
            await dialog.VersionShown;
        var tabs = (TabControl)window.FindName("Tabs");
        ((TabItem)tabs.Items[chosen]).IsSelected = true;
        Sta.Settle();
        var picture = Picture.Of(window);
        var strip = picture.Bounds(FindChild<TabPanel>(tabs)!);
        // The page's fill, inside the page, below the strip.
        var page = picture.At(strip.Left + 4 * picture.Scale, strip.Bottom + 5 * picture.Scale);
        try
        {
            check(new LookAt(picture, tabs.Items.Cast<TabItem>().ToList(), ((SolidColorBrush)window.Resources[Theme.EdgeKey]).Color, strip, page));
        }
        finally
        {
            window.Close();
        }
    });

    static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
                return found;
            if (FindChild<T>(child) is { } deeper)
                return deeper;
        }
        return null;
    }

    /// <summary>A window's picture from PrintWindow, frame included, with element bounds in its pixels.</summary>
    sealed class Picture
    {
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr handle, out Rect32 rect);

        [StructLayout(LayoutKind.Sequential)]
        struct Rect32
        {
            public int Left, Top, Right, Bottom;
        }

        readonly byte[] pixels;
        readonly int width, height;
        readonly Point origin;

        Picture(BitmapSource image, Point origin, double scale)
        {
            var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            width = bgra.PixelWidth;
            height = bgra.PixelHeight;
            pixels = new byte[width * height * 4];
            bgra.CopyPixels(pixels, width * 4, 0);
            this.origin = origin;
            Scale = scale;
        }

        /// <summary>Device pixels per WPF unit.</summary>
        public double Scale { get; }

        public static Picture Of(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            Assert.True(GetWindowRect(handle, out var rect));
            var image = ScreenshotTests.SteadyCapture(handle);
            Assert.Equal(rect.Right - rect.Left, image.PixelWidth);
            double scale = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice.M11;
            return new Picture(image, new Point(rect.Left, rect.Top), scale);
        }

        /// <summary>An element's bounds in the picture's pixels.</summary>
        public Rect Bounds(FrameworkElement element)
        {
            var a = element.PointToScreen(new Point(0, 0));
            var b = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
            return new Rect(new Point(a.X - origin.X, a.Y - origin.Y), new Point(b.X - origin.X, b.Y - origin.Y));
        }

        public Color At(double x, double y)
        {
            int i = ((int)Math.Round(y) * width + (int)Math.Round(x)) * 4;
            return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
        }

        public static int Distance(Color a, Color b) =>
            Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

        /// <summary>Whether some column from x0 to x1 is near <paramref name="colour"/> on at least 80% of rows y0 to y1.</summary>
        public bool ColumnNear(double x0, double x1, double y0, double y1, Color colour)
        {
            for (int x = (int)x0; x <= (int)x1; x++)
            {
                int rows = 0, near = 0;
                for (int y = (int)y0; y <= (int)y1; y++, rows++)
                    near += Distance(At(x, y), colour) <= 24 ? 1 : 0;
                if (rows > 0 && near >= rows * 0.8)
                    return true;
            }
            return false;
        }

        /// <summary>Whether some row from y0 to y1 is near <paramref name="colour"/> on at least 80% of columns x0 to x1.</summary>
        public bool RowNear(double y0, double y1, double x0, double x1, Color colour)
        {
            for (int y = (int)y0; y <= (int)y1; y++)
            {
                int columns = 0, near = 0;
                for (int x = (int)x0; x <= (int)x1; x++, columns++)
                    near += Distance(At(x, y), colour) <= 24 ? 1 : 0;
                if (columns > 0 && near >= columns * 0.8)
                    return true;
            }
            return false;
        }
    }
}
