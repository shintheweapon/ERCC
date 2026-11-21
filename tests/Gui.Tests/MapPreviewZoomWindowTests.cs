using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The lit preview's zoom in the window (5c part 5, commit 2): a wheel over one picture zooms both by one transform, a
/// drag moves both, a double-click (its handler) returns to the whole map, another map resets the zoom and a language
/// switch keeps it, the zoom level shows after the first caption only above 1x, and the notes stay in view with the zoom
/// note. WPF's mouse events can't be given a position in code, so these call the window's handlers through its seams
/// (<see cref="MapPreviewWindow.ZoomAt"/>, <see cref="MapPreviewWindow.DragBy"/>, <see cref="MapPreviewWindow.ResetZoom"/>);
/// the real mouse is in RealInputTests (opt-in). Every window gets a recorded crash log and caught messages. The windows
/// are shown, so this class is run only when the user says so.
/// </summary>
public sealed class MapPreviewZoomWindowTests : IDisposable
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

    AppSettings Settings() => new() { TexconvPath = File("texconv.exe"), Language = AppSettings.EnglishLanguage };

    /// <summary>A main window with a fixable map (two pictures) and a passed one (one picture), each read as the bump.</summary>
    async Task<(MainWindow Window, string Fixable, string Passed, AppSettings Settings)> Shown()
    {
        string fixable = File("a_n.dds"), passed = File("b_n.dds");
        var settings = Settings();
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), settings,
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40, Width = 1000, Height = 700,
            MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds"), MapWindowTests.MapOutcome("b_n.dds", Verdict.Pass) }),
            MapPreviews = new FakePreviews { Answer = (_, fix) => FakePreviews.Bump(fix) },
            PreviewOpensItself = true,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        await window.CheckAsync(new[] { fixable, passed });
        window.ShowTab(1);
        Sta.Settle();
        return (window, fixable, passed, settings);
    }

    static async Task Select(MainWindow window, string path)
    {
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == path && r.SourceOf == null);
        Sta.Settle();
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
    }

    static Matrix MatrixOf(Transform transform) => transform.Value;

    [Fact]
    public void AWheelOverOnePictureZoomsBothByOneTransform() => Sta.Run(async () =>
    {
        var (window, fixable, _, _) = await Shown();
        await Select(window, fixable);
        var preview = window.PreviewWindow!;
        Assert.Equal(1, preview.ZoomScale);
        Assert.Null(preview.ZoomLabelShown);
        // Four notches at the top left corner of the first picture's box: 1.25^4 = 2.44140625, no shift.
        preview.ZoomAt(0, new Point(0, 0), 4);
        Sta.Settle();
        Assert.Equal(2.44140625, preview.ZoomScale);
        var transforms = preview.PictureTransforms;
        Assert.Equal(2, transforms.Count);
        Assert.Same(transforms[0], transforms[1]);
        Assert.Equal(new Matrix(2.44140625, 0, 0, 2.44140625, 0, 0), MatrixOf(transforms[0]));
        // The level after the first caption only, rounded to one decimal.
        Assert.Equal("2.4x", preview.ZoomLabelShown);
        Assert.Equal(new[] { "Before the layout fix  ·  2.4x", "After the layout fix: green inverted" }, preview.CaptionsShown);
        window.Close();
    });

    [Fact]
    public void ADragMovesBothAndADoubleClickReturnsToTheWholeMap() => Sta.Run(async () =>
    {
        var (window, fixable, _, _) = await Shown();
        await Select(window, fixable);
        var preview = window.PreviewWindow!;
        preview.ZoomAt(0, new Point(0, 0), 4);
        preview.DragBy(new Vector(-30, -20));
        Sta.Settle();
        var shifted = MatrixOf(preview.PictureTransforms[0]);
        Assert.Equal((-30.0, -20.0), (shifted.OffsetX, shifted.OffsetY));
        Assert.Same(preview.PictureTransforms[0], preview.PictureTransforms[1]);
        preview.ResetZoom();
        Sta.Settle();
        Assert.Equal(1, preview.ZoomScale);
        Assert.Equal(Matrix.Identity, MatrixOf(preview.PictureTransforms[0]));
        Assert.Null(preview.ZoomLabelShown);
        Assert.Equal(new[] { "Before the layout fix", "After the layout fix: green inverted" }, preview.CaptionsShown);
        window.Close();
    });

    [Fact]
    public void AnotherMapResetsTheZoomAndALanguageSwitchKeepsIt() => Sta.Run(async () =>
    {
        var (window, fixable, passed, settings) = await Shown();
        await Select(window, fixable);
        var preview = window.PreviewWindow!;
        preview.ZoomAt(0, new Point(0, 0), 4);
        window.ApplySettings(settings with { Language = AppSettings.ChineseLanguage });
        Sta.Settle();
        Assert.Equal(2.44140625, preview.ZoomScale);
        Assert.Equal("2.4倍", preview.ZoomLabelShown);
        Assert.Equal(new[] { "修正前  ·  2.4倍", "修正后：绿色通道翻转" }, preview.CaptionsShown);
        await Select(window, passed);
        Assert.Equal(1, preview.ZoomScale);
        Assert.Null(preview.ZoomLabelShown);
        Assert.Equal(Matrix.Identity, MatrixOf(preview.PictureTransforms[0]));
        window.Close();
    });

    [Fact]
    public void TheNotesStayInViewWithTheZoomNote() => Sta.Run(async () =>
    {
        var (window, fixable, passed, settings) = await Shown();
        foreach (var language in new[] { AppSettings.EnglishLanguage, AppSettings.ChineseLanguage })
        {
            window.ApplySettings(settings with { Language = language });
            foreach (var map in new[] { fixable, passed })
            {
                await Select(window, map);
                var preview = window.PreviewWindow!;
                Assert.Equal(language == AppSettings.EnglishLanguage
                    ? "Scroll over a picture to zoom, drag to move it, double-click to see the whole map."
                    : "在图片上滚动滚轮可缩放，拖动可移动，双击可查看整张贴图。", preview.NotesShown[^1]);
                foreach (var (width, height) in new[] { (420.0, 700.0), (preview.MinWidth, preview.MinHeight) })
                {
                    (preview.Width, preview.Height) = (width, height);
                    Assert.True(preview.NotesInView, $"{language}, {Path.GetFileName(map)} at {width} x {height}: notes out of view");
                    Assert.All(preview.PictureHeights, h => Assert.True(h >= 120, $"{language} at {width} x {height}: a picture is {h:F0} DIPs high"));
                }
            }
        }
        window.Close();
    });
}
