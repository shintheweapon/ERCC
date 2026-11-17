using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ERConventionChecker.Core.Settings;
using Xunit;
using Xunit.Abstractions;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// The list clicked the way the user clicks it: with the real mouse (opt-in, as it moves the pointer) and through the
/// controls' automation peers (always). Tests that set the model directly can't find a click that never arrives.
/// </summary>
public sealed class RealInputTests(ITestOutputHelper output) : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    readonly Samples samples = new();
    readonly List<string> exceptions = new();

    public void Dispose() => samples.Dispose();

    async Task<MainWindow> Shown()
    {
        var outcomes = Samples.Outcomes();
        var window = new MainWindow(new FixedSource(outcomes), new AppSettings(), Path.Combine(samples.Folder, "settings.json"),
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

    internal static ToggleButton Header(MainWindow window, FileGroup group) =>
        RealMouse.Find<ToggleButton>(Container(window, window.Rows.View.Cast<RowView>().Single(e => e.IsHeader && e.Group == group)))!;

    static bool ShowsRowsOf(MainWindow window, FileGroup group) =>
        window.Rows.View.Cast<RowView>().Any(e => !e.IsHeader && e.Group == group);

    /// <summary>Clicks a file's header twice: the first click closes the file, the second opens it again.</summary>
    async Task HeaderClosesAndOpens(MainWindow window, FileGroup group, string step)
    {
        Assert.True(group.IsExpanded);
        await RealMouse.Click(Header(window, group));
        Report($"{step}, first click");
        Assert.False(group.IsExpanded, $"{step}: the first click didn't close {group.File}");
        Assert.False(ShowsRowsOf(window, group));
        await RealMouse.Click(Header(window, group));
        Report($"{step}, second click");
        Assert.True(group.IsExpanded, $"{step}: the second click didn't open {group.File}");
        Assert.True(ShowsRowsOf(window, group));
    }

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

    [Fact]
    public void AHeaderToggledThroughItsAutomationPeerClosesAndOpensItsFile() => Sta.Run(async () =>
    {
        var window = await Shown();
        var group = window.Rows.Groups[0];
        foreach (bool open in new[] { false, true })
        {
            ((IToggleProvider)new ToggleButtonAutomationPeer(Header(window, group))).Toggle();
            Sta.Settle();
            Assert.Equal(open, group.IsExpanded);
            Assert.Equal(open, ShowsRowsOf(window, group));
        }
        window.Close();
    });
}
