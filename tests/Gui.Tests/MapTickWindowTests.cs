using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// One tick box per map on the Normal maps tab (review round 3): each map that has something to fix or save shows a box
/// on its header and its rows show none; the box ticks every tickable row of the map, its own and its source image's (what
/// Select all does to that map); the select buttons tick whole maps; the first column's filter works by map; a reused
/// header row shows its own map's state. The FLVER tab keeps its row boxes. Through the controls' automation peers; the
/// expected values are written out here. The windows are shown, so this class runs only when the user says so.
/// </summary>
public sealed class MapTickWindowTests : IDisposable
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

    string File(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(samples.Folder, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    AppSettings WithTexconv() => new() { TexconvPath = File("tools/texconv.exe"), Language = AppSettings.EnglishLanguage };

    MainWindow Window(IReadOnlyList<ResultsJson.FileOutcome> maps, AppSettings? settings = null, Func<string?>? pick = null,
        IReadOnlyList<ResultsJson.FileOutcome>? flver = null)
    {
        var window = new MainWindow(new FixedSource(flver ?? Array.Empty<ResultsJson.FileOutcome>()), settings ?? WithTexconv(),
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = new FixedSource(maps),
            PickSourceFile = pick!,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        return window;
    }

    /// <summary>A map with a failing layout (or a passing one), and one that may not be a normal map (a Review row only).</summary>
    static ResultsJson.FileOutcome Map(string name, bool wrong = true, bool normal = true) => MapFixWindowTests.Map(name, wrong, normal);

    /// <summary>A map that couldn't be read: no results, so nothing to tick.</summary>
    static ResultsJson.FileOutcome Unreadable(string name) => MapWindowTests.MapOutcome(name) with
    {
        Results = Array.Empty<CheckResult>(), ReadError = "boom", ReadErrorKind = Core.Flver.ReadErrorKind.Internal,
    };

    static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static FileGroup GroupOf(ResultList list, string path) => list.Rows.Groups.Single(g => SamePath(g.Path, path));

    static RowView HeaderOf(ResultList list, FileGroup group) => list.Rows.Entries.First(e => e.IsHeader && e.Group == group);

    /// <summary>The row the grid draws for an entry, scrolled into view.</summary>
    static DataGridRow RowOf(ResultList list, RowView entry)
    {
        list.Grid.ScrollIntoView(entry);
        Sta.Settle();
        list.Grid.UpdateLayout();
        return (DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(entry);
    }

    /// <summary>
    /// Whether an element is shown in its row: it and every parent up to the row are Visible (Visibility, which a binding
    /// sets at once, not IsVisible, which was seen to lag behind it).
    /// </summary>
    static bool Shown(DependencyObject element, DataGridRow row)
    {
        for (var at = element; at != null && at != row; at = System.Windows.Media.VisualTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible })
                return false;
        return true;
    }

    /// <summary>The tick box a map's header shows, or null.</summary>
    static CheckBox? BoxOf(ResultList list, FileGroup group)
    {
        var row = RowOf(list, HeaderOf(list, group));
        return RealMouse.FindAll<CheckBox>(row).FirstOrDefault(b => Shown(b, row));
    }

    static bool ShowsABox(ResultList list, RowView entry)
    {
        var row = RowOf(list, entry);
        return RealMouse.FindAll<CheckBox>(row).Any(b => Shown(b, row));
    }

    static void Toggle(CheckBox box)
    {
        ((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)!).Toggle();
        Sta.Settle();
    }

    static void Invoke(Button button)
    {
        Assert.True(button.IsEnabled, $"{button.Content} is off");
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static void Press(ResultList list, string rule) => Invoke(list.SelectButtons.Single(b => b.Rule.Id == rule).Button);

    static async Task Pick(MainWindow window, string dds)
    {
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items.First(r => SamePath(r.Group.Path, dds) && r.SourceOf == null);
        Sta.Settle();
        Invoke(window.PickSourceButton);
        await window.LastPick!;
    }

    /// <summary>Ticks a map the way a user does: its header box, through the box's peer (for other test classes too).</summary>
    internal static void TickMap(ResultList list, string path)
    {
        // The box is drawn only in a shown window; some test classes build windows they don't show.
        if (System.Windows.Window.GetWindow(list) is { IsVisible: false } window)
        {
            window.Show();
            Sta.Settle();
        }
        var box = BoxOf(list, GroupOf(list, path));
        Assert.True(box != null, $"{Path.GetFileName(path)} shows no box");
        Assert.True(box!.IsChecked != true, $"{Path.GetFileName(path)} is ticked already");
        Toggle(box);
    }

    static List<RowView> Tickable(FileGroup group) => group.Rows.Where(r => r.CanTick).ToList();

    static bool AllTicked(FileGroup group) => Tickable(group).All(r => r.IsTicked);

    static bool NoneTicked(FileGroup group) => group.Rows.All(r => !r.IsTicked);

    [Fact]
    public void EachMapWithSomethingToTickHasOneBoxOnItsHeaderAndItsRowsHaveNone() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), c = File("c_n.dds"), d = File("d_n.dds");
        var flver = Samples.Outcomes();
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds", wrong: false), Map("c_n.dds", wrong: false, normal: false), Unreadable("d_n.dds") },
            flver: flver);
        await window.CheckAsync(new[] { a, b, c, d }.Concat(samples.Files(flver)));
        window.ShowTab(1);
        Sta.Settle();
        var maps = window.MapList;
        foreach (var (path, box) in new[] { (a, true), (b, true), (c, true), (d, false) })
            Assert.True(box == (BoxOf(maps, GroupOf(maps, path)) != null), $"{Path.GetFileName(path)}: a header box shown is {!box}");
        foreach (var row in maps.Rows.Items)
            Assert.False(ShowsABox(maps, row), $"{row.Group.File} {row.CheckText}: a row shows a tick box");

        window.ShowTab(0);
        Sta.Settle();
        var flverList = window.FlverList;
        foreach (var group in flverList.Rows.Groups)
            Assert.True(BoxOf(flverList, group) == null, $"{group.File}: a FLVER header shows a tick box");
        Assert.Contains(flverList.Rows.Items, r => r.CanTick && ShowsABox(flverList, r));
    });

    [Fact]
    public void MapsListedWhileTexconvIsNotSetHaveNoBox() => Sta.Run(async () =>
    {
        string a = File("a_n.dds");
        // The window's own map source, which lists each map as "could not be checked: texconv is not set".
        var window = new MainWindow(new FixedSource(Array.Empty<ResultsJson.FileOutcome>()), new AppSettings { Language = AppSettings.EnglishLanguage },
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        await window.CheckAsync(new[] { a });
        Assert.True(window.TexconvBandShown);
        var group = GroupOf(window.MapList, a);
        Assert.False(group.CanTick);
        Assert.Null(BoxOf(window.MapList, group));
    });

    [Fact]
    public void TheBoxTicksTheMapWithItsSourceAndTheCountSaysOne() => Sta.Run(async () =>
    {
        string dds = File("x_n.dds"), image = File("s.png");
        var window = Window(new[] { Map("x_n.dds"), Map("s.png", wrong: false) }, pick: () => image);
        await window.CheckAsync(new[] { dds });
        await Pick(window, dds);
        var list = window.MapList;
        var group = GroupOf(list, dds);
        Assert.True(group.CanTick);
        // Two tickable rows of its own (layout, looks like a normal map) and two of its source's; the format rows are Info.
        Assert.Equal(2, Tickable(group).Count(r => r.SourceOf == null));
        Assert.Equal(2, Tickable(group).Count(r => r.SourceOf != null));

        Toggle(BoxOf(list, group)!);
        Assert.True(AllTicked(group), "the box left a row of the map unticked");
        Assert.True(group.IsTicked);
        Assert.Equal("1 selected", list.TickCountText);
        var (ticked, own, source) = Assert.Single(list.Rows.TickedMaps);
        Assert.Same(group, ticked);
        Assert.Equal(2, own.Count);
        Assert.Equal(2, source.Count);

        // A double-click on the rest of the header still opens and closes the file, and leaves the tick (a click
        // highlights the header since review round 3; the double-click event as WPF raises it on the second press).
        void DoubleClickHeader() => RealMouse.FindAll<Button>(RowOf(list, HeaderOf(list, group))).First().RaiseEvent(
            new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
            {
                RoutedEvent = Control.MouseDoubleClickEvent,
            });
        DoubleClickHeader();
        Sta.Settle();
        Assert.False(group.IsExpanded);
        Assert.True(group.IsTicked);
        DoubleClickHeader();
        Sta.Settle();
        Assert.True(group.IsExpanded);

        Toggle(BoxOf(list, group)!);
        Assert.True(NoneTicked(group), "the box left a row of the map ticked");
        Assert.False(group.IsTicked);
        Assert.Equal("0 selected", list.TickCountText);
        Assert.Empty(list.Rows.TickedMaps);
    });

    [Fact]
    public void TheSelectButtonsTickWholeMapsAndAHiddenMapKeepsItsTick() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), c = File("c_n.dds");
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds", wrong: false), Map("c_n.dds", wrong: false, normal: false) });
        await window.CheckAsync(new[] { a, b, c });
        var list = window.MapList;
        FileGroup A = GroupOf(list, a), B = GroupOf(list, b), C = GroupOf(list, c);

        // a has the only failing row: its whole map is ticked, its passing row too.
        Press(list, "failing");
        Assert.True(AllTicked(A), "Select failing left a row of the failing map unticked");
        Assert.True(NoneTicked(B) && NoneTicked(C), "Select failing ticked a map with no failing row");
        Assert.Equal("1 selected", list.TickCountText);

        Press(list, "all");
        Assert.True(AllTicked(A) && AllTicked(B) && AllTicked(C));
        Assert.Equal("3 selected", list.TickCountText);

        // With only b shown, Select failing unticks b; a and c are hidden and keep their ticks.
        list.Rows.Filter.SetText(TextColumn.File, "b_n");
        Sta.Settle();
        Press(list, "failing");
        Assert.True(NoneTicked(B));
        Assert.True(AllTicked(A) && AllTicked(C), "a hidden map lost its tick");
        Assert.Equal("2 selected, 2 of them hidden by filters", list.TickCountText);
    });

    /// <summary>Ticks the first column's filter values with these labels and applies them with OK, through the peers.</summary>
    static void ChooseTicks(ResultList list, params string[] labels)
    {
        var header = list.TickFilterHeader;
        header.Open();
        var boxes = Logical<CheckBox>(header.DropDown.Child).Skip(1).ToList();
        foreach (var box in boxes.Where(b => (b.IsChecked == true) != labels.Contains((string)b.Content)))
            ((IToggleProvider)new ToggleButtonAutomationPeer(box)).Toggle();
        var ok = Logical<Button>(header.DropDown.Child).First();
        ((IInvokeProvider)new ButtonAutomationPeer(ok)).Invoke();
        Sta.Settle();
    }

    static IEnumerable<T> Logical<T>(object root) where T : DependencyObject
    {
        if (root is not DependencyObject node)
            yield break;
        if (node is T found)
            yield return found;
        foreach (var child in LogicalTreeHelper.GetChildren(node))
            foreach (var deeper in Logical<T>(child))
                yield return deeper;
    }

    static HashSet<string> ShownFiles(ResultList list) =>
        list.Rows.View.Cast<RowView>().Where(e => !e.IsHeader).Select(e => e.Group.File).ToHashSet();

    [Fact]
    public void TheFirstColumnFiltersByMap() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), d = File("d_n.dds");
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds", wrong: false), Unreadable("d_n.dds") });
        await window.CheckAsync(new[] { a, b, d });
        var list = window.MapList;
        Toggle(BoxOf(list, GroupOf(list, a))!);

        ChooseTicks(list, "Selected");
        Assert.Equal(new HashSet<string> { "a_n.dds" }, ShownFiles(list));
        ChooseTicks(list, "Not selected");
        Assert.Equal(new HashSet<string> { "b_n.dds" }, ShownFiles(list));
        ChooseTicks(list, "Can't be selected");
        Assert.Equal(new HashSet<string> { "d_n.dds" }, ShownFiles(list));
    });

    [Fact]
    public void AfterScrollingEachHeaderBoxShowsItsOwnMap() => Sta.Run(async () =>
    {
        var names = Enumerable.Range(0, 24).Select(i => $"m{i:D2}_n.dds").ToArray();
        var paths = names.Select(File).ToArray();
        var window = Window(names.Select(n => Map(n)).ToList());
        await window.CheckAsync(paths);
        var list = window.MapList;
        // Every third map ticked, through its own box.
        var ticked = paths.Where((_, i) => i % 3 == 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in ticked)
            Toggle(BoxOf(list, GroupOf(list, path))!);
        var entries = list.Rows.View.Cast<RowView>().ToList();
        list.Grid.ScrollIntoView(entries[^1]);
        Sta.Settle();
        list.Grid.ScrollIntoView(entries[0]);
        Sta.Settle();
        foreach (var path in paths)
        {
            var box = BoxOf(list, GroupOf(list, path))!;
            Assert.True((box.IsChecked == true) == ticked.Contains(path), $"{Path.GetFileName(path)}: its box shows {box.IsChecked}");
            Assert.True(ticked.Contains(path) ? AllTicked(GroupOf(list, path)) : NoneTicked(GroupOf(list, path)),
                $"{Path.GetFileName(path)}: its rows' ticks changed while scrolling");
        }
    });

    [Fact]
    public void RemoveHighlightedFilesKeepsTheMapTicksOfTheFilesLeft() => Sta.Run(async () =>
    {
        string a = File("a_n.dds"), b = File("b_n.dds"), c = File("c_n.dds");
        var window = Window(new[] { Map("a_n.dds"), Map("b_n.dds"), Map("c_n.dds") });
        await window.CheckAsync(new[] { a, b, c });
        var list = window.MapList;
        Toggle(BoxOf(list, GroupOf(list, a))!);
        Toggle(BoxOf(list, GroupOf(list, c))!);
        list.Grid.SelectedItem = list.Rows.Items.First(r => SamePath(r.Group.Path, a));
        Sta.Settle();
        Invoke(list.Remove);
        Assert.Equal(new[] { b, c }, list.Rows.Groups.Select(g => g.Path));
        Assert.False(GroupOf(list, b).IsTicked);
        Assert.True(GroupOf(list, c).IsTicked);
        Assert.Equal("1 selected", list.TickCountText);
    });
}
