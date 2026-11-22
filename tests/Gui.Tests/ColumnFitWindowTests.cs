using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using ERConventionChecker.Core.Settings;
using Xunit;

namespace ERConventionChecker.Gui.Tests;

/// <summary>
/// Columns that fit their text (review round 3): Mesh index, Check and Detail are as wide as their longest text, so no
/// cell's text is cut, and the list scrolls sideways when the columns are wider than it; with short texts it doesn't, and
/// Detail fills the width. The widths stay while scrolling down and while a filter hides rows, and follow a language
/// switch. The oracle is WPF's own measure of each drawn cell's text block, with no width limit. The windows are shown,
/// so this class runs only when the user says so.
/// </summary>
public sealed class ColumnFitWindowTests : IDisposable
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

    /// <summary>A material name and a read error far longer than the columns' first widths.</summary>
    const string LongMaterial = "sample_body_a_very_long_material_name_with_many_parts_0";
    static readonly string LongError = "Assertion failed: " + string.Join(", ", Enumerable.Range(0, 12).Select(i => $"field {i} is out of range"));

    /// <summary>
    /// The sample files, with a long material name on the first file's mesh 0, and a file whose read error (shown in
    /// Detail) is long.
    /// </summary>
    static IReadOnlyList<ResultsJson.FileOutcome> LongTexts(int copies = 1)
    {
        var outcomes = copies == 1 ? Samples.Outcomes() : Samples.ManyOutcomes(copies);
        return outcomes.Select((o, i) => i == 0
                ? o with { Results = o.Results.Select(r => r.Mesh == 0 ? r with { Material = LongMaterial } : r).ToList() }
                : o)
            .Append(new ResultsJson.FileOutcome("sample_long_error.flver", null, Array.Empty<CheckResult>(), LongError))
            .ToList();
    }

    MainWindow Window(IReadOnlyList<ResultsJson.FileOutcome> flver, IReadOnlyList<ResultsJson.FileOutcome>? maps = null, Func<string?>? pick = null)
    {
        var window = new MainWindow(new FixedSource(flver), new AppSettings { Theme = AppSettings.LightTheme },
            Path.Combine(samples.Folder, "settings.json"), English, () => new SystemLook(false, false))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40, Width = 1200, Height = 680,
            MapSource = new FixedSource(maps ?? Array.Empty<ResultsJson.FileOutcome>()),
            PickSourceFile = pick!,
        };
        window.ShowMessage = messages.Add;
        window.CrashLog = crashes;
        window.Show();
        return window;
    }

    static ScrollViewer Scroller(ResultList list) => RealMouse.Find<ScrollViewer>(list.Grid)!;

    /// <summary>The text columns shown: Mesh index (FLVER tab), Check and Detail.</summary>
    static IEnumerable<DataGridColumn> TextColumns(ResultList list) =>
        new[] { 1, 2, 5 }.Select(i => list.Grid.Columns[i]).Where(c => c.Visibility == Visibility.Visible);

    static double[] Widths(ResultList list) => list.Grid.Columns.Select(c => c.ActualWidth).ToArray();

    /// <summary>
    /// Every drawn row's text cells show their whole text: the cell's text block, measured with no width limit, needs no
    /// more than the cell's width. Returns how many cells were looked at.
    /// </summary>
    static int AssertWholeTextShown(ResultList list, string when)
    {
        list.Grid.UpdateLayout();
        int seen = 0;
        foreach (var row in RealMouse.FindAll<DataGridRow>(list.Grid).Where(r => r.IsVisible && r.Item is RowView { IsHeader: false, IsSourceLine: false }))
            foreach (var column in TextColumns(list))
            {
                if (column.GetCellContent(row) is not TextBlock text || text.Text.Length == 0)
                    continue;
                var cell = (DataGridCell)text.Parent;
                text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double needs = text.DesiredSize.Width;
                text.InvalidateMeasure();
                Assert.True(needs <= cell.ActualWidth + 0.5,
                    $"{when}: \"{text.Text}\" needs {needs:F1} and its cell ({column.Header}) is {cell.ActualWidth:F1} wide");
                seen++;
            }
        list.Grid.UpdateLayout();
        return seen;
    }

    [Fact]
    public void EveryCellShowsItsWholeTextAndTheWidthsStayWhileScrollingAndFiltering() => Sta.Run(async () =>
    {
        var outcomes = LongTexts(copies: 6);
        var window = Window(outcomes);
        await window.CheckAsync(samples.Files(outcomes));
        Sta.Settle();
        var list = window.FlverList;
        var scroller = Scroller(list);
        Assert.True(AssertWholeTextShown(list, "at the top") > 0, "no text cell drawn");
        var widths = Widths(list);
        Assert.True(scroller.ScrollableHeight > 0, "the list doesn't scroll down");
        int pages = 0;
        while (scroller.VerticalOffset < scroller.ScrollableHeight && pages++ < 40)
        {
            scroller.PageDown();
            Sta.Settle();
            AssertWholeTextShown(list, $"page {pages}");
            Assert.Equal(widths, Widths(list));
        }
        // The long error's file shows at the end.
        Assert.Contains(RealMouse.FindAll<DataGridRow>(list.Grid), r => r.IsVisible && r.Item is RowView { Group.File: "sample_long_error.flver", IsHeader: false });
        scroller.ScrollToTop();
        Sta.Settle();

        // A filter that hides the long texts' rows leaves the widths as they were.
        list.Rows.Filter.SetVerdicts(new[] { Verdict.Pass });
        Sta.Settle();
        list.Grid.UpdateLayout();
        Assert.Equal(widths, Widths(list));
        list.Rows.Filter.Clear();
        Sta.Settle();
        window.Close();
    });

    [Fact]
    public void ALongDetailMakesTheListScrollSidewaysAndShortTextsDont() => Sta.Run(async () =>
    {
        // Long texts: the columns are wider than the list, which scrolls sideways.
        var outcomes = LongTexts();
        var window = Window(outcomes);
        await window.CheckAsync(samples.Files(outcomes));
        Sta.Settle();
        var list = window.FlverList;
        list.Grid.UpdateLayout();
        var scroller = Scroller(list);
        Assert.True(scroller.ComputedHorizontalScrollBarVisibility == Visibility.Visible,
            $"no sideways scroll bar: the columns are {list.Grid.Columns.Sum(c => c.ActualWidth):F0} wide, the list {scroller.ViewportWidth:F0}");
        Assert.True(scroller.ScrollableWidth > 0);
        window.Close();

        // Short texts (the sample files' Info rows): no scroll bar, and Detail fills the width.
        var short_ = Samples.Outcomes().Take(2).Select(o => o with { Results = o.Results.Where(r => r.Verdict == Verdict.Info).ToList() }).ToList();
        window = Window(short_);
        await window.CheckAsync(samples.Files(short_));
        Sta.Settle();
        list = window.FlverList;
        list.Grid.UpdateLayout();
        scroller = Scroller(list);
        AssertWholeTextShown(list, "short texts");
        Assert.True(scroller.ComputedHorizontalScrollBarVisibility != Visibility.Visible, "a sideways scroll bar with short texts");
        double columns = list.Grid.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(c => c.ActualWidth);
        Assert.True(Math.Abs(columns - scroller.ViewportWidth) < 1.5, $"the columns are {columns:F1} wide, the list {scroller.ViewportWidth:F1}");
        window.Close();
    });

    /// <summary>A source image's rows, whose Check text is indented under the Source line, show their whole text too.</summary>
    [Fact]
    public void ASourceImagesIndentedCheckTextShowsWhole() => Sta.Run(async () =>
    {
        string dds = File("x_n.dds"), image = File("s.png");
        var maps = new[] { MapWindowTests.MapOutcome("x_n.dds"), MapWindowTests.MapOutcome("s.png", Verdict.Pass) };
        var window = Window(Array.Empty<ResultsJson.FileOutcome>(), maps, pick: () => image);
        await window.CheckAsync(new[] { dds });
        window.ShowTab(1);
        Sta.Settle();
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items[0];
        Sta.Settle();
        await window.PickSourceAsync();
        Sta.Settle();
        var list = window.MapList;
        Assert.Contains(list.Rows.Entries, e => e.IsSourceRow);
        AssertWholeTextShown(list, "with a source");
        window.Close();
    });

    [Fact]
    public void AfterALanguageSwitchTheColumnsFitTheNewText() => Sta.Run(async () =>
    {
        string dds = File("x_n.dds"), image = File("s.png");
        var maps = new[] { MapWindowTests.MapOutcome("x_n.dds"), MapWindowTests.MapOutcome("s.png", Verdict.Pass) };
        var outcomes = LongTexts();
        var window = Window(outcomes, maps, pick: () => image);
        await window.CheckAsync(samples.Files(outcomes).Append(dds));
        window.ShowTab(1);
        Sta.Settle();
        window.MapList.Grid.SelectedItem = window.MapList.Rows.Items[0];
        Sta.Settle();
        await window.PickSourceAsync();
        foreach (var language in new[] { "zh-CN", "en" })
        {
            window.ApplySettings(new AppSettings { Theme = AppSettings.LightTheme, Language = language });
            Sta.Settle();
            foreach (var (tab, list) in new[] { (0, window.FlverList), (1, window.MapList) })
            {
                window.ShowTab(tab);
                Sta.Settle();
                AssertWholeTextShown(list, $"{language}, tab {tab}");
            }
        }
        window.Close();
    });
}
