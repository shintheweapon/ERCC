using System.Globalization;
using System.IO;
using System.Windows;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The lit preview's size and place (5c part 5 follow-up, the hand run's findings 1 and 2): the notes stay in view at
/// the first size, the smallest size and maximised, in both languages; the pictures keep at least 120 DIPs at the
/// smallest size and grow when maximised; and the window opens inside its main window's screen, here the main screen,
/// whose work area WPF reads itself (<see cref="SystemParameters.WorkArea"/>). Every window gets a recorded crash log
/// and caught messages; the class fails on a crash. The windows are shown, so this class is run only when the user
/// says so.
/// </summary>
public sealed class MapPreviewLayoutTests(Xunit.Abstractions.ITestOutputHelper log) : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly List<string> messages = new();
    readonly RecordingLog crashes = new();

    public void Dispose()
    {
        samples.Dispose();
        Assert.True(crashes.Entries.Count == 0, string.Join("\n", crashes.Entries.Select(e => $"{e.Action}: {e.Error}")));
        Assert.Empty(messages);
    }

    string File(string name)
    {
        string path = Path.Combine(samples.Folder, name);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    AppSettings Settings(string language) =>
        new() { TexconvPath = File("texconv.exe"), Language = language };

    /// <summary>A main window at <paramref name="left"/>, with a fixable map and a passed one checked, and a 512 read for each.</summary>
    async Task<(MainWindow Window, string Fixable, string Passed)> Shown(string language = AppSettings.EnglishLanguage, double left = 40)
    {
        string fixable = File("a_n.dds"), passed = File("b_n.dds");
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), Settings(language),
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = left, Top = 40, Width = 1000, Height = 700,
            MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds"), MapWindowTests.MapOutcome("b_n.dds", Verdict.Pass) }),
            MapPreviews = new FakePreviews
            {
                Answer = (_, fix) => new MapPreview("sample", 512, 512, new byte[512 * 512], fix != null ? new byte[512 * 512] : null, null, null),
            },
            PreviewOpensItself = true,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        await window.CheckAsync(new[] { fixable, passed });
        window.ShowTab(1);
        Sta.Settle();
        return (window, fixable, passed);
    }

    static async Task Select(MainWindow window, string path)
    {
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == path && r.SourceOf == null);
        Sta.Settle();
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
    }

    [Fact]
    public void TheNotesStayInViewAtTheFirstTheSmallestAndTheMaximisedSize() => Sta.Run(async () =>
    {
        foreach (var language in new[] { AppSettings.EnglishLanguage, AppSettings.ChineseLanguage })
        {
            var (window, fixable, passed) = await Shown(language);
            foreach (var map in new[] { fixable, passed })
            {
                await Select(window, map);
                var preview = window.PreviewWindow!;
                preview.WindowState = WindowState.Normal;
                preview.Width = 420;
                preview.Height = 700;
                Assert.True(preview.NotesInView, $"{language}, {Path.GetFileName(map)}: notes out of view at the first size");
                preview.Width = preview.MinWidth;
                preview.Height = preview.MinHeight;
                Assert.True(preview.NotesInView, $"{language}, {Path.GetFileName(map)}: notes out of view at the smallest size");
                preview.WindowState = WindowState.Maximized;
                Assert.True(preview.NotesInView, $"{language}, {Path.GetFileName(map)}: notes out of view maximised");
                preview.WindowState = WindowState.Normal;
            }
            window.Close();
            Sta.Settle();
        }
    });

    [Fact]
    public void APictureKeeps120DipsAtTheSmallestSizeAndGrowsWhenMaximised() => Sta.Run(async () =>
    {
        var (window, fixable, passed) = await Shown();
        foreach (var map in new[] { fixable, passed })
        {
            await Select(window, map);
            var preview = window.PreviewWindow!;
            preview.Width = 420;
            preview.Height = 700;
            double first = preview.PictureHeights.Max();
            preview.WindowState = WindowState.Maximized;
            double maximised = preview.PictureHeights.Max();
            preview.WindowState = WindowState.Normal;
            Assert.True(maximised > first + 100, $"{Path.GetFileName(map)}: {first:F0} DIPs at the first size, {maximised:F0} maximised");
            Assert.Equal(640, preview.MinHeight);
            preview.Width = preview.MinWidth;
            preview.Height = preview.MinHeight;
            Assert.All(preview.PictureHeights, h => Assert.True(h >= 120, $"{Path.GetFileName(map)}: a picture is {h:F0} DIPs high at the smallest size"));
        }
        window.Close();
    });

    /// <summary>
    /// Each caption sits under its picture, also when two pictures are as wide as they can be and leave height spare (the
    /// commit 1 screenshots showed the captions at the bottom of that space, far from their pictures).
    /// </summary>
    [Fact]
    public void EachCaptionSitsUnderItsPictureAtEverySize() => Sta.Run(async () =>
    {
        var (window, fixable, passed) = await Shown();
        foreach (var map in new[] { fixable, passed })
        {
            await Select(window, map);
            var preview = window.PreviewWindow!;
            foreach (var (width, height, state) in new[] { (420.0, 700.0, WindowState.Normal), (300.0, 600.0, WindowState.Normal), (420.0, 700.0, WindowState.Maximized) })
            {
                preview.WindowState = WindowState.Normal;
                (preview.Width, preview.Height) = (width, height);
                preview.WindowState = state;
                Assert.All(preview.CaptionGaps, gap => Assert.True(gap >= 0 && gap <= 10,
                    $"{Path.GetFileName(map)} at {width} x {height} {state}: the caption is {gap:F0} DIPs below its picture"));
            }
            preview.WindowState = WindowState.Normal;
        }
        window.Close();
    });

    /// <summary>
    /// The zoom note sits right under the captions, where the zooming happens, above the divider, centred and in the
    /// secondary grey (the user's choice, 2026-11-23); it was the last note at the bottom.
    /// </summary>
    [Fact]
    public void TheZoomNoteSitsUnderTheCaptionsAtEverySize() => Sta.Run(async () =>
    {
        foreach (var language in new[] { AppSettings.EnglishLanguage, AppSettings.ChineseLanguage })
        {
            var (window, fixable, passed) = await Shown(language);
            foreach (var map in new[] { fixable, passed })
            {
                await Select(window, map);
                var preview = window.PreviewWindow!;
                foreach (var (width, height, state) in new[]
                         {
                             (420.0, 700.0, WindowState.Normal), (preview.MinWidth, preview.MinHeight, WindowState.Normal), (420.0, 700.0, WindowState.Maximized),
                         })
                {
                    preview.WindowState = WindowState.Normal;
                    (preview.Width, preview.Height) = (width, height);
                    preview.WindowState = state;
                    string where = $"{language}, {Path.GetFileName(map)} at {width} x {height} {state}";
                    double gap = preview.ZoomNoteGap;
                    Assert.True(gap >= 0 && gap <= 10, $"{where}: the zoom note is {gap:F0} DIPs below the captions");
                    Assert.True(preview.ZoomNoteAboveDivider, $"{where}: the zoom note is below the divider");
                    Assert.Equal((TextAlignment.Center, true), preview.ZoomNoteLook);
                }
                preview.WindowState = WindowState.Normal;
            }
            window.Close();
            Sta.Settle();
        }
    });

    [Fact]
    public void NearItsScreensRightEdgeTheMainWindowGetsThePreviewOnTheSameScreen() => Sta.Run(async () =>
    {
        // The main window ends 20 DIPs before the main screen's right edge, as in the hand run.
        var work = SystemParameters.WorkArea;
        var (window, fixable, _) = await Shown(left: work.Right - 1000 - 20);
        await Select(window, fixable);
        var preview = window.PreviewWindow!;
        var place = new Rect(preview.Left, preview.Top, preview.ActualWidth, preview.ActualHeight);
        log.WriteLine($"main {window.Left},{window.Top} {window.ActualWidth}x{window.ActualHeight}; preview {place}; work {work}");
        // No room on the right (20 DIPs), so to its left: the main window's left minus 420, at its top. (Windows was seen to
        // move a window placed where, to this app, no screen is, so "inside the work area" alone didn't catch the old place.)
        Assert.Equal(window.Left - 420, preview.Left, 3);
        Assert.Equal(40, preview.Top, 3);
        Assert.True(work.Contains(place), $"the preview at {place} is not inside the main screen's work area {work}");
        window.Close();
    });
}
