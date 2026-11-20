using System.Globalization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ERConventionChecker.Core.Settings;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The screenshot harness's capture shows the window as it is now, not as it was: each Settings tab, captured right
/// after it is selected, gives its own picture, and the same tab gives the same picture again. Why (5c part 2): the
/// harness saved a tab's picture showing the tab before it, and no test checked what a picture shows. PrintWindow
/// draws a covered window as it is (a probe compared covered and open captures below the title bar), so this runs
/// without the screen.
/// </summary>
public sealed class SteadyCaptureTests
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>A capture's pixels below the title bar, whose look follows whether the window has the focus.</summary>
    static byte[] Body(BitmapSource image)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int top = bgra.PixelHeight / 10, stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * (bgra.PixelHeight - top)];
        bgra.CopyPixels(new Int32Rect(0, top, bgra.PixelWidth, bgra.PixelHeight - top), pixels, stride, 0);
        return pixels;
    }

    [Fact]
    public void EachTabCapturedRightAfterItIsSelectedGivesItsOwnPicture() => Sta.Run(async () =>
    {
        var dialog = new SettingsWindow(new AppSettings { Theme = "light" }, Strings.English, English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            TexconvVersion = _ => null,
        };
        dialog.Show();
        await dialog.VersionShown;
        var handle = new WindowInteropHelper(dialog).Handle;
        var first = new List<byte[]>();
        foreach (var tab in dialog.TabItems)
        {
            tab.IsSelected = true;
            Sta.Settle();
            first.Add(Body(ScreenshotTests.SteadyCapture(handle)));
        }
        for (int i = 0; i < first.Count; i++)
            for (int j = i + 1; j < first.Count; j++)
                Assert.False(first[i].AsSpan().SequenceEqual(first[j]), $"tabs {i} and {j} gave one picture");
        // Round again: each tab gives the picture it gave before.
        for (int i = 0; i < first.Count; i++)
        {
            dialog.TabItems[i].IsSelected = true;
            Sta.Settle();
            Assert.True(Body(ScreenshotTests.SteadyCapture(handle)).AsSpan().SequenceEqual(first[i]), $"tab {i} gave another picture the second time");
        }
        dialog.Close();
    });
}
