using System.Globalization;
using System.IO;
using System.Windows;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Remove highlighted files (5c part 6) with the real mouse: a click and a Ctrl+click highlight rows of two files, and a
/// click on the button takes both off the list. Opt-in (ERCC_SCREENSHOTS): it moves the pointer and needs the window in
/// front. In a class of its own, so RealInputTests doesn't grow past its 607 lines.
/// </summary>
[Collection(Desktop.Name)]
public sealed class RemoveRealInputTests : IDisposable
{
    readonly Samples samples = new();
    readonly List<string> messages = new();
    readonly RecordingLog crashes = new();

    public void Dispose()
    {
        samples.Dispose();
        Assert.True(crashes.Entries.Count == 0, string.Join("\n", crashes.Entries.Select(e => $"{e.Action}: {e.Error}")));
        Assert.Empty(messages);
    }

    [ScreenshotFact]
    public void AClickAndACtrlClickHighlightTwoFilesAndTheButtonRemovesBoth() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = new MainWindow(new FixedSource(outcomes), new AppSettings { Theme = AppSettings.SystemTheme },
            Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        var paths = samples.Files(outcomes).Select(Path.GetFullPath).ToArray();
        await window.CheckAsync(paths);
        Sta.Settle();
        try
        {
            var first = window.Rows.Items.First(r => r.Group.Path == paths[0] && r.Row.Result != null);
            var second = window.Rows.Items.First(r => r.Group.Path == paths[1] && r.Row.Result != null);
            await RealMouse.Click(RealInputTests.Container(window, first));
            await RealMouse.Click(RealInputTests.Container(window, second), control: true);
            Assert.Equal(2, window.Grid.SelectedItems.Count);
            await RealMouse.Click(window.FlverList.Remove);
            Assert.Equal(new[] { paths[2] }, window.ListedFiles);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// Both tabs at the window's smallest size, in both languages: Remove highlighted files ends inside the list (it is
    /// always shown), and the pictures are saved to look at.
    /// </summary>
    [ScreenshotFact]
    public void BothTabsAtTheSmallestWidthShowTheButton() => Sta.Run(async () =>
    {
        string folder = Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS")!;
        foreach (var language in new[] { "en", "zh-CN" })
        {
            var outcomes = Samples.Outcomes();
            var window = new MainWindow(new FixedSource(outcomes), new AppSettings { Language = language, Theme = "light" },
                Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
            {
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            };
            window.ShowMessage = messages.Add;
            window.CrashLog = crashes;
            window.Show();
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            await window.CheckAsync(samples.Files(outcomes));
            try
            {
                foreach (var (tab, list) in new[] { (0, window.FlverList), (1, window.MapList) })
                {
                    window.ShowTab(tab);
                    Sta.Settle();
                    list.UpdateLayout();
                    var right = list.Remove.TranslatePoint(new Point(list.Remove.ActualWidth, 0), list).X;
                    Assert.True(right <= list.ActualWidth, $"{language}, tab {tab}: the button ends at {right:F0}, the list at {list.ActualWidth:F0}");
                    var picture = ScreenshotTests.SteadyCapture(new System.Windows.Interop.WindowInteropHelper(window).Handle);
                    Assert.False(ScreenshotTests.IsBlank(picture));
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
                    using var file = File.Create(Path.Combine(folder, $"main_smallest_tab{tab}_{language}.png"));
                    encoder.Save(file);
                }
            }
            finally
            {
                window.Close();
            }
        }
    });
}
