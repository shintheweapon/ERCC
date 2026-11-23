using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using ERConventionChecker.Core.Settings;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The list clicked the way the user clicks it: with the real mouse (opt-in, as it moves the pointer) and through the
/// controls' automation peers (always). Tests that set the model directly can't find a click that never arrives.
/// </summary>
[Collection(Desktop.Name)]
public sealed class RealInputTests(ITestOutputHelper output) : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly List<string> exceptions = new();

    public void Dispose() => samples.Dispose();

    async Task<MainWindow> Shown(IReadOnlyList<Core.Output.ResultsJson.FileOutcome>? outcomes = null, string theme = AppSettings.SystemTheme)
    {
        outcomes ??= Samples.Outcomes();
        var window = new MainWindow(new FixedSource(outcomes), new AppSettings { Theme = theme }, Path.Combine(samples.Folder, "settings.json"),
            English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        window.Show();
        await window.CheckAsync(samples.Files(outcomes));
        Sta.Settle();
        return window;
    }

    /// <summary>Records the exceptions thrown on this thread, caught or not, so a swallowed one shows in the report.</summary>
    void Record()
    {
        int thread = Environment.CurrentManagedThreadId;
        AppDomain.CurrentDomain.FirstChanceException += (_, e) =>
        {
            if (Environment.CurrentManagedThreadId == thread)
                lock (exceptions)
                    exceptions.Add($"{e.Exception.GetType().Name}: {e.Exception.Message}");
        };
    }

    void Report(string step)
    {
        lock (exceptions)
        {
            foreach (var e in exceptions)
                output.WriteLine($"{step}: {e}");
            exceptions.Clear();
        }
    }

    internal static DataGridRow Container(MainWindow window, RowView entry)
    {
        window.Grid.ScrollIntoView(entry);
        window.Grid.UpdateLayout();
        return (DataGridRow)window.Grid.ItemContainerGenerator.ContainerFromItem(entry);
    }

    internal static Button Header(MainWindow window, FileGroup group) =>
        RealMouse.Find<Button>(Container(window, window.Rows.View.Cast<RowView>().Single(e => e.IsHeader && e.Group == group)))!;

    static bool ShowsRowsOf(MainWindow window, FileGroup group) =>
        window.Rows.View.Cast<RowView>().Any(e => !e.IsHeader && e.Group == group);

    /// <summary>
    /// Double-clicks a file's header twice (a single click highlights it since review round 3): the first double-click
    /// closes the file, the second opens it again.
    /// </summary>
    async Task HeaderClosesAndOpens(MainWindow window, FileGroup group, string step)
    {
        Assert.True(group.IsExpanded);
        await RealMouse.DoubleClick(Header(window, group));
        Report($"{step}, first double-click");
        Assert.False(group.IsExpanded, $"{step}: the first double-click didn't close {group.File}");
        Assert.False(ShowsRowsOf(window, group));
        await RealMouse.DoubleClick(Header(window, group));
        Report($"{step}, second double-click");
        Assert.True(group.IsExpanded, $"{step}: the second double-click didn't open {group.File}");
        Assert.True(ShowsRowsOf(window, group));
    }

    [ScreenshotFact]
    public void AHeaderClickAfterARowIsSelectedClosesAndOpensItsFile() => Sta.Run(async () =>
    {
        Record();
        foreach (var theme in new[] { AppSettings.LightTheme, AppSettings.DarkTheme })
        {
            var window = await Shown(theme: theme);
            Select(window, window.Rows.Items.First(r => r.Row.Result != null));
            Report($"{theme}: selecting a row");
            await HeaderClosesAndOpens(window, window.Rows.Groups[0], $"{theme}, after selecting a row");
            window.Close();
        }
    });

    [ScreenshotFact]
    public void AHeaderClickClosesAndOpensItsFile() => Sta.Run(async () =>
    {
        Record();
        var window = await Shown();
        await HeaderClosesAndOpens(window, window.Rows.Groups[0], "a fresh list");
        window.Close();

        window = await Shown();
        var tickable = window.Rows.Items.First(r => r.CanTick && r.Group.File == "sample_cape.flver");
        await RealMouse.Click(RealMouse.Find<CheckBox>(Container(window, tickable))!);
        Report("the tick box");
        Assert.True(tickable.IsTicked, "the tick box click didn't tick the row");
        Assert.Equal("1 selected", window.TickCountText);
        await HeaderClosesAndOpens(window, window.Rows.Groups[0], "after ticking a box");
        window.Close();

        window = await Shown();
        var result = window.Rows.Items.First(r => r.Group.File == "sample_cape.flver");
        await RealMouse.Click((FrameworkElement)window.Grid.Columns[5].GetCellContent(Container(window, result)));
        Report("a result row");
        await HeaderClosesAndOpens(window, window.Rows.Groups[0], "after clicking a result row");
        window.Close();
    });

    [ScreenshotFact]
    public void TheButtonsAndAFilteredHeaderWorkWithTheRealMouse() => Sta.Run(async () =>
    {
        Record();
        var window = await Shown();
        await RealMouse.Click(window.CollapseAll);
        Report("Collapse all");
        Assert.All(window.Rows.Groups, g => Assert.False(g.IsExpanded));
        await RealMouse.Click(window.ExpandAll);
        Report("Expand all");
        Assert.All(window.Rows.Groups, g => Assert.True(g.IsExpanded));

        window.Rows.Filter.SetText(TextColumn.File, "cape");
        Sta.Settle();
        var cape = window.Rows.Groups.Single(g => g.File == "sample_cape.flver");
        await HeaderClosesAndOpens(window, cape, "with a filter on");
        window.Rows.Filter.Clear();
        Sta.Settle();

        var (rule, button) = window.SelectButtons.First(b => b.Rule.Id == "failing");
        await RealMouse.Click(button);
        Report("a select button");
        Assert.Equal(window.Rows.Items.Count(r => r.Row.Result is { } x && rule.Ticks(x)), window.Rows.TickedCount);
        Assert.All(window.Rows.Items.Where(r => r.IsTicked), r => Assert.True(rule.Ticks(r.Row.Result!)));
        window.Close();
    });

    static ScrollViewer Scroller(MainWindow window) => RealMouse.Find<ScrollViewer>(window.Grid)!;

    static string[] Closed(MainWindow window) => window.Rows.Groups.Where(g => !g.IsExpanded).Select(g => g.File).ToArray();

    [Fact]
    public void ScrollingALongListDownAndUpLeavesEveryFileOpen() => Sta.Run(async () =>
    {
        var window = await Shown(Samples.ManyOutcomes(20));
        var scroller = Scroller(window);
        Assert.True(scroller.ScrollableHeight > 0, "the list is too short to scroll");
        while (scroller.VerticalOffset < scroller.ScrollableHeight)
        {
            double before = scroller.VerticalOffset;
            scroller.PageDown();
            Sta.Settle();
            Assert.True(Closed(window).Length == 0, $"scrolling down closed {string.Join(", ", Closed(window))}");
            Assert.True(scroller.VerticalOffset > before, "the list didn't move down");
        }
        while (scroller.VerticalOffset > 0)
        {
            double before = scroller.VerticalOffset;
            scroller.PageUp();
            Sta.Settle();
            Assert.True(Closed(window).Length == 0, $"scrolling up closed {string.Join(", ", Closed(window))}");
            Assert.True(scroller.VerticalOffset < before, "the list didn't move up");
        }
        window.Close();
    });

    [ScreenshotFact]
    public void RealClicksOnTheMemoryLimitSliderMoveItOneStopAtATime() => Sta.Run(async () =>
    {
        // A click on the track moves the thumb one stop towards the click: from 2 GB, the middle of the track is to
        // the right until the thumb passes it (16 GB), then to the left.
        var dialog = new SettingsWindow(new AppSettings(), Core.Output.Text.English, English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        dialog.Show();
        Sta.Settle();
        var limits = new List<int>();
        for (int i = 0; i < 4; i++)
        {
            await RealMouse.Click(dialog.MemoryLimitChoice);
            limits.Add(dialog.Result.MemoryLimitGb);
        }
        Assert.Equal(new[] { 4, 8, 16, 8 }, limits);
        Assert.Equal("8 GB", dialog.MemoryLimitShown);
        dialog.Close();
    });

    [ScreenshotFact]
    public void ARealClickTicksALayoutFixInTheSaveDdsDialog() => Sta.Run(async () =>
    {
        var dialog = SaveDdsWindowTests.EveryPart(new AppSettings(), Core.Output.Text.English);
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = 40;
        dialog.Top = 40;
        dialog.Show();
        Sta.Settle();
        Assert.Equal("Save 1 image(s)", dialog.SaveButtonControl.Content);
        await RealMouse.Click(dialog.LayoutBoxes[0]);
        Assert.True(dialog.LayoutBoxes[0].IsChecked, "a real click didn't tick the layout fix");
        Assert.Equal("Save 2 image(s)", dialog.SaveButtonControl.Content);
        dialog.Close();
    });

    [ScreenshotFact]
    public void RealClicksTickALayoutFixAndChooseASourceInTheMapFixDialog() => Sta.Run(async () =>
    {
        var dialog = MapFixWindowTests.EveryPart(new AppSettings(), Core.Output.Text.English);
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        dialog.Left = 40;
        dialog.Top = 40;
        dialog.Show();
        Sta.Settle();
        Assert.Equal("Fix 0 file(s)", dialog.FixButtonControl.Content);
        await RealMouse.Click(dialog.LayoutBoxes[0]);
        Assert.True(dialog.LayoutBoxes[0].IsChecked, "a real click didn't tick the layout fix");
        Assert.Equal("Fix 1 file(s)", dialog.FixButtonControl.Content);
        var (_, useSource, _, skip) = dialog.Choices[0];
        dialog.Scroller.ScrollToEnd();
        useSource.BringIntoView();
        Sta.Settle();
        await RealMouse.Click(useSource);
        Assert.True(useSource.IsChecked == true && skip.IsChecked == false, "a real click didn't choose the source image");
        Assert.Equal("Fix 2 file(s)", dialog.FixButtonControl.Content);
        dialog.Close();
    });

    [ScreenshotFact]
    public void RealClicksOpenTheNormalMapsTabAndMoveTheReadTimeSlider() => Sta.Run(async () =>
    {
        // From 5 minutes (the third of six stops) the middle of the track is to the right, so the first click moves the
        // thumb to 10 minutes; the thumb is then past the middle, so the second click moves it back.
        var dialog = new SettingsWindow(new AppSettings(), Core.Output.Text.English, English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            TexconvVersion = _ => null,
        };
        dialog.Show();
        Sta.Settle();
        await RealMouse.Click(dialog.TabItems[2]);
        Assert.True(dialog.TabItems[2].IsSelected, "the click didn't open the Normal maps tab");
        var limits = new List<int>();
        for (int i = 0; i < 2; i++)
        {
            await RealMouse.Click(dialog.DecodeChoice.Control);
            limits.Add(dialog.Result.DecodeTimeoutMinutes);
        }
        Assert.Equal(new[] { 10, 5 }, limits);
        dialog.Close();
    });

    [ScreenshotFact]
    public void RealClicksPickASourceAndCloseAndOpenAMapFile() => Sta.Run(async () =>
    {
        string dds = Path.Combine(samples.Folder, "a_n.dds"), image = Path.Combine(samples.Folder, "s.png");
        File.WriteAllBytes(dds, Array.Empty<byte>());
        File.WriteAllBytes(image, Array.Empty<byte>());
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings(),
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds"), MapWindowTests.MapOutcome("s.png") }),
            PickSourceFile = () => image,
        };
        window.Show();
        await window.CheckAsync(new[] { dds });
        Sta.Settle();
        Assert.Equal(1, window.TabShown);
        // A row selected with the real mouse, then Pick source image... clicked.
        var row = window.MapList.Rows.Items[0];
        window.MapList.Grid.ScrollIntoView(row);
        window.MapList.Grid.UpdateLayout();
        await RealMouse.Click((DataGridRow)window.MapList.Grid.ItemContainerGenerator.ContainerFromItem(row));
        Assert.True(window.PickSourceButton.IsEnabled, "a click on the DDS's row didn't enable Pick source image...");
        await RealMouse.Click(window.PickSourceButton);
        await window.LastPick!;
        Assert.Contains(window.MapList.Rows.Entries, e => e.IsSourceLine);
        // A double-click on the map's header closes its file.
        var group = window.MapList.Rows.Groups[0];
        var header = window.MapList.Rows.View.Cast<RowView>().Single(e => e.IsHeader && e.Group == group);
        window.MapList.Grid.ScrollIntoView(header);
        window.MapList.Grid.UpdateLayout();
        await RealMouse.DoubleClick(RealMouse.Find<Button>((DataGridRow)window.MapList.Grid.ItemContainerGenerator.ContainerFromItem(header))!);
        Sta.Settle();
        Assert.False(group.IsExpanded);
        window.Close();
    });

    /// <summary>
    /// The lit preview's button with the real mouse: a map's row clicked, then Lit preview, opens the window (the app
    /// doesn't turn on its opening by itself here). Its caption buttons are outside WPF's tree and are left to the
    /// window's properties (MapPreviewWindowTests) and the hand run.
    /// </summary>
    [ScreenshotFact]
    public void RealClicksOpenTheLitPreview() => Sta.Run(async () =>
    {
        string dds = Path.Combine(samples.Folder, "a_n.dds");
        File.WriteAllBytes(dds, Array.Empty<byte>());
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings(),
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds") }),
            MapPreviews = new FakePreviews(),
        };
        window.Show();
        await window.CheckAsync(new[] { dds });
        Sta.Settle();
        var row = window.MapList.Rows.Items[0];
        window.MapList.Grid.ScrollIntoView(row);
        window.MapList.Grid.UpdateLayout();
        await RealMouse.Click((DataGridRow)window.MapList.Grid.ItemContainerGenerator.ContainerFromItem(row));
        Assert.Null(window.PreviewWindow);
        Assert.True(window.PreviewButton.IsEnabled, "a click on the map's row didn't enable Lit preview");
        await RealMouse.Click(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        Assert.NotNull(window.PreviewWindow);
        Assert.Equal("a_n.dds", window.PreviewWindow!.LabelShown);
        Assert.Equal(new[] { "Before the layout fix", "After the layout fix: green inverted" }, window.PreviewWindow.CaptionsShown);
        window.Close();
    });

    /// <summary>
    /// The lit preview's zoom with the real mouse (commit 2): two wheel notches over the first picture zoom both to
    /// 1.25^2 = 1.5625, a drag moves both by its distance, and a double-click returns to the whole map.
    /// </summary>
    [ScreenshotFact]
    public void RealWheelDragAndDoubleClickZoomTheLitPreview() => Sta.Run(async () =>
    {
        string dds = Path.Combine(samples.Folder, "a_n.dds");
        File.WriteAllBytes(dds, Array.Empty<byte>());
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings(),
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = new FixedSource(new[] { MapWindowTests.MapOutcome("a_n.dds") }),
            MapPreviews = new FakePreviews { Answer = (_, fix) => FakePreviews.Bump(fix) },
        };
        window.Show();
        await window.CheckAsync(new[] { dds });
        Sta.Settle();
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items[0];
        Sta.Settle();
        await RealMouse.Click(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        var preview = window.PreviewWindow!;
        var box = preview.PictureBoxes[0];
        await RealMouse.Wheel(box, 2);
        Assert.Equal(1.5625, preview.ZoomScale);
        var before = preview.PictureTransforms[0].Value;
        await RealMouse.Drag(box, new Vector(-40, -30));
        var after = preview.PictureTransforms[0].Value;
        // The pointer lands on whole pixels, so the distance is checked to within a DIP.
        Assert.InRange(after.OffsetX - before.OffsetX, -41, -39);
        Assert.InRange(after.OffsetY - before.OffsetY, -31, -29);
        Assert.Same(preview.PictureTransforms[0], preview.PictureTransforms[1]);
        await RealMouse.DoubleClick(box);
        Assert.Equal(1, preview.ZoomScale);
        window.Close();
    });

    [ScreenshotFact]
    public void RealClicksOpenEachOfTheMainWindowsTabs() => Sta.Run(async () =>
    {
        foreach (var theme in new[] { AppSettings.LightTheme, AppSettings.DarkTheme })
        {
            var window = await Shown(theme: theme);
            var tabs = ((System.Windows.Controls.TabControl)window.FindName("Tabs")).Items.Cast<System.Windows.Controls.TabItem>().ToList();
            foreach (int i in new[] { 1, 0 })
            {
                await RealMouse.Click(tabs[i]);
                Assert.True(tabs[i].IsSelected, $"{theme}: the click didn't open {tabs[i].Header}");
            }
            window.Close();
        }
    });

    [ScreenshotFact]
    public void TheRealWheelScrollsALongListBothWaysAndLeavesEveryFileOpen() => Sta.Run(async () =>
    {
        var window = await Shown(Samples.ManyOutcomes(20));
        var scroller = Scroller(window);
        await RealMouse.Wheel(window.Grid, -5);
        output.WriteLine($"after the wheel down: offset {scroller.VerticalOffset}, closed: {string.Join(", ", Closed(window))}");
        Assert.True(scroller.VerticalOffset > 0, "the wheel didn't move the list down");
        Assert.Empty(Closed(window));
        double down = scroller.VerticalOffset;
        await RealMouse.Wheel(window.Grid, 3);
        output.WriteLine($"after the wheel up: offset {scroller.VerticalOffset}, closed: {string.Join(", ", Closed(window))}");
        Assert.True(scroller.VerticalOffset < down, "the wheel didn't move the list up");
        Assert.Empty(Closed(window));
        window.Close();
    });

    static readonly Color DarkSelection = Color.FromRgb(0x3B, 0x4A, 0x61);

    /// <summary>The accent bar's width.</summary>
    const double BarWidth = 3;

    /// <summary>Selects a row the way an accessibility tool does: its automation peer's SelectionItem pattern.</summary>
    internal static void Select(MainWindow window, RowView entry)
    {
        Container(window, entry);
        var grid = (DataGridAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(window.Grid);
        // The peer caches its children; refresh them, as the rows shown change between calls.
        grid.ResetChildrenCache();
        var item = grid.GetChildren().OfType<ItemAutomationPeer>().First(p => p.Item == entry);
        ((ISelectionItemProvider)item.GetPattern(PatternInterface.SelectionItem)).Select();
        Sta.Settle();
    }

    /// <summary>
    /// How a row is drawn: the fill and text of its Detail cell, and the bar, the tick cell's <c>SelectionBar</c>
    /// rectangle (its width while shown, else 0). A header row has no cells, so no fill and no bar. Every cell of a row
    /// must share the fill (a tick cell with its own style once lost it), so a row whose cells differ fails here.
    /// </summary>
    static (Color Fill, Color Text, double Bar, Color BarColour) LookOf(MainWindow window, RowView entry) => LookOf(Container(window, entry));

    internal static (Color Fill, Color Text, double Bar, Color BarColour) LookOf(DataGridRow row)
    {
        var cells = RealMouse.FindAll<DataGridCell>(row).ToList();
        if (cells.Count == 0)
            return (Colors.Transparent, Colors.Transparent, 0, Colors.Transparent);
        static Color FillOf(DataGridCell cell) => (RealMouse.Find<Border>(cell)!.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
        var fill = FillOf(cells[^1]);
        Assert.All(cells, c => Assert.True(FillOf(c) == fill, $"cell {cells.IndexOf(c)} has fill {FillOf(c)}, the row {fill}"));
        var bar = RealMouse.FindAll<System.Windows.Shapes.Rectangle>(cells[0]).FirstOrDefault(r => r.Name == "SelectionBar");
        // Visibility, which the template's trigger sets at once, not IsVisible, which was seen to lag behind it.
        bool shown = bar is { Visibility: Visibility.Visible };
        return (fill, ((SolidColorBrush)cells[^1].Foreground).Color, shown ? bar!.ActualWidth : 0,
            shown ? ((SolidColorBrush)bar!.Fill).Color : Colors.Transparent);
    }

    static Color Resource(MainWindow window, string key) => ((SolidColorBrush)window.TryFindResource(key)).Color;

    /// <summary>The dark theme's selected row: slate fill, white text, a 3 px bar in the accent, all clear enough.</summary>
    static void AssertDarkSelection(MainWindow window, (Color Fill, Color Text, double Bar, Color BarColour) look, string kind)
    {
        Assert.True(look.Fill == DarkSelection, $"{kind}: fill {look.Fill}");
        Assert.True(look.Text == Colors.White, $"{kind}: text {look.Text}");
        Assert.True(look.Bar == BarWidth, $"{kind}: bar {look.Bar}");
        Assert.Equal(Resource(window, "AccentFillColorDefaultBrush"), look.BarColour);
        Assert.True(WindowTests.Contrast(look.Text, look.Fill) >= 4.5);
        foreach (var next in new[] { Theme.ColourOf("Group.Shade.Even", true), Theme.ColourOf("Group.Shade.Odd", true), look.Fill })
            Assert.True(WindowTests.Contrast(look.BarColour, next) >= 3, $"{kind}: bar against {next}: {WindowTests.Contrast(look.BarColour, next):0.00}");
    }

    [Fact]
    public void InTheDarkThemeEveryKindOfSelectedRowIsSlateWithAnAccentBar() => Sta.Run(async () =>
    {
        var window = await Shown(Samples.WithAFileWithNoMeshes(), AppSettings.DarkTheme);
        var scroller = RealMouse.Find<ScrollViewer>(window.Grid)!;
        var kinds = new (string Kind, RowView Entry)[]
        {
            ("a result row", window.Rows.Items.First(r => r.Row.Result != null)),
            ("an unreadable file's row", window.Rows.Items.First(r => r.Row.ReadError != null)),
            ("a no-meshes note row", window.Rows.Items.First(r => r.Row.Result == null && r.Row.ReadError == null)),
        };
        foreach (var (kind, entry) in kinds)
        {
            window.Grid.UpdateLayout();
            double before = scroller.ExtentWidth;
            output.WriteLine($"{kind}: before the selection, extent {before:F1}, viewport {scroller.ViewportWidth:F1}");
            Select(window, entry);
            AssertDarkSelection(window, LookOf(window, entry), kind);
            // Every other row shown, headers included, has no bar.
            foreach (var row in RealMouse.FindAll<DataGridRow>(window.Grid).Where(r => r.DataContext != entry))
                Assert.True(LookOf(row).Bar < BarWidth, $"{kind}: a bar on an unselected row");
            // The bar doesn't widen the row (a border on the row itself did that): the list is as wide as before the
            // selection. The list may scroll sideways already, since its columns fit their text (round 3).
            window.Grid.UpdateLayout();
            Assert.True(Math.Abs(scroller.ExtentWidth - before) < 0.5, $"{kind}: the selection widened the list from {before:F1} to {scroller.ExtentWidth:F1}");
        }
        window.Close();
    });

    [Fact]
    public void AfterScrollingALongListOnlyTheSelectedRowLooksSelected() => Sta.Run(async () =>
    {
        var window = await Shown(Samples.ManyOutcomes(20), AppSettings.DarkTheme);
        var selected = window.Rows.Items.First(r => r.Row.Result != null);
        Select(window, selected);
        var scroller = RealMouse.Find<ScrollViewer>(window.Grid)!;
        void NoOtherRowLooksSelected(string when)
        {
            foreach (var row in RealMouse.FindAll<DataGridRow>(window.Grid).Where(r => r.DataContext != selected && r.IsVisible))
            {
                var look = LookOf(row);
                Assert.True(look.Bar < BarWidth && look.Fill != DarkSelection, $"{when}: a reused row looks selected");
            }
        }
        while (scroller.VerticalOffset < scroller.ScrollableHeight)
        {
            scroller.PageDown();
            Sta.Settle();
            NoOtherRowLooksSelected("scrolling down");
        }
        scroller.ScrollToTop();
        Sta.Settle();
        NoOtherRowLooksSelected("back at the top");
        AssertDarkSelection(window, LookOf(window, selected), "the selected row after scrolling");
        window.Close();
    });

    [Fact]
    public void InTheLightThemeTheSelectionStaysFluents() => Sta.Run(async () =>
    {
        var window = await Shown(theme: AppSettings.LightTheme);
        var entry = window.Rows.Items.First(r => r.Row.Result != null);
        Select(window, entry);
        // The window's own keys only: Contains would also search Fluent's merged dictionaries.
        Assert.DoesNotContain("DataGridRowSelectedBackgroundThemeBrush", window.Resources.Keys.Cast<object>());
        var look = LookOf(window, entry);
        Assert.Equal(Resource(window, "DataGridRowSelectedBackgroundThemeBrush"), look.Fill);
        Assert.NotEqual(DarkSelection, look.Fill);
        Assert.True(look.Bar < BarWidth, $"a bar in the light theme: {look.Bar}");
        window.Close();
    });

    [ScreenshotFact]
    public void TheTickColumnsFunnelOpensWithTheRealMouseAndFitsItsHeader() => Sta.Run(async () =>
    {
        var window = await Shown();
        var funnel = RealMouse.Find<ToggleButton>(window.TickFilterHeader)!;
        var columnHeader = RealMouse.FindAll<DataGridColumnHeader>(window.Grid).First(h => h.Column == window.Grid.Columns[0]);
        var gripper = RealMouse.FindAll<Thumb>(columnHeader).First(t => t.Name == "PART_RightHeaderGripper");
        // The funnel lies inside the header, and its middle (where it is clicked) is clear of the column gripper.
        double left = funnel.TransformToAncestor(columnHeader).Transform(new Point(0, 0)).X;
        double gripperLeft = gripper.TransformToAncestor(columnHeader).Transform(new Point(0, 0)).X;
        Assert.True(left >= 0 && left + funnel.ActualWidth <= columnHeader.ActualWidth, $"funnel at {left}, {funnel.ActualWidth} wide, in {columnHeader.ActualWidth}");
        Assert.True(left + funnel.ActualWidth / 2 < gripperLeft, $"funnel middle {left + funnel.ActualWidth / 2}, gripper from {gripperLeft}");
        await RealMouse.Click(funnel);
        Assert.True(window.TickFilterHeader.DropDown.IsOpen);
        window.Close();
    });

    [ScreenshotFact]
    public void ARowClickedWithTheRealMouseInTheDarkThemeLooksSelected() => Sta.Run(async () =>
    {
        var window = await Shown(theme: AppSettings.DarkTheme);
        var entry = window.Rows.Items.First(r => r.Row.Result != null);
        await RealMouse.Click((FrameworkElement)window.Grid.Columns[5].GetCellContent(Container(window, entry)));
        Assert.Same(entry, window.Grid.SelectedItem);
        AssertDarkSelection(window, LookOf(window, entry), "a row clicked with the mouse");
        window.Close();
    });

    [ScreenshotFact]
    public void FixSelectedAndTheDialogsFixWorkWithTheRealMouse() => Sta.Run(async () =>
    {
        // sample_cape.flver is at a FLVER version the game's own files don't have: it goes only once its tick is clicked.
        var outcomes = Samples.Hashed(Samples.WithUnseenVersions());
        var window = await Shown(outcomes);
        var fixes = new RecordingFixSource();
        window.FixSource = fixes;
        var opened = new TaskCompletionSource<FixDialog>();
        window.FixDialogOpened += dialog => opened.TrySetResult(dialog);
        await RealMouse.Click(window.SelectButtons.Single(b => b.Rule.Id == "failing").Button);
        Assert.True(window.Fix.IsEnabled);
        await RealMouse.Click(window.Fix);
        var dialog = await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Sta.Settle();
        var version = Assert.Single(dialog.VersionBoxes);
        await RealMouse.Click(version);
        Assert.True(version.IsChecked);
        await RealMouse.Click(dialog.FixButtonControl);
        for (int i = 0; i < 50 && fixes.Fixes.Count == 0; i++)
            await Task.Delay(100);
        Assert.Single(fixes.Fixes);
        Assert.Equal(new[] { "sample_body.flver", "sample_cape.flver" }, fixes.Fixes[0].Select(r => Path.GetFileName(r.Path)));
        window.Close();
    });

    /// <summary>
    /// A header invoked through its automation peer (Enter, Space or a screen reader) highlights it, as a click does
    /// since review round 3, and leaves its file open; each file opens and closes by a double-click, all of them by
    /// Expand all and Collapse all.
    /// </summary>
    [Fact]
    public void AHeaderInvokedThroughItsAutomationPeerHighlightsIt() => Sta.Run(async () =>
    {
        var window = await Shown();
        foreach (var group in window.Rows.Groups.Take(2))
        {
            // Invoke queues the click on the dispatcher, so the dispatcher runs before the check.
            ((IInvokeProvider)new ButtonAutomationPeer(Header(window, group))).Invoke();
            Sta.Settle();
            Assert.Equal(new object[] { window.Rows.Entries.First(e => e.IsHeader && e.Group == group) }, window.Grid.SelectedItems.Cast<object>());
            Assert.True(group.IsExpanded);
            Assert.True(ShowsRowsOf(window, group));
        }
        window.Close();
    });
}
