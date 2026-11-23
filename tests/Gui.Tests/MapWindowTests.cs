using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Maps;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The Normal maps tab (5c part 3): maps found and listed as ercc finds them, the rows without texconv, a source image
/// picked for a DDS and shown under it, Check again, the status line over both tabs. Expected texts are written out
/// here in both languages, not read through the app's string table.
/// </summary>
public sealed class MapWindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    MainWindow Window(IResultSource flver, IResultSource? maps = null, AppSettings? settings = null, Func<string?>? pick = null,
        Func<string, TexconvTimes, ITexconv>? make = null) =>
        new(flver, settings ?? new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            MapSource = maps!,
            PickSourceFile = pick!,
            MakeTexconv = make,
        };

    // A null MapSource or PickSourceFile keeps the window's own (the init setters take null as "not given").
    MainWindow WindowWithOwnMapSource(AppSettings settings, Func<string, TexconvTimes, ITexconv>? make = null) =>
        new(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), settings, Path.Combine(samples.Folder, "settings.json"), English,
            () => new SystemLook(false, false)) { MakeTexconv = make };

    /// <summary>A map's three rows, as the checks give them: a layout result, its format (Info), and "looks like a normal map".</summary>
    internal static ResultsJson.FileOutcome MapOutcome(string name, Verdict layout = Verdict.Fail)
    {
        var numbers = new Dictionary<string, double> { ["directx"] = 0.12, ["swapped"] = 0.03, ["agree"] = 0.91, ["tiles"] = 64 };
        var rows = new[]
        {
            new CheckResult(name, 0, LayoutCheck.Id, layout, layout == Verdict.Pass ? Confidence.High : Confidence.Medium,
                layout == Verdict.Pass ? "layout.directx" : "layout.green_inverted", numbers),
            new CheckResult(name, 0, DdsFormatCheck.Id, Verdict.Info, null, "dds_format.dds", new Dictionary<string, double>())
            {
                Words = new Dictionary<string, string> { ["format"] = "BC7_UNORM" },
            },
            new CheckResult(name, 0, NormalLikeCheck.Id, Verdict.Pass, Confidence.High, "normal_like.yes",
                new Dictionary<string, double> { ["correlation"] = 0.01, ["tilt"] = 0.21 }),
        };
        return new ResultsJson.FileOutcome(name, null, rows, null) { Kind = ResultsJson.NormalMapKind, ContentHash = "sample" };
    }

    /// <summary>An empty file under the test's folder; its full path, as the window keeps it.</summary>
    string File(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(samples.Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static void SelectRowOf(MainWindow window, string path)
    {
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => string.Equals(r.Group.Path, path, StringComparison.OrdinalIgnoreCase) && r.SourceOf == null);
        Sta.Settle();
    }

    static async Task Pick(MainWindow window, string dds)
    {
        SelectRowOf(window, dds);
        Assert.True(window.PickSourceButton.IsEnabled, "Pick source image... isn't enabled for a DDS");
        Invoke(window.PickSourceButton);
        await window.LastPick!;
    }

    /// <summary>
    /// On the Normal maps tab, a map's name in its header row and its Source line have the full paths of the map and of
    /// its source image as their tooltips (added by the user, 2026-11-23, with finding 2's fix).
    /// </summary>
    [Fact]
    public void AMapNameAndItsSourceLineHaveTheirFullPathsAsTooltips() => Sta.Run(async () =>
    {
        string dds = File(@"m\a_n.dds"), image = File(@"s\s.png");
        var maps = new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("s.png", Verdict.Pass) });
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, pick: () => image);
        window.Show();
        await window.CheckAsync(new[] { dds });
        window.ShowTab(1);
        Sta.Settle();
        await Pick(window, dds);
        var grid = window.MapList.Grid;
        DataGridRow Row(RowView entry)
        {
            grid.ScrollIntoView(entry);
            grid.UpdateLayout();
            return (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(entry);
        }
        var entries = window.MapList.Rows.View.Cast<RowView>().ToList();
        Assert.Equal(dds, RealMouse.FindAll<TextBlock>(Row(entries.Single(e => e.IsHeader))).Single(t => t.Text == "a_n.dds").ToolTip);
        Assert.Equal(image, RealMouse.FindAll<TextBlock>(Row(entries.Single(e => e.IsSourceLine))).Single(t => t.Text == "Source: s.png").ToolTip);
        window.Close();
    });

    /// <summary>The real pointer resting on a Source line opens a tooltip with the source image's full path.</summary>
    [ScreenshotFact]
    public void ThePointerOnASourceLineShowsTheImagesFullPath() => Sta.Run(async () =>
    {
        string dds = File(@"m\a_n.dds"), image = File(@"s\s.png");
        var maps = new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("s.png", Verdict.Pass) });
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, pick: () => image);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 40;
        window.Top = 40;
        window.Show();
        await window.CheckAsync(new[] { dds });
        window.ShowTab(1);
        Sta.Settle();
        await Pick(window, dds);
        var grid = window.MapList.Grid;
        var entry = window.MapList.Rows.View.Cast<RowView>().Single(e => e.IsSourceLine);
        grid.ScrollIntoView(entry);
        grid.UpdateLayout();
        var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(entry);
        var line = RealMouse.FindAll<TextBlock>(row).Single(t => t.Text == "Source: s.png");
        var (tip, popup) = await RealMouse.OpenToolTip(line);
        Assert.Equal(image, tip.Content);
        SameNameWindowTests.SavePicture(popup.Handle, "tooltip_source_tip");
        SameNameWindowTests.SavePicture(new System.Windows.Interop.WindowInteropHelper(window).Handle, "tooltip_source_window");
        window.Close();
    });

    static List<RowView> SourceRowsOf(MainWindow window, string dds) =>
        window.MapList.Rows.Entries.Where(e => !e.IsHeader && e.Group.Path == dds && e.SourceOf != null && !e.IsSourceLine).ToList();

    // ---- 1, 2: what is found and listed ----

    [Fact]
    public void AFolderGivesItsFlverFilesToTheFlverTabAndItsNormalMapsToTheMapsTab() => Sta.Run(async () =>
    {
        string flver = File("drop/a.flver"), dds = File("drop/b_n.dds"), deeper = File("drop/sub/e_n.dds");
        File("drop/c_n.png");
        File("drop/d.txt");
        var window = Window(new FixedSource(new[] { Samples.Outcomes()[0] with { File = "a.flver" } }),
            new FixedSource(new[] { MapOutcome("b_n.dds"), MapOutcome("e_n.dds") }));
        await window.CheckAsync(new[] { Path.Combine(samples.Folder, "drop") });
        Assert.Equal(new[] { flver }, window.ListedFiles);
        Assert.Equal(new[] { dds, deeper }, window.ListedMaps);
        Assert.Equal(6, window.MapList.Rows.Items.Count);
    });

    // ---- Part 6: files named directly of a type the tool doesn't check ----

    const string NotSupportedEnglish = "Not supported: the tool checks .flver files and normal maps in DDS, PNG, TGA or TIF format.";

    [Fact]
    public void MapsNamedDirectlyAreListedAndOtherFilesGetOneMessageBeforeTheCheck() => Sta.Run(async () =>
    {
        var names = new[] { "a_n.dds", "b.png", "c.tga", "d.tif", "e.tiff" };
        var paths = names.Select(n => File(n)).ToList();
        var maps = new FixedSource(names.Select(n => MapOutcome(n)).ToList());
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps);
        var messages = new List<(string Text, int RunsBefore)>();
        window.ShowMessage = m => messages.Add((m, maps.Runs.Count));
        await window.CheckAsync(paths.Append(File("f.txt")).Append(File("h.jpg")));
        Assert.Equal(paths, window.ListedMaps);
        Assert.Empty(window.ListedFiles);
        var (text, runsBefore) = Assert.Single(messages);
        Assert.Equal("These files were left out:\nf.txt\nh.jpg\n\n" + NotSupportedEnglish, text);
        Assert.Equal(0, runsBefore);
    });

    [Fact]
    public void OnlyOtherFilesGetTheMessageAndNothingIsListed() => Sta.Run(async () =>
    {
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(Array.Empty<ResultsJson.FileOutcome>()),
            new AppSettings { Language = "zh-CN" });
        var messages = new List<string>();
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { File("g.txt") });
        Assert.Empty(window.ListedMaps);
        Assert.Empty(window.ListedFiles);
        Assert.Equal("未找到 .flver 文件或法线贴图。", window.StatusText);
        Assert.Equal("以下文件未检查：\ng.txt\n\n不支持：本工具检查 .flver 文件，以及 DDS、PNG、TGA 或 TIF 格式的法线贴图。", Assert.Single(messages));
    });

    [Fact]
    public void TwelveOtherFilesShowTenNamesAndHowManyMore() => Sta.Run(async () =>
    {
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(Array.Empty<ResultsJson.FileOutcome>()));
        var messages = new List<string>();
        window.ShowMessage = messages.Add;
        await window.CheckAsync(Enumerable.Range(1, 12).Select(i => File($"f{i:D2}.jpg")));
        var names = string.Join("\n", Enumerable.Range(1, 10).Select(i => $"f{i:D2}.jpg"));
        Assert.Equal($"These files were left out:\n{names}\n...and 2 more\n\n" + NotSupportedEnglish, Assert.Single(messages));
    });

    [Fact]
    public void AnOtherFileInADroppedFolderGetsNoMessage() => Sta.Run(async () =>
    {
        string dds = File("drop/a_n.dds");
        File("drop/x.jpg");
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(new[] { MapOutcome("a_n.dds") }));
        var messages = new List<string>();
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { Path.Combine(samples.Folder, "drop") });
        Assert.Equal(new[] { dds }, window.ListedMaps);
        Assert.Empty(messages);
    });

    [Theory]
    [InlineData("photo.jpg")]
    [InlineData("other_n.dds")]
    [InlineData("part.flver")]
    public void PickSourceRefusesAFileThatIsNotAnImage(string name) => Sta.Run(async () =>
    {
        string dds = File("a_n.dds"), picked = File(name);
        var maps = new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome(name) });
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, pick: () => picked);
        var messages = new List<string>();
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { dds });
        maps.Runs.Clear();
        await Pick(window, dds);
        Assert.Equal($"{name} was not picked: a source image is a PNG, TGA or TIF file.", Assert.Single(messages));
        Assert.Empty(maps.Runs);
        Assert.DoesNotContain(window.MapList.Rows.Entries, e => e.IsSourceLine);
    });

    [Fact]
    public void OneMapAddedTwiceOrAgainAfterItChangedIsListedOnceWithItsNewestOutcome() => Sta.Run(async () =>
    {
        string path = File("a_n.dds");
        var outcomes = new List<ResultsJson.FileOutcome> { MapOutcome("a_n.dds", Verdict.Fail) };
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(outcomes));
        await window.CheckAsync(new[] { path });
        await window.CheckAsync(new[] { path.ToUpperInvariant() });
        Assert.Single(window.ListedMaps);
        // The file changed: its check now passes.
        outcomes[0] = MapOutcome("a_n.dds", Verdict.Pass);
        await window.CheckAsync(new[] { path });
        Assert.Single(window.ListedMaps);
        Assert.Equal(Verdict.Pass, window.MapList.Rows.Items.First(r => r.Row.Result?.CheckId == LayoutCheck.Id).Row.Result!.Verdict);
    });

    // ---- 3, 4: texconv ----

    [Theory]
    [InlineData("en", "could not be checked: texconv is not set, or not found where it is set (Settings, or ercc --texconv)",
        "Maps added now are listed as \"could not be checked: texconv is not set\"; Check again checks them once it is set.")]
    [InlineData("zh-CN", "无法检查：未设置 texconv，或在所设路径找不到它（在设置中设置，或用 ercc --texconv）",
        "现在添加的贴图会显示为“无法检查：未设置 texconv”；设置后点“重新检查”即可检查。")]
    public void WithoutTexconvEveryMapSaysItCouldNotBeCheckedAsTheBandSays(string language, string detail, string band) => Sta.Run(async () =>
    {
        foreach (var texconv in new[] { "", Path.Combine(samples.Folder, "gone", "texconv.exe") })
        {
            var window = WindowWithOwnMapSource(new AppSettings { Language = language, TexconvPath = texconv });
            await window.CheckAsync(new[] { File("a_n.dds"), File("b.png") });
            Assert.Equal(2, window.ListedMaps.Count);
            Assert.All(window.MapList.Rows.Items, r => Assert.Equal(detail, r.Detail));
            Assert.True(window.TexconvBandShown);
            Assert.EndsWith(band, window.TexconvBandText);
            // The band quotes the start of the rows' text.
            string quoted = language == "en" ? band.Split('"')[1] : band.Split('“', '”')[1];
            Assert.StartsWith(quoted, detail);
        }
    });

    sealed class FailingTexconv : ITexconv
    {
        public string? Version() => null;
        public TexconvResult Decode(string input, string outputFolder, bool isImage, int levels) => new(1, "", false);
        public TexconvResult Encode(string input, string outputFolder, TexconvTarget target) => new(1, "", false);
    }

    [Fact]
    public void TheMapSourceBuildsTexconvFromTheSettingsInForceAtEachRun() => Sta.Run(async () =>
    {
        string first = File("one/texconv.exe"), second = File("two/texconv.exe");
        var made = new List<(string Path, TexconvTimes Times)>();
        var window = WindowWithOwnMapSource(new AppSettings { TexconvPath = first, DecodeTimeoutMinutes = 2 }, (path, times) =>
        {
            made.Add((path, times));
            return new FailingTexconv();
        });
        await window.CheckAsync(new[] { File("a_n.dds") });
        window.ApplySettings(new AppSettings { TexconvPath = second, DecodeTimeoutMinutes = 10 });
        await window.RecheckAsync();
        Assert.Equal(new[] { first, second }, made.Select(m => m.Path));
        Assert.Equal(new[] { TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10) }, made.Select(m => m.Times.Decode));
    });

    // ---- 5 to 8: sources ----

    [Fact]
    public void CheckAgainChecksMapsAndSourcesAgainAndTakesGoneOnesOff() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), c = File("c_n.dds"), sa = File("sa.png"), sc = File("sc.png");
        var maps = new FixedSource(new[] { "a_n.dds", "b_n.dds", "c_n.dds", "sa.png", "sc.png" }.Select(n => MapOutcome(n)).ToList());
        string? next = null;
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, pick: () => next);
        await window.CheckAsync(new[] { a, b, c });
        next = sa;
        await Pick(window, a);
        next = sc;
        await Pick(window, c);
        System.IO.File.Delete(b);
        System.IO.File.Delete(sa);
        System.IO.File.Delete(c);
        maps.Runs.Clear();
        await window.RecheckAsync();
        Assert.Equal(new[] { a }, window.ListedMaps);
        Assert.Empty(SourceRowsOf(window, a));
        Assert.DoesNotContain(window.MapList.Rows.Entries, e => e.IsSourceLine);
        // b and sa were gone (sc went with c, uncounted): 1 file, its 3 rows.
        Assert.Equal("1 file(s): 1 pass, 0 need user review, 1 fail, 0 inconclusive, 0 not read; 3 no longer found and removed from the list",
            window.StatusText);
        Assert.Equal(new[] { a }, maps.Runs.Single());
    });

    [Fact]
    public void APickedSourceShowsUnderItsDdsAndCanBeReplacedAndRemoved() => Sta.Run(async () =>
    {
        string dds = File("a_n.dds"), image = File("b.png"), first = File("s.png"), second = File("t.png");
        string? next = first;
        var maps = new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("b.png", Verdict.Pass), MapOutcome("s.png", Verdict.Pass), MapOutcome("t.png") });
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, pick: () => next);
        window.Show();
        await window.CheckAsync(new[] { dds, image });
        window.ShowTab(1);
        Sta.Settle();
        Assert.False(window.PickSourceButton.IsEnabled, "enabled with nothing selected");
        SelectRowOf(window, image);
        Assert.False(window.PickSourceButton.IsEnabled, "enabled for an image");
        await Pick(window, dds);

        var group = window.MapList.Rows.Groups.Single(g => g.Path == dds);
        var line = window.MapList.Rows.Entries.Single(e => e.IsSourceLine);
        Assert.Equal(group, line.Group);
        Assert.Equal(first, line.SourceOf);
        Assert.Equal("Source: s.png", line.SourceText);
        var rows = SourceRowsOf(window, dds);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(first, r.SourceOf));
        Assert.True(rows.All(r => r.IsSourceRow));
        Assert.Equal(new[] { true, false, true }, rows.Select(r => r.CanTick));
        // The DDS's own rows come first, then the source line, then the source's rows.
        var entries = window.MapList.Rows.Entries.Where(e => e.Group == group && !e.IsHeader).ToList();
        Assert.Equal(new[] { false, false, false, true, false, false, false }, entries.Select(e => e.IsSourceLine));
        // The header counts the source's rows too: the DDS's Fail and Pass, the image's two Pass.
        Assert.Equal((1, 3), (group.Count(Verdict.Fail), group.Count(Verdict.Pass)));

        // The DDS stays selected, so Pick source image... stays there to click.
        Assert.True(window.PickSourceButton.IsEnabled, "Pick source image... went off after a pick");
        next = second;
        await Pick(window, dds);
        Assert.All(SourceRowsOf(window, dds), r => Assert.Equal(second, r.SourceOf));
        Assert.Single(window.MapList.Rows.Entries, e => e.IsSourceLine);

        // Remove source, through the link's own input path.
        var lineEntry = window.MapList.Rows.Entries.Single(e => e.IsSourceLine);
        window.MapList.Grid.ScrollIntoView(lineEntry);
        window.MapList.Grid.UpdateLayout();
        var container = (DataGridRow)window.MapList.Grid.ItemContainerGenerator.ContainerFromItem(lineEntry);
        var link = RealMouse.FindAll<TextBlock>(container).SelectMany(t => t.Inlines.OfType<Hyperlink>()).Single();
        ((IInvokeProvider)new HyperlinkAutomationPeer(link).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
        Assert.Empty(SourceRowsOf(window, dds));
        Assert.DoesNotContain(window.MapList.Rows.Entries, e => e.IsSourceLine);
        Assert.True(window.PickSourceButton.IsEnabled, "Pick source image... went off after Remove source");
        window.Close();
    });

    [Fact]
    public void AnImageListedOnItsOwnAndPickedByTwoDdsShowsInEachPlace() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), image = File("s.png");
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()),
            new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("b_n.dds"), MapOutcome("s.png", Verdict.Pass) }), pick: () => image);
        await window.CheckAsync(new[] { a, b, image });
        await Pick(window, a);
        await Pick(window, b);
        Assert.Equal(new[] { a, b, image }, window.ListedMaps);
        Assert.Equal(3, SourceRowsOf(window, a).Count);
        Assert.Equal(3, SourceRowsOf(window, b).Count);
        Assert.Equal(3, window.MapList.Rows.Items.Count(r => r.Group.Path == image));
    });

    [Fact]
    public void TwoDdsWithOneNameInTwoFoldersEachKeepTheirOwnSource() => Sta.Run(async () =>
    {
        string x = File("x/a_n.dds"), y = File("y/a_n.dds"), sx = File("x/sx.png"), sy = File("y/sy.png");
        string? next = null;
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()),
            new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("sx.png"), MapOutcome("sy.png") }), pick: () => next);
        await window.CheckAsync(new[] { x });
        await window.CheckAsync(new[] { y });
        next = sy;
        await Pick(window, y);
        next = sx;
        await Pick(window, x);
        Assert.All(SourceRowsOf(window, x), r => Assert.Equal(sx, r.SourceOf));
        Assert.All(SourceRowsOf(window, y), r => Assert.Equal(sy, r.SourceOf));
        Assert.Equal($"a_n.dds ({Path.GetDirectoryName(x)})", window.MapList.Rows.Groups.Single(g => g.Path == x).Label);
    });

    // ---- 9 to 16: the list and the window around it ----

    [Fact]
    public void WithNoFilterNothingIsHiddenAndAFileFilterOnTheImageFindsItsSourceRows() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), image = File("src_image.png");
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()),
            new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("b_n.dds"), MapOutcome("src_image.png") }), pick: () => image);
        await window.CheckAsync(new[] { a, b });
        await Pick(window, a);
        var shown = window.MapList.Rows.View.Cast<RowView>().ToList();
        // 2 headers, 3 rows each, 1 source line and its 3 rows.
        Assert.Equal(2 + 6 + 1 + 3, shown.Count);
        window.MapList.Rows.Filter.SetText(TextColumn.File, "src_image");
        shown = window.MapList.Rows.View.Cast<RowView>().ToList();
        Assert.Equal(new[] { a }, shown.Where(e => e.IsHeader).Select(e => e.Group.Path));
        Assert.Equal(1 + 3, shown.Count(e => !e.IsHeader));
        Assert.All(shown.Where(e => !e.IsHeader), e => Assert.Equal(image, e.SourceOf));
    });

    [Theory]
    [InlineData("en", new[] { "Select all", "Select failing", "Select failing (high confidence)", "Select failing (high and medium confidence)",
        "Select low confidence or inconclusive", "Clear selection" })]
    [InlineData("zh-CN", new[] { "全选", "选择未通过项", "选择未通过项（高可信度）", "选择未通过项（高、中可信度）", "选择低可信度或无法判定项", "清除已选项" })]
    public void TheMapsTabHasTheFlverTabsSelectButtonsAndNoMeshColumn(string language, string[] labels) => Sta.Run(() =>
    {
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(Array.Empty<ResultsJson.FileOutcome>()),
            new AppSettings { Language = language });
        static string Label(Button b) => b.Content as string ?? "";
        Assert.Equal(labels, window.MapList.SelectButtons.Select(b => Label(b.Button)));
        Assert.Equal(window.FlverList.SelectButtons.Select(b => Label(b.Button)), window.MapList.SelectButtons.Select(b => Label(b.Button)));
        Assert.Equal(Visibility.Collapsed, window.MapList.Grid.Columns[1].Visibility);
        Assert.Equal(Visibility.Visible, window.FlverList.Grid.Columns[1].Visibility);
    });

    [Fact]
    public void TheStatusLineCountsBothTabs() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = Window(new FixedSource(outcomes), new FixedSource(new[] { MapOutcome("a_n.dds"), MapOutcome("b_n.dds") }));
        await window.CheckAsync(samples.Files(outcomes).Append(File("a_n.dds")).Append(File("b_n.dds")));
        Assert.Equal("5 file(s): 6 pass, 1 need user review, 5 fail, 1 inconclusive, 1 not read", window.StatusText);
    });

    [Fact]
    public void ACheckThatAddsOnlyOneKindShowsItsTab() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = Window(new FixedSource(outcomes), new FixedSource(new[] { MapOutcome("a_n.dds") }));
        var flver = samples.Files(outcomes);
        string map = File("a_n.dds");
        await window.CheckAsync(new[] { map });
        Assert.Equal(1, window.TabShown);
        await window.CheckAsync(flver);
        Assert.Equal(0, window.TabShown);
        await window.CheckAsync(flver.Append(map));
        Assert.Equal(0, window.TabShown);
        window.ShowTab(1);
        await window.CheckAsync(flver.Append(map));
        Assert.Equal(1, window.TabShown);
    });

    [Fact]
    public void FixSelectedFollowsTheFlverTabsTicksOnly() => Sta.Run(async () =>
    {
        var outcomes = Samples.Hashed(Samples.Outcomes());
        var window = Window(new FixedSource(outcomes), new FixedSource(new[] { MapOutcome("a_n.dds") }));
        await window.CheckAsync(samples.Files(outcomes).Append(File("a_n.dds")));
        Invoke(window.MapList.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        Assert.True(window.MapList.Rows.TickedCount > 0);
        Assert.False(window.Fix.IsEnabled);
        Invoke(window.FlverList.SelectButtons.Single(b => b.Rule.Id == "all").Button);
        Assert.True(window.Fix.IsEnabled);
    });

    [Fact]
    public void CancelDuringTheMapsKeepsBothListsAsTheyWere() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var waiting = new WaitingSource();
        var window = Window(new FixedSource(outcomes), waiting);
        var run = window.CheckAsync(samples.Files(outcomes).Append(File("a_n.dds")));
        await waiting.Started.Task;
        window.CancelCheck();
        await run;
        Assert.Empty(window.ListedFiles);
        Assert.Empty(window.ListedMaps);
        Assert.Equal("Check cancelled; the list is unchanged.", window.StatusText);
    });

    [Fact]
    public void AMapWhoseCheckHitAnUnexpectedErrorIsLoggedAndNamed() => Sta.Run(async () =>
    {
        var crashed = MapOutcome("a_n.dds") with
        {
            Results = Array.Empty<CheckResult>(), ReadError = "boom", ReadErrorKind = Core.Flver.ReadErrorKind.Internal,
            Error = new InvalidOperationException("boom"),
        };
        var log = new RecordingLog();
        var messages = new List<string>();
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(new[] { crashed }));
        window.CrashLog = log;
        window.ShowMessage = messages.Add;
        await window.CheckAsync(new[] { File("a_n.dds") });
        Assert.Equal("a_n.dds", Assert.Single(log.Entries).File);
        Assert.Contains("a_n.dds", Assert.Single(messages));
    });

    [Fact]
    public void ALongListOfMapsWithSourcesShowsEachSourceLineWithItsOwnName() => Sta.Run(async () =>
    {
        var names = Enumerable.Range(0, 60).Select(i => $"m{i:D2}_n.dds").ToList();
        var outcomes = names.Select(n => MapOutcome(n)).Concat(names.Select((_, i) => MapOutcome($"s{i:D2}.png", Verdict.Pass))).ToList();
        string? next = null;
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new FixedSource(outcomes), pick: () => next);
        window.Width = 1200;
        window.Height = 600;
        window.Show();
        var paths = names.Select(n => File(n)).ToList();
        await window.CheckAsync(paths);
        for (int i = 0; i < paths.Count; i++)
        {
            next = File($"s{i:D2}.png");
            await Pick(window, paths[i]);
        }
        var grid = window.MapList.Grid;
        foreach (var target in new[] { window.MapList.Rows.Entries[^1], window.MapList.Rows.Entries[0], window.MapList.Rows.Entries[^1] })
        {
            grid.ScrollIntoView(target);
            grid.UpdateLayout();
            Sta.Settle();
            var lines = window.MapList.Rows.Entries.Where(e => e.IsSourceLine)
                .Select(e => (Entry: e, Row: grid.ItemContainerGenerator.ContainerFromItem(e) as DataGridRow)).Where(x => x.Row != null).ToList();
            Assert.NotEmpty(lines);
            Assert.True(lines.Count < 60, "the list didn't scroll: every source line was built");
            foreach (var (entry, row) in lines)
            {
                string shown = string.Concat(RealMouse.FindAll<TextBlock>(row!).Select(t => new TextRange(t.ContentStart, t.ContentEnd).Text));
                Assert.Contains($"Source: {Path.GetFileName(entry.SourceOf)}", shown);
            }
        }
        window.Close();
    });
}
