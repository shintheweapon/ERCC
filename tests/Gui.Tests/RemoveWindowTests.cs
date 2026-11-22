using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Remove highlighted files (5c part 6), on both tabs, through the controls' automation peers: the files of the
/// highlighted rows go off the list, a DDS with its source, a source's rows alone take only the source; the files left
/// keep their ticks and whether they are open; nothing on disk changes. The windows are shown, so this class runs only
/// when the user says so. Every window gets a recorded crash log and caught messages; the class fails on either.
/// </summary>
public sealed class RemoveWindowTests : IDisposable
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

    MainWindow Window(IResultSource flver, IResultSource? maps = null, Func<string?>? pick = null, IMapPreviewSource? previews = null)
    {
        var window = new MainWindow(flver, new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = maps!,
            PickSourceFile = pick!,
            MapPreviews = previews!,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        return window;
    }

    string File(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(samples.Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    /// <summary>Highlights the entries as a screen reader would: the first through its row's peer Select, the rest AddToSelection.</summary>
    static void Highlight(ResultList list, params RowView[] entries)
    {
        bool first = true;
        foreach (var entry in entries)
        {
            list.Grid.ScrollIntoView(entry);
            Sta.Settle();
            list.Grid.UpdateLayout();
            var grid = (DataGridAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(list.Grid);
            grid.ResetChildrenCache();
            var peers = grid.GetChildren().OfType<ItemAutomationPeer>().ToList();
            var item = peers.FirstOrDefault(p => p.Item == entry);
            Assert.True(item != null, $"no peer for the row of {entry.Group.File} among {peers.Count}; in the view: {list.Rows.View.Contains(entry)}");
            var selection = (ISelectionItemProvider)item.GetPattern(PatternInterface.SelectionItem);
            if (first)
                selection.Select();
            else
                selection.AddToSelection();
            first = false;
            Sta.Settle();
        }
    }

    static void Invoke(Button button)
    {
        Assert.True(button.IsEnabled, $"{button.Content} is off");
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static RowView FirstRowOf(ResultList list, string path, bool source = false) =>
        list.Rows.Entries.First(e => !e.IsHeader && !e.IsSourceLine && SamePath(e.Group.Path, path) && (e.SourceOf != null) == source);

    static RowView HeaderOf(ResultList list, string path) => list.Rows.Entries.First(e => e.IsHeader && SamePath(e.Group.Path, path));

    static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static string FilesInStatus(MainWindow window) => window.StatusText.Split(' ')[0];

    // ---- The FLVER tab ----

    [Fact]
    public void TheHighlightedFilesGoOffTheListAndNothingOnDiskChanges() => Sta.Run(async () =>
    {
        var outcomes = Samples.ManyOutcomes(4);
        var window = Window(new FixedSource(outcomes));
        var paths = samples.Files(outcomes);
        var times = paths.ToDictionary(p => p, p => System.IO.File.GetLastWriteTimeUtc(p));
        await window.CheckAsync(paths);
        // A result row of the first file and the header of the second.
        Highlight(window.FlverList, FirstRowOf(window.FlverList, paths[0]), HeaderOf(window.FlverList, paths[1]));
        Invoke(window.FlverList.Remove);
        // The list is in path order; the sample files are not.
        Assert.Equal(paths.Skip(2).Select(Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase), window.ListedFiles.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal($"{paths.Length - 2}", FilesInStatus(window));
        Assert.True(window.CheckAgain.IsEnabled);
        foreach (var p in paths)
        {
            Assert.True(System.IO.File.Exists(p), p);
            Assert.Equal(times[p], System.IO.File.GetLastWriteTimeUtc(p));
            Assert.Empty(System.IO.File.ReadAllBytes(p));
        }
    });

    [Fact]
    public void TheFilesLeftKeepTheirTicksAndOpenStateAndTheFiltersStay() => Sta.Run(async () =>
    {
        // A list long enough to scroll, with an unreadable file (in ManyOutcomes) and a file with no meshes.
        var outcomes = Samples.ManyOutcomes(3).Append(Samples.WithAFileWithNoMeshes().Last()).ToList();
        var window = Window(new FixedSource(outcomes));
        var paths = samples.Files(outcomes).Select(Path.GetFullPath).ToArray();
        await window.CheckAsync(paths);
        var list = window.FlverList;
        string a = paths[0], b = paths[1], empty = paths[^1];
        var aRows = list.Rows.Items.Where(r => r.Group.Path == a && r.CanTick).ToList();
        var fail = aRows.First(r => r.Row.Result!.Verdict == Verdict.Fail);
        var pass = aRows.First(r => r.Row.Result!.Verdict == Verdict.Pass);
        fail.IsTicked = true;
        pass.IsTicked = true;
        list.Rows.Groups.Single(g => g.Path == b).IsExpanded = false;

        void TicksAndOpenStateKept()
        {
            var ticked = list.Rows.Items.Where(r => r.IsTicked).ToList();
            Assert.Equal(2, ticked.Count);
            Assert.All(ticked, r => Assert.Equal(a, r.Group.Path));
            Assert.Contains(ticked, r => ReferenceEquals(r.Row.Result, fail.Row.Result));
            Assert.Contains(ticked, r => ReferenceEquals(r.Row.Result, pass.Row.Result));
            Assert.False(list.Rows.Groups.Single(g => g.Path == b).IsExpanded);
            Assert.True(list.Rows.Groups.Where(g => g.Path != b).All(g => g.IsExpanded));
        }

        // First, with no filter: the file with no meshes, through its note row.
        Highlight(list, list.Rows.Entries.First(e => !e.IsHeader && e.Group.Path == empty));
        Invoke(list.Remove);
        Assert.DoesNotContain(empty, window.ListedFiles);
        TicksAndOpenStateKept();
        Assert.Equal("2 selected", window.TickCountText);

        // Then with a filter that hides the ticked Fail row: another file whose rows still show.
        list.Rows.Filter.SetVerdicts(Enum.GetValues<Verdict>().Where(v => v != Verdict.Fail));
        Sta.Settle();
        Assert.Equal(1, list.Rows.HiddenTickedCount);
        string c = paths[3];
        Highlight(list, list.Rows.View.Cast<RowView>().First(e => !e.IsHeader && e.Group.Path == c));
        Invoke(list.Remove);
        Assert.DoesNotContain(c, window.ListedFiles);
        TicksAndOpenStateKept();
        Assert.Equal(1, list.Rows.HiddenTickedCount);
        Assert.NotNull(list.Rows.Filter.Verdicts);
        Assert.Equal("2 selected, 1 of them hidden by filters", window.TickCountText);

        // Scrolling reuses rows: the tick boxes still show the ticks after a scroll to the end and back.
        list.Grid.ScrollIntoView(list.Rows.View.Cast<RowView>().Last());
        list.Grid.UpdateLayout();
        var shownPass = list.Rows.Items.First(r => ReferenceEquals(r.Row.Result, pass.Row.Result));
        var row = RealInputTests.Container(window, shownPass);
        Assert.True(RealMouse.Find<CheckBox>(row)!.IsChecked);
    });

    [Fact]
    public void OneNameInTwoFoldersRemovesOnlyTheHighlightedCopy() => Sta.Run(async () =>
    {
        string a = File(@"a\part.flver"), b = File(@"b\part.flver");
        var window = Window(new FixedSource(new[] { Samples.Outcomes()[0] with { File = "part.flver" } }));
        await window.CheckAsync(new[] { a });
        await window.CheckAsync(new[] { b });
        Assert.Equal($"part.flver ({Path.GetDirectoryName(a)})", window.Rows.LabelOf(a));
        Highlight(window.FlverList, FirstRowOf(window.FlverList, a));
        Invoke(window.FlverList.Remove);
        Assert.Equal(new[] { b }, window.ListedFiles);
        Assert.Equal("part.flver", window.Rows.LabelOf(b));
    });

    [Fact]
    public void EverythingRemovedLeavesCheckAgainAndRemoveOff() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = Window(new FixedSource(outcomes));
        await window.CheckAsync(samples.Files(outcomes));
        // Ctrl+A in the grid.
        window.Grid.SelectAll();
        Sta.Settle();
        Invoke(window.FlverList.Remove);
        Assert.Empty(window.ListedFiles);
        Assert.Empty(window.Rows.Items);
        Assert.False(window.CheckAgain.IsEnabled);
        Assert.False(window.FlverList.Remove.IsEnabled);
    });

    [Fact]
    public void AFileAddedAgainComesBackWithFreshRowsAndNoTicks() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var window = Window(new FixedSource(outcomes));
        var paths = samples.Files(outcomes).Select(Path.GetFullPath).ToArray();
        await window.CheckAsync(paths);
        var row = window.Rows.Items.First(r => r.Group.Path == paths[0] && r.CanTick);
        row.IsTicked = true;
        Highlight(window.FlverList, row);
        Invoke(window.FlverList.Remove);
        Assert.DoesNotContain(paths[0], window.ListedFiles);
        await window.CheckAsync(new[] { paths[0] });
        Assert.Contains(paths[0], window.ListedFiles);
        Assert.Equal(0, window.Rows.TickedCount);
    });

    [Fact]
    public void RemoveIsOffWithNothingHighlightedAndWhileACheckRuns() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var source = new HeldSecondRun(outcomes);
        var window = Window(source);
        await window.CheckAsync(samples.Files(outcomes));
        Assert.False(window.FlverList.Remove.IsEnabled);
        Highlight(window.FlverList, window.Rows.Items[0]);
        Assert.True(window.FlverList.Remove.IsEnabled);
        var again = window.RecheckAsync();
        await source.Started.Task;
        Sta.Settle();
        Highlight(window.FlverList, window.Rows.Items[0]);
        Assert.False(window.FlverList.Remove.IsEnabled);
        source.Release.SetResult();
        await again;
        Sta.Settle();
        Highlight(window.FlverList, window.Rows.Items[0]);
        Assert.True(window.FlverList.Remove.IsEnabled);
    });

    // ---- The Normal maps tab ----

    async Task<(MainWindow Window, string Dds, string Image)> MapWithSource(params string[] alsoListed)
    {
        string dds = File("x_n.dds"), image = File("s.png");
        var names = new[] { "x_n.dds", "s.png" }.Concat(alsoListed.Select(Path.GetFileName)).Distinct();
        var maps = new FixedSource(names.Select(n => MapWindowTests.MapOutcome(n!)).ToList());
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, pick: () => image);
        await window.CheckAsync(new[] { dds }.Concat(alsoListed));
        window.ShowTab(1);
        Sta.Settle();
        window.MapList.Grid.SelectedItem = FirstRowOf(window.MapList, dds);
        Sta.Settle();
        Invoke(window.PickSourceButton);
        await window.LastPick!;
        Assert.Contains(window.MapList.Rows.Entries, e => e.IsSourceLine);
        return (window, dds, image);
    }

    [Fact]
    public void ADdsGoesWithItsSource() => Sta.Run(async () =>
    {
        var (window, dds, _) = await MapWithSource();
        Highlight(window.MapList, FirstRowOf(window.MapList, dds));
        Invoke(window.MapList.Remove);
        Assert.Empty(window.ListedMaps);
        Assert.Empty(window.MapList.Rows.Entries);
        Assert.Equal("0", FilesInStatus(window));
    });

    [Fact]
    public void ASourceLineAloneTakesOnlyTheSourceOff() => Sta.Run(async () =>
    {
        var (window, dds, _) = await MapWithSource();
        Highlight(window.MapList, window.MapList.Rows.Entries.Single(e => e.IsSourceLine));
        Invoke(window.MapList.Remove);
        Assert.Equal(new[] { dds }, window.ListedMaps);
        Assert.DoesNotContain(window.MapList.Rows.Entries, e => e.SourceOf != null);
    });

    [Fact]
    public void ASourceRowAloneTakesOnlyTheSourceOff() => Sta.Run(async () =>
    {
        var (window, dds, _) = await MapWithSource();
        Highlight(window.MapList, FirstRowOf(window.MapList, dds, source: true));
        Invoke(window.MapList.Remove);
        Assert.Equal(new[] { dds }, window.ListedMaps);
        Assert.DoesNotContain(window.MapList.Rows.Entries, e => e.SourceOf != null);
    });

    [Fact]
    public void AnImageListedOnItsOwnAndAsASourceLeavesOnlyTheListingHighlighted() => Sta.Run(async () =>
    {
        string own = File("s.png");
        var (window, dds, image) = await MapWithSource(own);
        var list = window.MapList;
        // A tick in each place, through the map boxes (review round 3): the image's own listing, and the DDS, whose box
        // covers its source's rows under it.
        var ownRow = list.Rows.Items.First(r => SamePath(r.Group.Path, image) && r.SourceOf == null && r.CanTick);
        var sourceRow = list.Rows.Items.First(r => SamePath(r.Group.Path, dds) && r.SourceOf != null && r.CanTick);
        Assert.Same(ownRow.Row.Result, sourceRow.Row.Result);
        MapTickWindowTests.TickMap(list, image);
        MapTickWindowTests.TickMap(list, dds);
        Highlight(list, ownRow);
        Invoke(list.Remove);
        Assert.Equal(new[] { dds }, window.ListedMaps);
        Assert.Single(list.Rows.Entries, e => e.IsSourceLine);
        // The DDS keeps its tick, its source's rows included, by the same result objects.
        var group = Assert.Single(list.Rows.Groups);
        Assert.True(group.IsTicked);
        Assert.All(list.Rows.Items.Where(r => r.CanTick), r => Assert.True(r.IsTicked));
        Assert.Contains(list.Rows.Items, r => r.IsTicked && r.SourceOf != null && ReferenceEquals(r.Row.Result, sourceRow.Row.Result));
        Assert.Equal("1 selected", list.TickCountText);
    });

    // ---- A click on a Source line (part 6 follow-up: the hand run found a click didn't highlight it) ----

    /// <summary>The Source line's row as drawn, after scrolling to the end of the list and back, so the row is a reused one.</summary>
    static DataGridRow SourceLineRow(ResultList list)
    {
        var line = list.Rows.Entries.Single(e => e.IsSourceLine);
        list.Grid.ScrollIntoView(list.Rows.View.Cast<RowView>().Last());
        Sta.Settle();
        list.Grid.ScrollIntoView(list.Rows.View.Cast<RowView>().First());
        Sta.Settle();
        list.Grid.ScrollIntoView(line);
        Sta.Settle();
        list.Grid.UpdateLayout();
        return (DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(line);
    }

    /// <summary>
    /// A left button press on an element, as the mouse sends it: a bubbling MouseDown, which WPF raises again as
    /// MouseLeftButtonDown on each element of its route (that one is a direct event, and raised on its own it would
    /// reach no parent).
    /// </summary>
    static void PressLeft(IInputElement element)
    {
        element.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
            System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseDownEvent });
        Sta.Settle();
    }

    async Task<(MainWindow Window, string Dds)> MapWithSourceInALongList()
    {
        // Twelve more maps, listed before x_n.dds, so the list scrolls.
        var more = Enumerable.Range(0, 12).Select(i => File($"m{i:D2}_n.dds")).ToArray();
        var (window, dds, _) = await MapWithSource(more);
        return (window, dds);
    }

    [Fact]
    public void AClickOnTheSourceLineHighlightsOnlyIt() => Sta.Run(async () =>
    {
        var (window, dds) = await MapWithSourceInALongList();
        var list = window.MapList;
        Highlight(list, FirstRowOf(list, dds));
        var row = SourceLineRow(list);
        var text = RealMouse.FindAll<TextBlock>(row).First(t => t.Text.StartsWith("Source: ", StringComparison.Ordinal));
        PressLeft(text);
        var line = list.Rows.Entries.Single(e => e.IsSourceLine);
        Assert.Equal(new object[] { line }, list.Grid.SelectedItems.Cast<object>());
        Invoke(list.Remove);
        Assert.Contains(dds, window.ListedMaps);
        Assert.DoesNotContain(list.Rows.Entries, e => e.SourceOf != null);
    });

    [Fact]
    public void AClickOnRemoveSourceLeavesTheHighlightAlone() => Sta.Run(async () =>
    {
        var (window, dds) = await MapWithSourceInALongList();
        var list = window.MapList;
        var own = FirstRowOf(list, dds);
        Highlight(list, own);
        var row = SourceLineRow(list);
        var link = RealMouse.FindAll<TextBlock>(row).SelectMany(t => t.Inlines.OfType<Hyperlink>()).Single();
        PressLeft((IInputElement)link.Inlines.FirstInline);
        Assert.Equal(new object[] { own }, list.Grid.SelectedItems.Cast<object>());
    });

    // ---- How a highlighted Source line looks (c1addee's hand run found it drew no highlight) ----

    /// <summary>
    /// The Source line as drawn: its frame's fill, the colours of its arrow, its "Source:" text and its Remove source
    /// link, and its bar (a rectangle named <c>SelectionBar</c>; its width while shown, else 0).
    /// </summary>
    static (Color Fill, Color Arrow, Color Text, Color Link, double Bar, Color BarColour) SourceLineLook(DataGridRow row)
    {
        static Color Colour(Brush? brush) => (brush as SolidColorBrush)?.Color ?? Colors.Transparent;
        var texts = RealMouse.FindAll<TextBlock>(row).ToList();
        var arrow = texts.First(t => t.Text.StartsWith("↳", StringComparison.Ordinal));
        var text = texts.First(t => t.Text.StartsWith("Source: ", StringComparison.Ordinal));
        var link = texts.SelectMany(t => t.Inlines.OfType<Hyperlink>()).Single();
        var bar = RealMouse.FindAll<System.Windows.Shapes.Rectangle>(row).FirstOrDefault(r => r.Name == "SelectionBar");
        // Visibility, which the template's trigger sets at once, not IsVisible, which was seen to lag behind it.
        bool shown = bar is { Visibility: Visibility.Visible };
        return (Colour(RealMouse.Find<Border>(row)!.Background), Colour(arrow.Foreground), Colour(text.Foreground),
            Colour(link.Foreground), shown ? bar!.ActualWidth : 0, shown ? Colour(bar!.Fill) : Colors.Transparent);
    }

    /// <summary>
    /// A highlighted Source line takes the look a highlighted check row has in the same window: its fill and its text
    /// colour (the link's too), and in dark the accent bar. Unhighlighted again, it looks as before. In light, in dark
    /// after a switch, and in light again after switching back.
    /// </summary>
    [Fact]
    public void AHighlightedSourceLineLooksLikeAHighlightedRow() => Sta.Run(async () =>
    {
        var (window, dds) = await MapWithSourceInALongList();
        var list = window.MapList;
        foreach (string theme in new[] { "light", "dark", "light" })
        {
            window.ApplySettings(new AppSettings { Theme = theme });
            Sta.Settle();
            bool dark = theme == "dark";
            Assert.Equal(dark, window.IsDarkTheme);
            var check = FirstRowOf(list, dds);
            Highlight(list, check);
            var row = RealInputTests.LookOf((DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(check));
            Assert.True(row.Fill != Colors.Transparent, $"{theme}: the highlighted check row draws no fill");
            Assert.True(dark == row.Bar > 0, $"{theme}: the highlighted check row's bar is {row.Bar} wide");
            var plain = SourceLineLook(SourceLineRow(list));

            var lineRow = SourceLineRow(list);
            PressLeft(RealMouse.FindAll<TextBlock>(lineRow).First(t => t.Text.StartsWith("Source: ", StringComparison.Ordinal)));
            var line = list.Rows.Entries.Single(e => e.IsSourceLine);
            Assert.Equal(new object[] { line }, list.Grid.SelectedItems.Cast<object>());
            list.Grid.UpdateLayout();
            var look = SourceLineLook((DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(line));
            Assert.True(look.Fill == row.Fill, $"{theme}: the highlighted Source line's fill is {look.Fill}, a highlighted row's {row.Fill}");
            Assert.Equal((row.Text, row.Text, row.Text), (look.Arrow, look.Text, look.Link));
            Assert.Equal((row.Bar, row.BarColour), (look.Bar, look.BarColour));

            Highlight(list, check);
            Assert.Equal(plain, SourceLineLook(SourceLineRow(list)));
        }
    });

    [Fact]
    public void TheLitPreviewOfARemovedMapAsksForAMap() => Sta.Run(async () =>
    {
        string m = File("m_n.dds"), n = File("n_n.dds");
        var previews = new FakePreviews();
        var maps = new FixedSource(new[] { MapWindowTests.MapOutcome("m_n.dds"), MapWindowTests.MapOutcome("n_n.dds") });
        var window = Window(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), maps, previews: previews);
        await window.CheckAsync(new[] { m, n });
        window.ShowTab(1);
        Sta.Settle();
        Highlight(window.MapList, FirstRowOf(window.MapList, m));
        Invoke(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        Assert.NotNull(window.PreviewWindow);
        Assert.Equal("m_n.dds", window.PreviewWindow!.LabelShown);
        Invoke(window.MapList.Remove);
        Assert.Equal(new[] { n }, window.ListedMaps);
        Assert.Equal("Select one map to see it lit.", window.PreviewWindow!.MessageShown);
        Assert.False(window.PreviewButton.IsEnabled);
        window.PreviewWindow.Close();
    });

    // ---- Remove all files (review round 3) ----

    /// <summary>Each file's size and last write time, read from the disk.</summary>
    static Dictionary<string, (long Size, DateTime Time)> OnDisk(IEnumerable<string> paths) =>
        paths.ToDictionary(p => p, p => (new FileInfo(p).Length, System.IO.File.GetLastWriteTimeUtc(p)), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void RemoveAllFilesEmptiesOnlyThatTabsListAndNoFileOnDiskChanges() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var flverPaths = samples.Files(outcomes).Select(Path.GetFullPath).ToArray();
        string m = File("m_n.dds"), n = File("n_n.dds");
        var previews = new FakePreviews();
        var maps = new FixedSource(new[] { MapWindowTests.MapOutcome("m_n.dds"), MapWindowTests.MapOutcome("n_n.dds") });
        var window = Window(new FixedSource(outcomes), maps, previews: previews);
        await window.CheckAsync(flverPaths.Append(m).Append(n));
        var before = OnDisk(flverPaths.Append(m).Append(n));
        window.ShowTab(1);
        Sta.Settle();
        Highlight(window.MapList, FirstRowOf(window.MapList, m));
        Invoke(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        Assert.Equal("m_n.dds", window.PreviewWindow!.LabelShown);

        // The Normal maps tab's button empties that list only.
        Invoke(window.MapList.RemoveAll);
        Assert.Empty(window.ListedMaps);
        Assert.Empty(window.MapList.Rows.Groups);
        Assert.Equal(flverPaths.Length, window.ListedFiles.Count);
        Assert.Equal(flverPaths.Length.ToString(CultureInfo.InvariantCulture), FilesInStatus(window));
        Assert.Equal("Select one map to see it lit.", window.PreviewWindow!.MessageShown);
        Assert.False(window.MapList.RemoveAll.IsEnabled, "Remove all files is on with an empty list");
        Assert.True(window.CheckAgain.IsEnabled, "Check again is off while the FLVER tab still lists files");
        window.PreviewWindow.Close();

        // Then the FLVER tab's.
        window.ShowTab(0);
        Sta.Settle();
        Invoke(window.FlverList.RemoveAll);
        Assert.Empty(window.ListedFiles);
        Assert.Empty(window.Rows.Items);
        Assert.False(window.FlverList.RemoveAll.IsEnabled);
        Assert.False(window.CheckAgain.IsEnabled);

        // Nothing on disk changed.
        Assert.Equal(before, OnDisk(before.Keys));
    });

    [Fact]
    public void RemoveAllFilesIsOffWhileACheckRuns() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var source = new HeldSecondRun(outcomes);
        var window = Window(source);
        await window.CheckAsync(samples.Files(outcomes));
        Assert.True(window.FlverList.RemoveAll.IsEnabled);
        var again = window.RecheckAsync();
        await source.Started.Task;
        Sta.Settle();
        Assert.False(window.FlverList.RemoveAll.IsEnabled);
        source.Release.SetResult();
        await again;
        Sta.Settle();
        Assert.True(window.FlverList.RemoveAll.IsEnabled);
    });
}

/// <summary>A result source whose first run gives the outcomes at once, and whose later runs wait until released.</summary>
sealed class HeldSecondRun(IReadOnlyList<ResultsJson.FileOutcome> outcomes) : IResultSource
{
    readonly FixedSource fixedSource = new(outcomes);
    int runs;

    public TaskCompletionSource Started { get; } = new();

    public TaskCompletionSource Release { get; } = new();

    public async Task<IReadOnlyList<ResultsJson.FileOutcome>> CheckAsync(IReadOnlyList<string> files, IProgress<int> progress, CancellationToken token)
    {
        if (runs++ > 0)
        {
            Started.TrySetResult();
            await Release.Task;
        }
        return await fixedSource.CheckAsync(files, progress, token);
    }
}
