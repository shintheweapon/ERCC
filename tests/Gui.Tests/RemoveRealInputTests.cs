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
    /// A real click on a DDS's "Source:" line highlights only that line (the part 6 hand run found it didn't); a
    /// Ctrl+click adds another map's row; Remove then keeps the DDS. A real click on Remove source still removes a source.
    /// </summary>
    [ScreenshotFact]
    public void AClickOnTheSourceLineHighlightsItAndRemoveSourceStillWorks() => Sta.Run(async () =>
    {
        string File(string name)
        {
            string path = Path.GetFullPath(Path.Combine(samples.Folder, name));
            System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
            return path;
        }
        string dds = File("x_n.dds"), other = File("a_n.dds"), image = File("s.png");
        var maps = new FixedSource(new[] { "x_n.dds", "a_n.dds", "s.png" }.Select(n => MapWindowTests.MapOutcome(n)).ToList());
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings { Theme = "light" },
            Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = maps,
            PickSourceFile = () => image,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        try
        {
            await window.CheckAsync(new[] { dds, other });
            window.ShowTab(1);
            Sta.Settle();
            var list = window.MapList;

            async Task PickSource()
            {
                list.Grid.SelectedItem = list.Rows.Items.First(r => r.Group.Path == dds && r.SourceOf == null);
                Sta.Settle();
                ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(window.PickSourceButton)
                    .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();
                // The peer's Invoke queues the click; let it run before waiting for the pick it starts.
                Sta.Settle();
                await window.LastPick!;
                Sta.Settle();
            }

            System.Windows.Controls.DataGridRow Row(RowView entry)
            {
                list.Grid.ScrollIntoView(entry);
                Sta.Settle();
                list.Grid.UpdateLayout();
                return (System.Windows.Controls.DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(entry);
            }

            await PickSource();
            var ddsRow = list.Rows.Items.First(r => r.Group.Path == dds && r.SourceOf == null);
            await RealMouse.Click(Row(ddsRow));
            var line = list.Rows.Entries.Single(e => e.IsSourceLine);
            var lineText = RealMouse.FindAll<System.Windows.Controls.TextBlock>(Row(line)).First(t => t.Text.StartsWith("Source: ", StringComparison.Ordinal));
            await RealMouse.Click(lineText);
            Assert.Equal(new object[] { line }, list.Grid.SelectedItems.Cast<object>());
            var otherRow = list.Rows.Items.First(r => r.Group.Path == other);
            await RealMouse.Click(Row(otherRow), control: true);
            Assert.Equal(2, list.Grid.SelectedItems.Count);
            await RealMouse.Click(list.Remove);
            Assert.Equal(new[] { dds }, window.ListedMaps);
            Assert.DoesNotContain(list.Rows.Entries, e => e.SourceOf != null);

            // Remove source, clicked: the link's text block holds only the link.
            await PickSource();
            line = list.Rows.Entries.Single(e => e.IsSourceLine);
            var linkText = RealMouse.FindAll<System.Windows.Controls.TextBlock>(Row(line)).Single(t => t.Inlines.OfType<System.Windows.Documents.Hyperlink>().Any());
            await RealMouse.Click(linkText);
            Assert.Equal(new[] { dds }, window.ListedMaps);
            Assert.DoesNotContain(list.Rows.Entries, e => e.SourceOf != null);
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

    /// <summary>
    /// Review round 3's rows, at the smallest size and at the first size, on both tabs, in both languages (the texconv band
    /// shown, as it takes the most height): every button of the filter row (the file filter, Remove highlighted files,
    /// Remove all files, the select buttons) ends inside the list; the file filter box is 130 wide; the action buttons sit
    /// on the row above the tick count, from the list's left edge, and at the first size end inside the list. What the
    /// smallest size cuts (an action's right edge past the list) and the Normal maps list's height are written beside the
    /// screenshots, for the README.
    /// </summary>
    [ScreenshotFact]
    public void TheListsRowsFitAtTheSmallestAndTheFirstSize() => Sta.Run(async () =>
    {
        string folder = Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS")!;
        var measured = new List<string>();
        foreach (var language in new[] { "en", "zh-CN" })
            foreach (var (width, height, small) in new[] { (820.0, 460.0, true), (1200.0, 680.0, false) })
            {
                var outcomes = Samples.Outcomes();
                var window = new MainWindow(new FixedSource(outcomes), new AppSettings { Language = language, Theme = "light" },
                    Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40, Width = width, Height = height,
                };
                window.ShowMessage = messages.Add;
                window.CrashLog = crashes;
                window.Show();
                await window.CheckAsync(samples.Files(outcomes));
                try
                {
                    foreach (var (tab, list) in new[] { (0, window.FlverList), (1, window.MapList) })
                    {
                        window.ShowTab(tab);
                        Sta.Settle();
                        list.UpdateLayout();
                        string where = $"{language}, {width:F0} x {height:F0}, tab {tab}";
                        double Right(FrameworkElement e) => e.TranslatePoint(new Point(e.ActualWidth, 0), list).X;
                        foreach (var item in list.FilterRow.Children.OfType<FrameworkElement>().Where(e => e.Visibility == Visibility.Visible))
                            Assert.True(Right(item) <= list.ActualWidth + 0.5, $"{where}: a filter-row item ends at {Right(item):F0}, the list at {list.ActualWidth:F0}");
                        Assert.Equal(130, list.FileFilter.Width);

                        var actions = list.ActionsRow;
                        var topLeft = actions.TranslatePoint(new Point(0, 0), list);
                        Assert.True(Math.Abs(topLeft.X) < 0.5, $"{where}: the actions start at {topLeft.X:F0}, not at the list's left edge");
                        double actionsBottom = topLeft.Y + actions.ActualHeight;
                        double countTop = list.CountRow.TranslatePoint(new Point(0, 0), list).Y;
                        Assert.True(actionsBottom <= countTop + 0.5 && countTop - actionsBottom < 16,
                            $"{where}: the actions end at {actionsBottom:F0}, the count row starts at {countTop:F0}");
                        var cut = RealMouse.FindAll<System.Windows.Controls.Button>(actions)
                            .Where(b => b.Visibility == Visibility.Visible && Right(b) > list.ActualWidth + 0.5).Select(b => (string)b.Content).ToList();
                        if (!small)
                            Assert.True(cut.Count == 0, $"{where}: actions cut: {string.Join(", ", cut)}");
                        measured.Add($"{where}: actions cut: {(cut.Count == 0 ? "none" : string.Join(", ", cut))}"
                            + (tab == 1 ? $"; the list (texconv band shown) is {list.Grid.ActualHeight:F1} DIPs high" : ""));

                        var picture = ScreenshotTests.SteadyCapture(new System.Windows.Interop.WindowInteropHelper(window).Handle);
                        Assert.False(ScreenshotTests.IsBlank(picture));
                        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
                        using var file = File.Create(Path.Combine(folder, $"rows_{width:F0}_tab{tab}_{language}.png"));
                        encoder.Save(file);
                    }
                }
                finally
                {
                    window.Close();
                }
            }
        File.WriteAllLines(Path.Combine(folder, "rows_measured.txt"), measured);
    });

    /// <summary>A real click on a map's header box ticks the map and leaves the file open; a second click unticks it.</summary>
    [ScreenshotFact]
    public void AClickOnAMapsBoxTicksItAndLeavesTheFileOpen() => Sta.Run(async () =>
    {
        string File(string name)
        {
            string path = Path.GetFullPath(Path.Combine(samples.Folder, name));
            System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
            return path;
        }
        string a = File("a_n.dds"), b = File("b_n.dds"), texconv = File("texconv.exe");
        var maps = new FixedSource(new[] { "a_n.dds", "b_n.dds" }.Select(n => MapWindowTests.MapOutcome(n)).ToList());
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings { Theme = "light", TexconvPath = texconv },
            Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = maps,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        try
        {
            await window.CheckAsync(new[] { a, b });
            window.ShowTab(1);
            Sta.Settle();
            var list = window.MapList;
            var group = list.Rows.Groups.Single(g => g.Path == a);
            var header = list.Rows.Entries.First(e => e.IsHeader && e.Group == group);
            list.Grid.ScrollIntoView(header);
            Sta.Settle();
            list.Grid.UpdateLayout();
            var row = (System.Windows.Controls.DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(header);
            var box = RealMouse.FindAll<System.Windows.Controls.CheckBox>(row).First(c => c.Visibility == Visibility.Visible);
            await RealMouse.Click(box);
            Sta.Settle();
            Assert.True(group.IsTicked, "a click on the box didn't tick the map");
            Assert.True(group.IsExpanded, "a click on the box closed the file");
            Assert.Equal("1 selected", list.TickCountText);
            await RealMouse.Click(box);
            Sta.Settle();
            Assert.False(group.IsTicked, "a second click didn't untick the map");
            Assert.True(group.IsExpanded);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// A file's header with the real mouse (review round 3), on the Normal maps tab: a click highlights only it and turns
    /// on Remove highlighted files, and the file stays open; a Ctrl+click adds another header and a second takes it off; a
    /// double-click closes the file and another opens it, the header highlighted after each; a Ctrl+double-click adds its
    /// header, as one Ctrl+click does, and closes its file.
    /// </summary>
    [ScreenshotFact]
    public void AClickOnAMapsHeaderHighlightsItAndADoubleClickClosesAndOpensIt() => Sta.Run(async () =>
    {
        string File(string name)
        {
            string path = Path.GetFullPath(Path.Combine(samples.Folder, name));
            System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
            return path;
        }
        string a = File("a_n.dds"), b = File("b_n.dds"), texconv = File("texconv.exe");
        var maps = new FixedSource(new[] { "a_n.dds", "b_n.dds" }.Select(n => MapWindowTests.MapOutcome(n)).ToList());
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings { Theme = "light", TexconvPath = texconv },
            Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = maps,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        try
        {
            await window.CheckAsync(new[] { a, b });
            window.ShowTab(1);
            Sta.Settle();
            var list = window.MapList;
            var (groupA, groupB) = (list.Rows.Groups.Single(g => g.Path == a), list.Rows.Groups.Single(g => g.Path == b));
            RowView HeaderOf(FileGroup group) => list.Rows.Entries.First(e => e.IsHeader && e.Group == group);
            System.Windows.Controls.Button ButtonOf(FileGroup group)
            {
                list.Grid.ScrollIntoView(HeaderOf(group));
                Sta.Settle();
                list.Grid.UpdateLayout();
                var row = (System.Windows.Controls.DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(HeaderOf(group));
                return RealMouse.Find<System.Windows.Controls.Button>(row)!;
            }
            object[] Highlighted() => list.Grid.SelectedItems.Cast<object>().ToArray();

            await RealMouse.Click(ButtonOf(groupA));
            Assert.Equal(new object[] { HeaderOf(groupA) }, Highlighted());
            Assert.True(list.Remove.IsEnabled, "Remove highlighted files is off with a header highlighted");
            Assert.True(groupA.IsExpanded, "a click on the header closed the file");
            await RealMouse.Click(ButtonOf(groupB), control: true);
            Assert.Equal(2, Highlighted().Length);
            await RealMouse.Click(ButtonOf(groupB), control: true);
            Assert.Equal(new object[] { HeaderOf(groupA) }, Highlighted());

            foreach (bool open in new[] { false, true })
            {
                await RealMouse.DoubleClick(ButtonOf(groupA));
                Assert.True(open == groupA.IsExpanded, $"a double-click left the file {(groupA.IsExpanded ? "open" : "closed")}");
                Assert.Equal(new object[] { HeaderOf(groupA) }, Highlighted());
            }

            await RealMouse.DoubleClick(ButtonOf(groupB), control: true);
            Assert.False(groupB.IsExpanded, "a Ctrl+double-click didn't close the file");
            Assert.Equal(new HashSet<object> { HeaderOf(groupA), HeaderOf(groupB) }, Highlighted().ToHashSet());
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// A real click on a row whose Detail is wider than the list highlights the row and leaves the list where it was
    /// sideways (review round 3: the columns fit their text; the grid used to scroll the clicked cell into view, to the
    /// list's far right). The real Down key then moves down the rows past the list's end: the list scrolls down, and
    /// still not sideways.
    /// </summary>
    [ScreenshotFact]
    public void AClickOnARowWithALongDetailLeavesTheListWhereItWas() => Sta.Run(async () =>
    {
        string File(string name)
        {
            string path = Path.GetFullPath(Path.Combine(samples.Folder, name));
            System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
            return path;
        }
        // Twenty maps, so the list scrolls down too.
        var names = Enumerable.Range(0, 20).Select(i => $"m{i:D2}_n.dds").ToArray();
        var paths = names.Select(File).ToArray();
        var window = new MainWindow(new FixedSource(Array.Empty<Core.Output.ResultsJson.FileOutcome>()), new AppSettings { Theme = "light" },
            Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40, Width = 820, Height = 600,
            MapSource = new FixedSource(names.Select(n => MapWindowTests.MapOutcome(n)).ToList()),
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        try
        {
            await window.CheckAsync(paths);
            window.ShowTab(1);
            Sta.Settle();
            var list = window.MapList;
            var scroller = RealMouse.Find<System.Windows.Controls.ScrollViewer>(list.Grid)!;
            list.Grid.UpdateLayout();
            Assert.True(scroller.ScrollableWidth > 0, "the list doesn't scroll sideways");
            var row = list.Rows.Items.First(r => r.Row.Result != null);
            var drawn = (System.Windows.Controls.DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(row);
            // The Detail cell, wider than the list: a click 20 DIPs into its part that shows.
            var cell = (FrameworkElement)((FrameworkElement)list.Grid.Columns[5].GetCellContent(drawn)).Parent;
            double left = cell.TranslatePoint(new Point(0, 0), scroller).X;
            Assert.True(left >= 0 && left < scroller.ViewportWidth - 40, $"the Detail cell starts at {left:F0}, the list is {scroller.ViewportWidth:F0} wide");
            Assert.True(cell.ActualWidth > scroller.ViewportWidth - left, "the Detail cell ends inside the list");
            await RealMouse.ClickAt(cell, new Point(20, cell.ActualHeight / 2));
            Assert.Equal(new object[] { row }, list.Grid.SelectedItems.Cast<object>());
            Assert.Equal(0, scroller.HorizontalOffset);

            Assert.True(scroller.ScrollableHeight > 0, "the list doesn't scroll down");
            await RealMouse.Press(RealMouse.VK_DOWN, 40);
            Assert.True(scroller.VerticalOffset > 0, "the Down key didn't scroll the list down");
            Assert.NotSame(row, list.Grid.SelectedItem);
            Assert.Equal(0, scroller.HorizontalOffset);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A real click on Remove all files empties the tab's list.</summary>
    [ScreenshotFact]
    public void AClickOnRemoveAllFilesEmptiesTheList() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = new MainWindow(new FixedSource(outcomes), new AppSettings { Theme = "light" },
            Path.Combine(samples.Folder, "settings.json"), CultureInfo.GetCultureInfo("en-GB"), () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        try
        {
            await window.CheckAsync(samples.Files(outcomes));
            Sta.Settle();
            Assert.NotEmpty(window.ListedFiles);
            await RealMouse.Click(window.FlverList.RemoveAll);
            Sta.Settle();
            Assert.Empty(window.ListedFiles);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The note's wording the user approved in part 7's mockup (2026-11-22), by language.</summary>
    static readonly Dictionary<string, string> DropNote = new()
    {
        ["en"] = "You can drop .flver files, normal maps or folders anywhere on this window. In folders, maps are the files whose names end in _n.dds.",
        ["zh-CN"] = "可将 .flver 文件、法线贴图或文件夹拖放到本窗口任意位置。文件夹中，文件名以 _n.dds 结尾的文件视为法线贴图。",
    };

    /// <summary>A string's value in the source resx file, found by walking up from the test's folder to the repo.</summary>
    static string ResxValue(string file, string key)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "src", "Core", file)))
            folder = folder.Parent;
        Assert.True(folder != null, $"no src/Core/{file} above {AppContext.BaseDirectory}");
        var data = System.Xml.Linq.XDocument.Load(Path.Combine(folder!.FullName, "src", "Core", file)).Root!.Elements("data")
            .Single(d => (string?)d.Attribute("name") == key);
        return (string)data.Element("value")!;
    }

    /// <summary>
    /// Part 7: the drop area is gone, and the note beside the toolbar buttons says that files and folders can be dropped
    /// anywhere, and how folders give normal maps. At the smallest size, in both languages: the note has the approved
    /// wording (also the resx's), ends inside the window, is shown whole in at most two lines, and the tabs start right
    /// under the toolbar row (its own 10 DIP margin). The Normal maps list's height with the texconv band is written
    /// beside the screenshots, for the README.
    /// </summary>
    [ScreenshotFact]
    public void TheDropNoteSitsBesideTheButtonsAndTheTabsFollowTheToolbar() => Sta.Run(async () =>
    {
        string folder = Environment.GetEnvironmentVariable("ERCC_SCREENSHOTS")!;
        var measured = new List<string>();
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
                Sta.Settle();
                window.UpdateLayout();
                var root = (FrameworkElement)window.Content;
                var note = (System.Windows.Controls.TextBlock)window.FindName("DropText");
                var tabs = (System.Windows.Controls.TabControl)window.FindName("Tabs");
                string resx = ResxValue(language == "en" ? "Strings.resx" : "Strings.zh-CN.resx", "gui.drop");
                Assert.Equal(DropNote[language], resx);
                Assert.Equal(DropNote[language], note.Text);

                var noteBox = note.TransformToAncestor(root).TransformBounds(new Rect(0, 0, note.ActualWidth, note.ActualHeight));
                Assert.True(noteBox.Right <= root.ActualWidth + 0.5, $"{language}: the note ends at {noteBox.Right:F0}, the window's content at {root.ActualWidth:F0}");
                note.Measure(new Size(note.ActualWidth, double.PositiveInfinity));
                Assert.True(note.DesiredSize.Height <= note.ActualHeight + 0.5, $"{language}: the note needs {note.DesiredSize.Height:F0} high and has {note.ActualHeight:F0}");
                double line = note.FontSize * note.FontFamily.LineSpacing;
                Assert.True(note.ActualHeight <= 2 * line + 1, $"{language}: the note is {note.ActualHeight:F0} high, more than two lines of {line:F0}");

                // The toolbar row is the panel holding Add files: the tabs follow it, and the note sits in it.
                var toolbar = (FrameworkElement)((FrameworkElement)window.FindName("AddButton")).Parent;
                double toolbarBottom = toolbar.TransformToAncestor(root).Transform(new Point(0, toolbar.ActualHeight)).Y;
                double tabsTop = tabs.TransformToAncestor(root).Transform(new Point(0, 0)).Y;
                Assert.True(Math.Abs(tabsTop - toolbarBottom - 10) < 0.5, $"{language}: the tabs start {tabsTop - toolbarBottom:F0} DIPs under the toolbar row, not 10");
                Assert.True(ReferenceEquals(note.Parent, toolbar), $"{language}: the note sits in a {note.Parent?.GetType().Name}, not in the toolbar row");

                window.ShowTab(1);
                Sta.Settle();
                window.MapList.UpdateLayout();
                measured.Add($"{language}: the Normal maps list at {window.ActualWidth:F0} x {window.ActualHeight:F0} with the texconv band is {window.MapList.Grid.ActualHeight:F1} DIPs high");
            }
            finally
            {
                window.Close();
            }
        }
        File.WriteAllLines(Path.Combine(folder, "drop_note_measured.txt"), measured);
    });
}
