using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The lit preview window (phase 5c part 5, commit B): it opens by itself on the first single-map selection (when the
/// app turns that on), follows later selections, isn't opened again by a selection once closed, the Lit preview button
/// opens it, and it closes with the main window; and what it shows for each kind of map and state. The reader is a fake (MapPreviewFakes.cs)
/// that records what it is asked and can hold a read until the test lets it go. Expected texts are written out here in
/// both languages. Every window gets a recorded crash log and caught messages; the class fails on a crash. The windows
/// are shown, so this class is run only when the user says so.
/// </summary>
public sealed class MapPreviewWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly List<string> messages = new();
    readonly RecordingLog crashes = new();
    SystemLook look = new(false, false);

    public void Dispose()
    {
        samples.Dispose();
        Assert.True(crashes.Entries.Count == 0, string.Join("\n", crashes.Entries.Select(e => $"{e.Action}: {e.Error}")));
        Assert.Empty(messages);
    }

    const string Notes = "Reference: a raised bump, lit the same way|The light comes from the top left (the spotlight).|"
        + "The bump is raised: bright on its top left, shaded on its bottom right.|Raised details in the map should look like the bump. "
        + "Details lit the other way round (bright on the bottom right) will look dented in the game.|"
        + "Scroll over a picture to zoom, drag to move it, double-click to see the whole map.";

    const string Correct = "Correct layout: the layout check passed, no fix needed. Raised details should still look like the bump.";
    const string Unsure = "The layout check couldn't tell: compare the map with the bump.";

    string File(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(samples.Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    string SettingsPath => Path.Combine(samples.Folder, "settings.json");

    AppSettings Settings() => new() { TexconvPath = File("tools/texconv.exe"), Language = AppSettings.EnglishLanguage };

    MainWindow Window(IResultSource maps, FakePreviews previews, bool opensItself = true, AppSettings? settings = null, Func<string?>? pick = null)
    {
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), settings ?? Settings(), SettingsPath, English, () => look)
        {
            MapSource = maps,
            MapPreviews = previews,
            PreviewOpensItself = opensItself,
            PickSourceFile = pick!,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        return window;
    }

    MainWindow Window(IReadOnlyList<ResultsJson.FileOutcome> maps, FakePreviews previews, bool opensItself = true) =>
        Window(new FixedSource(maps), previews, opensItself);

    static ResultsJson.FileOutcome Fixable(string name) => MapWindowTests.MapOutcome(name);

    static ResultsJson.FileOutcome Passed(string name) => MapWindowTests.MapOutcome(name, Verdict.Pass);

    /// <summary>A map whose layout test was a tie: Inconclusive, no fix.</summary>
    static ResultsJson.FileOutcome Tie(string name)
    {
        var outcome = MapWindowTests.MapOutcome(name);
        return outcome with
        {
            Results = outcome.Results.Select(r => r.CheckId == LayoutCheck.Id ? r with { Verdict = Verdict.Inconclusive, Confidence = null, DetailKey = "layout.tie" } : r).ToList(),
        };
    }

    /// <summary>A map with no layout row (as when the checks stop early).</summary>
    static ResultsJson.FileOutcome NoLayout(string name)
    {
        var outcome = MapWindowTests.MapOutcome(name);
        return outcome with { Results = outcome.Results.Where(r => r.CheckId != LayoutCheck.Id).ToList() };
    }

    async Task<MainWindow> Shown(MainWindow window, params string[] files)
    {
        window.Show();
        await window.CheckAsync(files);
        window.ShowTab(1);
        Sta.Settle();
        return window;
    }

    /// <summary>Selects the own first row of each file (or, with <paramref name="source"/>, a DDS's source line), then waits for the preview's read.</summary>
    static async Task Select(MainWindow window, params string[] paths)
    {
        var grid = window.MapList.Grid;
        grid.SelectedItems.Clear();
        foreach (var path in paths)
            grid.SelectedItems.Add(window.MapList.Rows.Items.First(r => string.Equals(r.Group.Path, path, StringComparison.OrdinalIgnoreCase) && r.SourceOf == null));
        Sta.Settle();
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static byte FirstGrey(BitmapSource picture)
    {
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight];
        picture.CopyPixels(pixels, picture.PixelWidth, 0);
        return pixels[0];
    }

    // ---- Opening and closing ----

    [Fact]
    public void ItOpensOnTheFirstSingleSelectionFollowsLaterOnesAndAfterACloseOnlyTheButtonOpensIt() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Fixable("a_n.dds"), Passed("b_n.dds") }, previews), a, b);
        Assert.Null(window.PreviewWindow);
        await Select(window, a);
        var preview = window.PreviewWindow;
        Assert.NotNull(preview);
        Assert.True(preview!.IsVisible, "not shown");
        Assert.Same(window, preview.Owner);
        Assert.True(preview.ShowInTaskbar, "no taskbar button");
        Assert.Equal(ResizeMode.CanResize, preview.ResizeMode);
        Assert.False(preview.ShowActivated, "it takes the focus when it opens by itself");
        Assert.False(preview.IsActive, "it took the focus");
        Assert.Equal("Lit preview", preview.Title);
        Assert.Equal("a_n.dds", preview.LabelShown);

        await Select(window, b);
        Assert.Same(preview, window.PreviewWindow);
        Assert.Equal("b_n.dds", preview.LabelShown);
        Assert.Equal(new[] { a, b }, previews.Calls.Select(c => c.Path));

        preview.Close();
        Sta.Settle();
        Assert.Null(window.PreviewWindow);
        await Select(window, a);
        Assert.Null(window.PreviewWindow);

        Assert.True(window.PreviewButton.IsEnabled, "Lit preview is off with one map selected");
        Assert.Equal("Lit preview", window.PreviewButton.Content);
        Invoke(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        var again = window.PreviewWindow;
        Assert.NotNull(again);
        Assert.NotSame(preview, again);
        Assert.Equal("a_n.dds", again!.LabelShown);
        // A click on the button while it is open brings it forward rather than opening another.
        again.WindowState = WindowState.Minimized;
        Invoke(window.PreviewButton);
        Assert.Same(again, window.PreviewWindow);
        Assert.Equal(WindowState.Normal, again.WindowState);

        window.Close();
        Sta.Settle();
        Assert.False(again.IsVisible, "it stays open after the main window closed");
        Assert.Null(window.PreviewWindow);
    });

    [Fact]
    public void TwoSelectedMapsOpenNothingAndInAnOpenWindowAskForOne() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Fixable("a_n.dds"), Passed("b_n.dds") }, previews), a, b);
        // Both at once, as Ctrl+A selects them (rows added one by one would pass through one map selected).
        window.MapList.Grid.SelectAll();
        Sta.Settle();
        Assert.Null(window.PreviewWindow);
        Assert.False(window.PreviewButton.IsEnabled, "Lit preview is on with two maps selected");
        await Select(window, a);
        var preview = window.PreviewWindow!;
        window.MapList.Grid.SelectAll();
        Sta.Settle();
        Assert.Same(preview, window.PreviewWindow);
        Assert.Equal("Select one map to see it lit.", preview.MessageShown);
        Assert.Empty(preview.PicturesShown);
        Assert.Null(preview.VerdictShown);
        Assert.Single(previews.Calls);
        window.Close();
    });

    [Fact]
    public void UnlessTheAppTurnsItOnASelectionOpensNothingButTheButtonDoes() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Fixable("a_n.dds") }, previews, opensItself: false), a);
        await Select(window, a);
        Assert.Null(window.PreviewWindow);
        Assert.Empty(previews.Calls);
        Invoke(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        Assert.NotNull(window.PreviewWindow);
        Assert.Equal("a_n.dds", window.PreviewWindow!.LabelShown);
        window.Close();
    });

    // ---- What it shows ----

    [Fact]
    public void AMapWithALayoutFixShowsItBeforeAndAfterTheFix() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Fixable("a_n.dds") }, previews), a);
        await Select(window, a);
        var preview = window.PreviewWindow!;
        Assert.Equal((a, "directx-"), Assert.Single(previews.Calls));
        Assert.Equal(new[] { "Before the layout fix", "After the layout fix: green inverted" }, preview.CaptionsShown);
        Assert.Equal(new byte[] { 100, 200 }, preview.PicturesShown.Select(FirstGrey));
        Assert.Null(preview.VerdictShown);
        Assert.Equal("", preview.MessageShown);
        Assert.Equal(Notes, string.Join("|", preview.NotesShown));
        Assert.True(preview.MarkShown, "the light's mark is missing");
        window.Close();
    });

    [Fact]
    public void TheLightsMarkIsALampWithThreeRaysTowardsTheBottomRight() => Sta.Run(async () =>
    {
        // The mark's picture is the oracle (MarkReading): the light (amber) goes from the lamp (grey) towards the bottom
        // right as three rays, and the lamp shows in both themes (dark on the light theme, light on the dark one). The
        // light theme is named: the system setting takes Fluent's colours from Windows' own mode, whatever the test's
        // system look says.
        string a = File("a_n.dds");
        var settings = Settings() with { Theme = AppSettings.LightTheme };
        var window = await Shown(Window(new FixedSource(new[] { Fixable("a_n.dds") }), new FakePreviews(), settings: settings), a);
        await Select(window, a);
        var preview = window.PreviewWindow!;
        foreach (bool dark in new[] { false, true })
        {
            if (dark)
            {
                window.ApplySettings(settings with { Theme = AppSettings.DarkTheme });
                Sta.Settle();
            }
            string theme = dark ? "dark" : "light";
            Assert.Equal(dark, preview.IsDarkTheme);
            var mark = MarkReading.Read(preview.Mark);
            Assert.True(mark.Amber > 0, $"{theme}: the mark has no amber pixels");
            Assert.True(mark.Grey > 0, $"{theme}: the mark has no grey pixels");
            Assert.True(mark.AmberCentre.X > mark.GreyCentre.X && mark.AmberCentre.Y > mark.GreyCentre.Y,
                $"{theme}: the light (amber, centre {mark.AmberCentre}) isn't to the bottom right of the lamp (grey, centre {mark.GreyCentre})");
            Assert.True(mark.AmberParts == 3, $"{theme}: the light is {mark.AmberParts} parts, not three rays");
            Assert.True(dark ? mark.GreyLuminance > 0.5 : mark.GreyLuminance < 0.5, $"{theme}: the lamp's luminance is {mark.GreyLuminance:0.00}");
        }
        window.Close();
    });

    [Fact]
    public void APassedMapSaysItsLayoutIsCorrect() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Passed("a_n.dds") }, previews), a);
        await Select(window, a);
        var preview = window.PreviewWindow!;
        Assert.Equal((a, (string?)null), Assert.Single(previews.Calls));
        Assert.Equal(new[] { "As the game reads it" }, preview.CaptionsShown);
        Assert.Equal(Correct, preview.VerdictShown);
        Assert.True(preview.VerdictIsPass, "a pass's line in another colour");
        Assert.Equal(Notes, string.Join("|", preview.NotesShown));
        // At its first size, the notes show under one picture without scrolling (they were pushed out of view once), in
        // both languages, with a picture the size the preview reads (512 on its longer side).
        previews.Answer = (_, fix) => new MapPreview("sample", 512, 512, new byte[512 * 512], null, null, null);
        foreach (var language in new[] { AppSettings.EnglishLanguage, AppSettings.ChineseLanguage })
        {
            window.ApplySettings(Settings() with { Language = language });
            await Select(window);
            await Select(window, a);
            Assert.True(preview.NotesInView, $"{language}: the notes are out of view at the window's first size");
        }
        window.Close();
    });

    [Fact]
    public void AMapTheCheckCouldNotJudgeSaysSo() => Sta.Run(async () =>
    {
        string tie = File("tie_n.dds"), none = File("none_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Tie("tie_n.dds"), NoLayout("none_n.dds") }, previews), tie, none);
        foreach (var path in new[] { tie, none })
        {
            await Select(window, path);
            var preview = window.PreviewWindow!;
            Assert.Equal(new[] { "As the game reads it" }, preview.CaptionsShown);
            Assert.Equal(Unsure, preview.VerdictShown);
            Assert.False(preview.VerdictIsPass, "an unsure line in the pass colour");
        }
        Assert.All(previews.Calls, c => Assert.Null(c.Fix));
        window.Close();
    });

    [Fact]
    public void ASlowReadOvertakenByANewSelectionIsDropped() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds");
        var previews = new FakePreviews { Hold = true };
        var window = await Shown(Window(new[] { Passed("a_n.dds"), Passed("b_n.dds") }, previews), a, b);
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == a);
        Sta.Settle();
        var preview = window.PreviewWindow!;
        Assert.Equal("Reading a_n.dds...", preview.MessageShown);
        Assert.Empty(preview.PicturesShown);
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == b);
        Sta.Settle();
        Assert.Equal("Reading b_n.dds...", preview.MessageShown);
        var (_, first) = previews.Held.Dequeue();
        var (_, second) = previews.Held.Dequeue();
        second.SetResult(FakePreviews.Picture(null, grey: 50));
        Sta.Settle();
        await window.LastPreview!;
        Sta.Settle();
        Assert.Equal("b_n.dds", preview.LabelShown);
        Assert.Equal(new byte[] { 50 }, preview.PicturesShown.Select(FirstGrey));
        // The first read ends last: dropped.
        first.SetResult(FakePreviews.Picture(null, grey: 10));
        Sta.Settle();
        Assert.Equal("b_n.dds", preview.LabelShown);
        Assert.Equal(new byte[] { 50 }, preview.PicturesShown.Select(FirstGrey));
        window.Close();
    });

    [Fact]
    public void AMapThatCannotBeShownSaysWhy() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var previews = new FakePreviews();
        var window = await Shown(Window(new[] { Passed("a_n.dds") }, previews), a);
        var boom = new InvalidOperationException("boom");
        var cases = new (MapPreview Read, string Message)[]
        {
            (new(null, 0, 0, null, null, new ResultsJson.FileOutcome("a_n.dds", null, Array.Empty<CheckResult>(), "file not found") { ReadErrorKind = ReadErrorKind.NotFound }, null),
                "a_n.dds can't be shown: could not be read: the file no longer exists"),
            (new("sample", 0, 0, null, null, null, "BC5_SNORM"),
                "a_n.dds can't be shown: BC5_SNORM: a signed format, not supported; the other checks were not run"),
            (new(null, 0, 0, null, null, new ResultsJson.FileOutcome("a_n.dds", null, Array.Empty<CheckResult>(), "texconv is not set") { ReadErrorKind = ReadErrorKind.NoTexconv }, null),
                "Set the path to texconv in Settings to see the preview."),
            (new(null, 0, 0, null, null, new ResultsJson.FileOutcome("a_n.dds", null, Array.Empty<CheckResult>(), "boom") { ReadErrorKind = ReadErrorKind.Internal, Error = boom }, null),
                "a_n.dds can't be shown: could not be checked: something went wrong"),
        };
        foreach (var (read, message) in cases)
        {
            previews.Answer = (_, _) => read;
            // Select nothing, then the map, so each case is read anew.
            await Select(window);
            await Select(window, a);
            var preview = window.PreviewWindow!;
            Assert.Equal(message, preview.MessageShown);
            Assert.Empty(preview.PicturesShown);
            Assert.Null(preview.VerdictShown);
            Assert.Equal("a_n.dds", preview.LabelShown);
        }
        // The unexpected error is logged as the checks' are, under its own action.
        var logged = Assert.Single(crashes.Entries);
        Assert.Equal(("preview", "a_n.dds"), (logged.Action, logged.File));
        Assert.Same(boom, logged.Error);
        crashes.Entries.Clear();
        window.Close();
    });

    [Fact]
    public void AChangedOrUncheckedMapShowsOnePictureAndSaysToCheckAgain() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds");
        var previews = new FakePreviews { Answer = (path, fix) => FakePreviews.Picture(fix, hash: path.EndsWith("a_n.dds") ? "changed" : "sample") };
        var window = await Shown(Window(new[] { Fixable("a_n.dds"), Fixable("b_n.dds") with { ContentHash = null } }, previews), a, b);
        foreach (var (path, name) in new[] { (a, "a_n.dds"), (b, "b_n.dds") })
        {
            await Select(window, path);
            var preview = window.PreviewWindow!;
            Assert.Equal(new[] { "As the game reads it" }, preview.CaptionsShown);
            Assert.Equal(new byte[] { 100 }, preview.PicturesShown.Select(FirstGrey));
            Assert.Equal($"{name} isn't checked as it is now; Check again to see it as fixed.", preview.MessageShown);
            Assert.Null(preview.VerdictShown);
        }
        window.Close();
    });

    [Fact]
    public void ARunHoldsThePreviewAndTheMapIsReadAgainAfterCheckAgain() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds");
        var previews = new FakePreviews();
        var held = new HeldSource(new[] { Passed("a_n.dds"), Passed("b_n.dds") });
        var maps = new SwitchedSource(new FixedSource(new[] { Passed("a_n.dds"), Passed("b_n.dds") }));
        var window = Window(maps, previews);
        window.Show();
        await window.CheckAsync(new[] { a, b });
        window.ShowTab(1);
        Sta.Settle();
        await Select(window, a);
        var preview = window.PreviewWindow!;
        Assert.Single(previews.Calls);

        // Check again with a check that waits: the preview waits too, and a new selection isn't read meanwhile.
        maps.Current = held;
        var run = window.RecheckAsync();
        await held.Started.Task;
        Sta.Settle();
        Assert.Equal("The preview waits until the current run ends.", preview.MessageShown);
        Assert.Empty(preview.PicturesShown);
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == b);
        Sta.Settle();
        Assert.Equal("The preview waits until the current run ends.", preview.MessageShown);
        Assert.Single(previews.Calls);
        held.Go.SetResult();
        await run;
        Sta.Settle();
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        // After the run the selected map is read again, as it was checked again.
        await Select(window, a);
        Assert.True(previews.Calls.Count >= 2, "not read again after Check again");
        Assert.Equal(a, previews.Calls[^1].Path);
        Assert.Equal(Correct, preview.VerdictShown);
        window.Close();
    });

    [Fact]
    public void OfTwoMapsWithOneNameItShowsTheSelectedOneWithItsFolder() => Sta.Run(async () =>
    {
        string first = File(Path.Combine("x", "same_n.dds")), second = File(Path.Combine("y", "same_n.dds"));
        var previews = new FakePreviews();
        // One check takes one file per name, as ercc does, so the two are added in two checks.
        var window = await Shown(Window(new[] { Passed("same_n.dds") }, previews), first);
        await window.CheckAsync(new[] { second });
        Sta.Settle();
        await Select(window, second);
        var preview = window.PreviewWindow!;
        Assert.Equal($"same_n.dds ({Path.GetDirectoryName(second)})", preview.LabelShown);
        Assert.Equal(second, previews.Calls.Single().Path);
        window.Close();
    });

    [Fact]
    public void ASourceLineShowsTheSourceImage() => Sta.Run(async () =>
    {
        string dds = File("a_n.dds"), image = File("a_src.png");
        var previews = new FakePreviews();
        var window = await Shown(Window(new FixedSource(new[] { Fixable("a_n.dds"), Passed("a_src.png") }), previews, pick: () => image), dds);
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.Group.Path == dds);
        Sta.Settle();
        await window.PickSourceAsync();
        Sta.Settle();
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => r.SourceOf == image);
        Sta.Settle();
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        var preview = window.PreviewWindow!;
        Assert.Equal(image, previews.Calls[^1].Path);
        Assert.Equal("a_src.png", preview.LabelShown);
        Assert.Equal(Correct, preview.VerdictShown);
        window.Close();
    });

    [Fact]
    public void ALanguageAndAThemeSwitchReachTheWindow() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        var previews = new FakePreviews();
        var settings = Settings();
        var window = await Shown(Window(new FixedSource(new[] { Fixable("a_n.dds") }), previews, settings: settings), a);
        await Select(window, a);
        var preview = window.PreviewWindow!;
        Assert.False(preview.IsDarkTheme, "dark before the switch");
        window.ApplySettings(settings with { Language = AppSettings.ChineseLanguage, Theme = AppSettings.DarkTheme });
        Sta.Settle();
        Assert.Equal("光照预览", preview.Title);
        Assert.Equal("光照预览", window.PreviewButton.Content);
        Assert.Equal(new[] { "修正前", "修正后：绿色通道翻转" }, preview.CaptionsShown);
        Assert.Equal("参照：一个凸起，光照相同|光线来自左上方（见聚光灯）。|参照为凸起：左上方亮，右下方暗。|"
            + "贴图中凸起的细节应与参照一致。若细节明暗相反（右下方亮），在游戏中会显得凹陷。|"
            + "在图片上滚动滚轮可缩放，拖动可移动，双击可查看整张贴图。", string.Join("|", preview.NotesShown));
        Assert.True(preview.IsDarkTheme, "the theme didn't reach the preview");
        // A switch doesn't read the map again.
        Assert.Single(previews.Calls);
        window.Close();
    });

    // ---- The disk reader (no window) ----

    [Fact]
    public void TheDiskReaderWithoutTexconvSaysSo() => Sta.Run(async () =>
    {
        var reader = new DiskMapPreview(() => new AppSettings());
        var read = await reader.ReadAsync(File("a_n.dds"), null);
        Assert.Equal((ReadErrorKind?)ReadErrorKind.NoTexconv, read.Unread?.ReadErrorKind);
    });
}
