using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// A file's header (review round 3): a click highlights it, as a click on a check row does, so Remove highlighted files
/// works from it, and a double-click opens or closes the file; on both tabs. A highlighted header looks like a highlighted
/// check row in the same window. On the Normal maps tab a highlighted header is what Pick source image... and the lit
/// preview follow. Through the header button's peer and its double-click event (the real mouse is in
/// RemoveRealInputTests); the expected values are the grid's selection, the file's open state and a check row's look. The
/// windows are shown, so this class runs only when the user says so.
/// </summary>
public sealed class HeaderHighlightWindowTests : IDisposable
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
        string path = Path.GetFullPath(Path.Combine(samples.Folder, name));
        System.IO.File.WriteAllBytes(path, Array.Empty<byte>());
        return path;
    }

    MainWindow Window(IReadOnlyList<ResultsJson.FileOutcome> flver, IReadOnlyList<ResultsJson.FileOutcome>? maps = null,
        string theme = AppSettings.LightTheme, IMapPreviewSource? previews = null)
    {
        var window = new MainWindow(new FixedSource(flver), new AppSettings { Theme = theme }, Path.Combine(samples.Folder, "settings.json"),
            English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40,
            MapSource = new FixedSource(maps ?? Array.Empty<ResultsJson.FileOutcome>()),
            MapPreviews = previews!,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        return window;
    }

    /// <summary>A window with three files on the FLVER tab and three maps on the Normal maps tab, showing the tab asked for.</summary>
    async Task<(MainWindow Window, ResultList List)> Listed(int tab, string theme = AppSettings.LightTheme, IMapPreviewSource? previews = null)
    {
        var outcomes = Samples.Outcomes();
        var mapNames = new[] { "a_n.dds", "b_n.dds", "c_n.dds" };
        var window = Window(outcomes, mapNames.Select(n => MapWindowTests.MapOutcome(n)).ToList(), theme, previews);
        await window.CheckAsync(samples.Files(outcomes).Concat(mapNames.Select(File)));
        window.ShowTab(tab);
        Sta.Settle();
        return (window, tab == 0 ? window.FlverList : window.MapList);
    }

    static DataGridRow RowOf(ResultList list, RowView entry)
    {
        list.Grid.ScrollIntoView(entry);
        Sta.Settle();
        list.Grid.UpdateLayout();
        return (DataGridRow)list.Grid.ItemContainerGenerator.ContainerFromItem(entry);
    }

    static RowView HeaderOf(ResultList list, FileGroup group) => list.Rows.Entries.First(e => e.IsHeader && e.Group == group);

    /// <summary>The header's button: the part of the header that isn't the map's tick box.</summary>
    static Button ButtonOf(ResultList list, FileGroup group) => RealMouse.Find<Button>(RowOf(list, HeaderOf(list, group)))!;

    /// <summary>A click on a header as the keyboard or a screen reader gives it: the button's peer Invoke.</summary>
    static void Click(ResultList list, FileGroup group)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(ButtonOf(list, group)).GetPattern(PatternInterface.Invoke)!).Invoke();
        // Invoke queues the click on the dispatcher.
        Sta.Settle();
    }

    /// <summary>
    /// The double-click event a header's button gets, as WPF raises it on the second press of a double-click (Control's
    /// class handler on MouseLeftButtonDown, when ClickCount is 2). The whole sequence of the real mouse is in
    /// RemoveRealInputTests.
    /// </summary>
    static void DoubleClick(ResultList list, FileGroup group)
    {
        ButtonOf(list, group).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
        Sta.Settle();
    }

    static void Invoke(Button button)
    {
        Assert.True(button.IsEnabled, $"{button.Content} is off");
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.Settle();
    }

    static object[] Highlighted(ResultList list) => list.Grid.SelectedItems.Cast<object>().ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AClickOnAHeaderHighlightsOnlyItAndLeavesTheFileAsItWas(int tab) => Sta.Run(async () =>
    {
        var (window, list) = await Listed(tab);
        var (a, b) = (list.Rows.Groups[0], list.Rows.Groups[1]);
        // A check row highlighted first: the click replaces it.
        list.Grid.SelectedItem = a.Rows[0];
        Sta.Settle();
        Click(list, b);
        Assert.Equal(new object[] { HeaderOf(list, b) }, Highlighted(list));
        Assert.True(b.IsExpanded, "a click on the header closed the file");
        // A closed file stays closed.
        a.IsExpanded = false;
        Sta.Settle();
        Click(list, a);
        Assert.Equal(new object[] { HeaderOf(list, a) }, Highlighted(list));
        Assert.False(a.IsExpanded, "a click on the header opened the file");
        window.Close();
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RemoveHighlightedFilesTakesOffTheFileOfAHighlightedHeader(int tab) => Sta.Run(async () =>
    {
        var (window, list) = await Listed(tab);
        var listed = tab == 0 ? window.ListedFiles : window.ListedMaps;
        int before = listed.Count;
        var b = list.Rows.Groups[1];
        Assert.False(list.Remove.IsEnabled);
        Click(list, b);
        Invoke(list.Remove);
        listed = tab == 0 ? window.ListedFiles : window.ListedMaps;
        Assert.Equal(before - 1, listed.Count);
        Assert.DoesNotContain(b.Path, listed, StringComparer.OrdinalIgnoreCase);
        window.Close();
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ADoubleClickOnAHeaderClosesAndOpensTheFile(int tab) => Sta.Run(async () =>
    {
        var (window, list) = await Listed(tab);
        var group = list.Rows.Groups[0];
        foreach (bool open in new[] { false, true })
        {
            DoubleClick(list, group);
            Assert.Equal(open, group.IsExpanded);
            Assert.Equal(open, list.Rows.View.Cast<RowView>().Any(e => !e.IsHeader && e.Group == group));
        }
        window.Close();
    });

    /// <summary>
    /// A header as drawn: its frame's fill, the colours of its arrow and its file name, its count tags' fills, and its bar
    /// (a rectangle named <c>SelectionBar</c>; its width while shown, else 0).
    /// </summary>
    static (Color Fill, Color Arrow, Color Name, string Tags, double Bar, Color BarColour) HeaderLook(DataGridRow row, FileGroup group)
    {
        static Color Colour(Brush? brush) => (brush as SolidColorBrush)?.Color ?? Colors.Transparent;
        var texts = RealMouse.FindAll<TextBlock>(row).ToList();
        var arrow = texts.First(t => t.Text is "" or "");
        var name = texts.First(t => t.Text == group.Label);
        var tags = string.Join(" ", RealMouse.FindAll<Border>(row).Where(b => b.CornerRadius.TopLeft == 9 && b.Visibility == Visibility.Visible)
            .Select(b => Colour(b.Background).ToString()));
        var bar = RealMouse.FindAll<System.Windows.Shapes.Rectangle>(row).FirstOrDefault(r => r.Name == "SelectionBar");
        // Visibility, which the template's trigger sets at once, not IsVisible, which was seen to lag behind it.
        bool shown = bar is { Visibility: Visibility.Visible };
        return (Colour(RealMouse.Find<Border>(row)!.Background), Colour(arrow.Foreground), Colour(name.Foreground), tags,
            shown ? bar!.ActualWidth : 0, shown ? Colour(bar!.Fill) : Colors.Transparent);
    }

    /// <summary>
    /// A highlighted header takes the look a highlighted check row has in the same window: its fill and its text colour
    /// (the arrow's and the file name's), and in dark the accent bar; its count tags keep their colours. Highlighted no
    /// longer, it looks as before. On both tabs, in light, in dark after a switch, and in light again.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AHighlightedHeaderLooksLikeAHighlightedRow(int tab) => Sta.Run(async () =>
    {
        var (window, list) = await Listed(tab);
        var group = list.Rows.Groups[0];
        foreach (string theme in new[] { "light", "dark", "light" })
        {
            window.ApplySettings(new AppSettings { Theme = theme });
            Sta.Settle();
            bool dark = theme == "dark";
            Assert.Equal(dark, window.IsDarkTheme);
            var check = group.Rows.First(r => r.Row.Result != null);
            list.Grid.SelectedItem = check;
            Sta.Settle();
            var row = RealInputTests.LookOf(RowOf(list, check));
            Assert.True(row.Fill != Colors.Transparent, $"{theme}: the highlighted check row draws no fill");
            Assert.True(dark == row.Bar > 0, $"{theme}: the highlighted check row's bar is {row.Bar} wide");
            var plain = HeaderLook(RowOf(list, HeaderOf(list, group)), group);

            Click(list, group);
            Assert.Equal(new object[] { HeaderOf(list, group) }, Highlighted(list));
            var look = HeaderLook(RowOf(list, HeaderOf(list, group)), group);
            Assert.True(look.Fill == row.Fill, $"{theme}: the highlighted header's fill is {look.Fill}, a highlighted row's {row.Fill}");
            Assert.Equal((row.Text, row.Text), (look.Arrow, look.Name));
            Assert.Equal(plain.Tags, look.Tags);
            Assert.Equal((row.Bar, row.BarColour), (look.Bar, look.BarColour));

            list.Grid.SelectedItem = check;
            Sta.Settle();
            Assert.Equal(plain, HeaderLook(RowOf(list, HeaderOf(list, group)), group));
        }
        window.Close();
    });

    /// <summary>
    /// On the Normal maps tab a highlighted header names its map, as its rows do: a DDS's header turns on Pick source
    /// image..., and the lit preview moves to that map.
    /// </summary>
    [Fact]
    public void AHighlightedMapHeaderTurnsOnPickSourceAndMovesTheLitPreview() => Sta.Run(async () =>
    {
        var (window, list) = await Listed(1, previews: new FakePreviews());
        var (a, b) = (list.Rows.Groups[0], list.Rows.Groups[1]);
        list.Grid.SelectedItem = a.Rows[0];
        Sta.Settle();
        Invoke(window.PreviewButton);
        if (window.LastPreview is { } read)
            await read;
        Sta.Settle();
        Assert.Equal(a.File, window.PreviewWindow!.LabelShown);
        list.Grid.SelectedItem = null;
        Sta.Settle();
        Assert.False(window.PickSourceButton.IsEnabled);

        Click(list, b);
        Assert.True(window.PickSourceButton.IsEnabled, "a highlighted DDS header didn't turn on Pick source image...");
        if (window.LastPreview is { } next)
            await next;
        Sta.Settle();
        Assert.Equal(b.File, window.PreviewWindow!.LabelShown);
        window.PreviewWindow.Close();
        window.Close();
    });
}
