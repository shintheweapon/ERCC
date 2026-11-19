using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Settings;
using Xunit;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui.Tests;

public sealed class WindowTests : IDisposable
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");
    static readonly SystemLook LightWindows = new(Dark: false, HighContrast: false);
    readonly Samples samples = new();

    public void Dispose() => samples.Dispose();

    MainWindow Window(IResultSource source, AppSettings? settings = null, SystemLook? look = null) =>
        new(source, settings ?? new AppSettings(), Path.Combine(samples.Folder, "settings.json"), English, () => look ?? LightWindows);

    async Task<MainWindow> Filled()
    {
        var outcomes = Samples.Outcomes();
        var window = Window(new FixedSource(outcomes));
        await window.CheckAsync(samples.Files(outcomes));
        return window;
    }

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void TheListShowsEveryResultAndInfoRowsCantBeTicked() => Sta.Run(async () =>
    {
        var window = await Filled();
        var rows = window.Rows.Items;
        Assert.Equal(Samples.Outcomes().Sum(o => Math.Max(1, o.Results.Count)), rows.Count);
        Assert.Same(window.Rows.View, window.Grid.ItemsSource);
        foreach (var row in rows)
        {
            bool info = row.Row.Result is null || row.Row.Result.Verdict == Verdict.Info;
            Assert.Equal(!info, row.CanTick);
            row.IsTicked = true;
            Assert.Equal(!info, row.IsTicked);
        }
    });

    [Fact]
    public void EachSelectButtonReplacesTheTicksWithItsRows() => Sta.Run(async () =>
    {
        var window = await Filled();
        var rows = window.Rows.Items;
        Assert.Equal(Selection.Rules.Select(r => r.Id), window.SelectButtons.Select(b => b.Rule.Id));
        foreach (var (rule, button) in window.SelectButtons)
        {
            Click(window.SelectButtons[0].Button);
            Click(button);
            foreach (var row in rows)
                Assert.Equal(row.Row.Result is { } r && r.Verdict != Verdict.Info && rule.Ticks(r), row.IsTicked);
        }
    });

    [Fact]
    public void TheSelectButtonsShowTheirLabels() => Sta.Run(async () =>
    {
        var window = await Filled();
        foreach (var language in new[] { "en", "zh-CN" })
        {
            window.ApplySettings(new AppSettings { Language = language });
            foreach (var (rule, button) in window.SelectButtons)
                Assert.Equal(Strings.Get($"gui.select.{rule.Id}", window.Culture), button.Content);
        }
    });

    [Fact]
    public void RowsComeFileByFileMeshByMeshInTheTableOrder() => Sta.Run(async () =>
    {
        var window = await Filled();
        // Files in the order they are found (sorted by name, case ignored), as FileDiscovery gives them.
        var expected = Samples.Outcomes().OrderBy(o => o.File, StringComparer.OrdinalIgnoreCase).SelectMany(o => o.ReadError != null
            ? new[] { (o.File, -1, "") }
            : o.Results.OrderBy(r => r.Mesh).ThenBy(r => CheckRegistry.All.ToList().FindIndex(c => c.Id == r.CheckId))
                .Select(r => (o.File, r.Mesh, r.CheckId)));
        var shown = window.Rows.Items.Select(r => (r.File, r.Row.Result?.Mesh ?? -1, r.Row.Result?.CheckId ?? ""));
        Assert.Equal(expected, shown);
        Assert.Equal(new[] { "tangent", "w_rule", "winding", "culling", "use_bone_weights", "normal_w" },
            window.Rows.Items.Take(6).Select(r => r.Row.Result!.CheckId));
    });

    [Fact]
    public void AFileThatCantBeReadSaysWhyInTheWindowsLanguageWithTheReadersMessageOnHover() => Sta.Run(async () =>
    {
        var window = await Filled();
        var broken = window.Rows.Items.Single(r => r.Row.ReadError != null);
        Assert.Equal("could not be read: not a FLVER2 file", broken.Detail);
        Assert.Equal("Assertion failed: FLVER", broken.DetailTip);
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal("无法读取：不是 FLVER2 文件", broken.Detail);
        Assert.Equal("Assertion failed: FLVER", broken.DetailTip);
        var passing = window.Rows.Items.First(r => r.Row.Result != null);
        Assert.Equal(passing.Detail, passing.DetailTip);
    });

    [Fact]
    public void TheMeshIndexCellShowsTheIndexAndTheMaterial() => Sta.Run(async () =>
    {
        var window = await Filled();
        Assert.Equal("0 · sample_body_material_0", window.Rows.Items[0].Mesh);
        Assert.Equal("", window.Rows.Items.Single(r => r.Row.ReadError != null).Mesh);
        window.Left = -4000;
        window.Top = -4000;
        window.ShowInTaskbar = false;
        window.Show();
        Sta.Settle();
        var row = FindAll<DataGridRow>(window.Grid).First(r => r.DataContext == window.Rows.Items[0]);
        var cell = (TextBlock)window.Grid.Columns[1].GetCellContent(row);
        Assert.Equal("0 · sample_body_material_0", cell.Text);
        Assert.Equal(cell.Text, cell.ToolTip);
        window.Close();
    });

    [Fact]
    public void CheckAgainIsOffUntilFilesAreListedAndWhileACheckRuns() => Sta.Run(async () =>
    {
        var waiting = new WaitingSource();
        var window = Window(waiting);
        Assert.False(window.CheckAgain.IsEnabled);
        var run = window.CheckAsync(samples.Files(Samples.Outcomes()));
        await waiting.Started.Task;
        Assert.False(window.CheckAgain.IsEnabled);
        window.CancelCheck();
        await run;
        Assert.False(window.CheckAgain.IsEnabled);

        var filled = await Filled();
        Assert.True(filled.CheckAgain.IsEnabled);
    });

    [Fact]
    public void CheckAgainChecksEveryListedFileAgain() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var source = new FixedSource(outcomes);
        var window = Window(source);
        await window.CheckAsync(samples.Files(outcomes));
        Click(window.SelectButtons.First(b => b.Rule.Id == "all").Button);
        await window.RecheckAsync();
        Assert.Equal(2, source.Runs.Count);
        Assert.Equal(source.Runs[0].OrderBy(p => p), source.Runs[1].OrderBy(p => p));
        Assert.Equal(0, window.Rows.TickedCount);
        Assert.Equal("3 files: 4 pass, 1 need user review, 3 fail, 1 inconclusive, 1 not read", window.StatusText);
    });

    [Fact]
    public void CheckAgainTakesFilesThatNoLongerExistOffTheList() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes();
        var source = new FixedSource(outcomes);
        var window = Window(source);
        var files = samples.Files(outcomes);
        await window.CheckAsync(files);
        File.Delete(files[1]);
        await window.RecheckAsync();
        Assert.Equal(2, window.ListedFiles.Count);
        Assert.DoesNotContain(window.Rows.Items, r => r.File == outcomes[1].File);
        Assert.DoesNotContain(files[1], source.Runs[1]);
        Assert.Equal("2 files: 2 pass, 1 need user review, 2 fail, 1 inconclusive, 1 not read; 1 no longer found and removed from the list",
            window.StatusText);
    });

    [Fact]
    public void RowsAreGroupedOneGroupPerFileWithItsCounts() => Sta.Run(async () =>
    {
        var window = await Filled();
        Assert.Equal(new[] { "sample_body.flver", "sample_broken.flver", "sample_cape.flver" }, window.Rows.Groups.Select(g => g.File));
        // Each file's header comes first, then its rows.
        var entries = window.Rows.View.Cast<RowView>().ToList();
        Assert.Equal(window.Rows.Groups.Count + window.Rows.Items.Count, entries.Count);
        foreach (var group in window.Rows.Groups)
        {
            int at = entries.FindIndex(e => e.IsHeader && e.Group == group);
            var members = entries.Skip(at + 1).TakeWhile(e => !e.IsHeader).ToList();
            Assert.All(members, r => Assert.Same(group, r.Group));
            foreach (var verdict in Enum.GetValues<Verdict>())
                Assert.Equal(members.Count(r => r.Row.Result?.Verdict == verdict), group.Count(verdict));
        }
        Assert.All(entries.Where(e => e.IsHeader), e => Assert.False(e.CanTick));
        var body = window.Rows.Groups[0];
        Assert.Equal("2 Fail", body.FailText);
        Assert.Equal("1 Need User Review", body.ReviewText);
        Assert.Equal("", window.Rows.Groups[1].PassText);
    });

    [Fact]
    public void ExpandAllAndCollapseAllSetEveryGroup() => Sta.Run(async () =>
    {
        var window = await Filled();
        Assert.All(window.Rows.Groups, g => Assert.True(g.IsExpanded));
        Click(window.CollapseAll);
        Assert.All(window.Rows.Groups, g => Assert.False(g.IsExpanded));
        Assert.All(window.Rows.View.Cast<RowView>(), e => Assert.True(e.IsHeader));
        Click(window.ExpandAll);
        Assert.All(window.Rows.Groups, g => Assert.True(g.IsExpanded));
        Assert.Equal(window.Rows.Groups.Count + window.Rows.Items.Count, window.Rows.View.Cast<RowView>().Count());
        window.Rows.Groups[0].IsExpanded = false;
        Assert.DoesNotContain(window.Rows.View.Cast<RowView>(), e => !e.IsHeader && e.Group == window.Rows.Groups[0]);
    });

    [Fact]
    public void NeighbouringGroupsAreShadedByTurns() => Sta.Run(async () =>
    {
        var window = await Filled();
        Assert.Equal(new[] { 0, 1, 0 }, window.Rows.Groups.Select(g => g.Shade));
        Assert.NotEqual(Theme.ColourOf("Group.Shade.Even", false), Theme.ColourOf("Group.Shade.Odd", false));
        window.Left = -4000;
        window.Top = -4000;
        window.ShowInTaskbar = false;
        window.Show();
        Sta.Settle();
        var odd = FindAll<DataGridRow>(window.Grid).First(r => r.DataContext is RowView { IsHeader: false } v && v.Group.Shade == 1);
        Assert.Equal(((SolidColorBrush)window.Resources["Group.Shade.Odd"]).Color, ((SolidColorBrush)odd.Background).Color);
        window.Close();
    });

    static IEnumerable<T> FindLogical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T found)
                yield return found;
            foreach (var deeper in FindLogical<T>(child))
                yield return deeper;
        }
    }

    static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
                yield return found;
            foreach (var deeper in FindAll<T>(child))
                yield return deeper;
        }
    }

    [Fact]
    public void AResultFilterHidesOtherRowsAndFilesWithoutAMatch() => Sta.Run(async () =>
    {
        var window = await Filled();
        window.Rows.Filter.SetVerdicts(new[] { Verdict.Fail });
        var shown = window.Rows.View.Cast<RowView>().ToList();
        Assert.All(shown.Where(e => !e.IsHeader), e => Assert.Equal(Verdict.Fail, e.Row.Result!.Verdict));
        Assert.Equal(3, shown.Count(e => !e.IsHeader));
        // The unreadable file has no result, so its header goes too; the two files left are shaded by turns.
        Assert.Equal(new[] { "sample_body.flver", "sample_cape.flver" }, shown.Where(e => e.IsHeader).Select(e => e.Group.File));
        Assert.Equal(new[] { 0, 1 }, window.Rows.Groups.Where(g => g.HasMatch).Select(g => g.Shade));
        Assert.True(window.FilterHeaders[2].ShowsActive);
        Assert.False(window.FilterHeaders[1].ShowsActive);
        Assert.True(window.ClearFiltersShown);
        Assert.Equal("3 of 13 rows shown", window.FilterInfoText);
    });

    [Fact]
    public void AFileWithNoMeshesShowsANoteThatFiltersTreatLikeAnUnreadableFile() => Sta.Run(async () =>
    {
        var outcomes = Samples.Outcomes()
            .Append(new Core.Output.ResultsJson.FileOutcome("sample_empty.flver", 0x2001A, Array.Empty<CheckResult>(), null))
            .ToList();
        var window = Window(new FixedSource(outcomes));
        await window.CheckAsync(samples.Files(outcomes));
        RowView[] Shown() => window.Rows.View.Cast<RowView>().Where(e => e.Group.File == "sample_empty.flver").ToArray();

        // With no filter on: the header and one note row, which can't be ticked.
        Assert.Equal(new[] { true, false }, Shown().Select(e => e.IsHeader));
        var note = Shown()[1];
        Assert.Equal("no meshes, nothing to check", note.Detail);
        Assert.Equal(note.Detail, note.DetailTip);
        Assert.False(note.CanTick);
        Click(window.SelectButtons.First(b => b.Rule.Id == "all").Button);
        Assert.False(note.IsTicked);

        // A Result filter hides the file, as it hides an unreadable one; a File search shows it again.
        window.Rows.Filter.SetVerdicts(new[] { Verdict.Fail });
        Assert.Empty(Shown());
        window.Rows.Filter.Clear();
        window.Rows.Filter.SetText(TextColumn.File, "empty");
        Assert.Equal(2, Shown().Length);

        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal("没有网格，无需检查", note.Detail);
    });

    [Fact]
    public void FiltersCombineAndMatchTextWithCaseIgnored() => Sta.Run(async () =>
    {
        var window = await Filled();
        var filter = window.Rows.Filter;
        filter.SetText(TextColumn.File, "CAPE");
        Assert.All(window.Rows.Items.Where(r => r.PassesFilter), r => Assert.Equal("sample_cape.flver", r.Group.File));
        filter.SetChecks(new[] { "tangent" });
        Assert.Equal("tangent", Assert.Single(window.Rows.Items, r => r.PassesFilter).Row.Result!.CheckId);
        filter.SetChecks(null);
        filter.SetText(TextColumn.Detail, "MEDIAN COSINE");
        Assert.Single(window.Rows.Items, r => r.PassesFilter);
        filter.SetText(TextColumn.File, "");
        filter.SetConfidences(new[] { RowFilter.NoConfidence });
        Assert.DoesNotContain(window.Rows.Items, r => r.PassesFilter);
        filter.SetText(TextColumn.Detail, "");
        Assert.All(window.Rows.Items.Where(r => r.PassesFilter), r => Assert.Null(r.Row.Result!.Confidence));
        filter.Clear();
        Assert.All(window.Rows.Items, r => Assert.True(r.PassesFilter));
        Assert.False(window.ClearFiltersShown);
    });

    [Fact]
    public void TextFiltersMatchTheShownLanguage() => Sta.Run(async () =>
    {
        var window = await Filled();
        window.Rows.Filter.SetText(TextColumn.Detail, "角点");
        Assert.DoesNotContain(window.Rows.Items, r => r.PassesFilter);
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Contains(window.Rows.Items, r => r.PassesFilter);
        Assert.All(window.Rows.Items.Where(r => r.PassesFilter), r => Assert.Contains("角点", r.Detail));
    });

    [Fact]
    public void SelectButtonsTickOnlyTheRowsShownAndTheCountSaysWhatIsHidden() => Sta.Run(async () =>
    {
        var window = await Filled();
        Click(window.SelectButtons.First(b => b.Rule.Id == "all").Button);
        int all = window.Rows.TickedCount;
        window.Rows.Filter.SetText(TextColumn.File, "cape");
        Click(window.SelectButtons.First(b => b.Rule.Id == "clear").Button);
        // Only the cape file's rows were cleared; the body file's ticks are kept, hidden.
        Assert.All(window.Rows.Items.Where(r => r.Group.File == "sample_cape.flver"), r => Assert.False(r.IsTicked));
        int hidden = window.Rows.Items.Count(r => r.IsTicked);
        Assert.True(hidden > 0 && hidden < all);
        Assert.Equal($"{hidden} selected, {hidden} of them hidden by filters", window.TickCountText);
    });

    [Fact]
    public void TheFilterDropDownsListTheValuesPresentAndApplyTheTicks() => Sta.Run(async () =>
    {
        var window = await Filled();
        var result = window.FilterHeaders[2];
        result.Open();
        var boxes = FindLogical<CheckBox>(result.DropDown.Child).ToList();
        // Select all, then Pass, Need User Review, Fail, Inconclusive, Info (the verdicts present, in order).
        Assert.Equal(new[] { "Select all", "Pass", "Need User Review", "Fail", "Inconclusive", "Info" }, boxes.Select(b => (string)b.Content));
        boxes.Single(b => (string)b.Content == "Pass").IsChecked = false;
        var ok = FindLogical<Button>(result.DropDown.Child).First();
        Click(ok);
        Assert.False(result.DropDown.IsOpen);
        Assert.DoesNotContain(Verdict.Pass, window.Rows.Filter.Verdicts!);
        Assert.Equal(4, window.Rows.Filter.Verdicts!.Count);
    });

    /// <summary>
    /// Ticks the tick filter's values with the given labels and applies them with OK, through the controls' automation
    /// peers (Toggle on the tick boxes; Invoke on OK, which queues the click, so the dispatcher runs after it).
    /// </summary>
    static void ChooseTicks(MainWindow window, params string[] labels)
    {
        var header = window.TickFilterHeader;
        header.Open();
        var boxes = FindLogical<CheckBox>(header.DropDown.Child).Skip(1).ToList();
        foreach (var box in boxes.Where(b => (b.IsChecked == true) != labels.Contains((string)b.Content)))
            ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(box)).Toggle();
        var ok = FindLogical<Button>(header.DropDown.Child).First();
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(ok)).Invoke();
        Sta.Settle();
    }

    static List<RowView> ShownRows(MainWindow window) => window.Rows.View.Cast<RowView>().Where(e => !e.IsHeader).ToList();

    [Fact]
    public void TheTickFilterShowsSelectedNotSelectedOrCantBeSelectedRows() => Sta.Run(async () =>
    {
        var outcomes = Samples.WithAFileWithNoMeshes();
        var window = Window(new FixedSource(outcomes));
        await window.CheckAsync(samples.Files(outcomes));
        var header = window.TickFilterHeader;
        var items = window.Rows.Items;
        string[] Labels()
        {
            header.Open();
            var labels = FindLogical<CheckBox>(header.DropDown.Child).Select(b => (string)b.Content).ToArray();
            header.DropDown.IsOpen = false;
            return labels;
        }

        // Only the states present are listed: nothing is ticked yet.
        Assert.Equal(new[] { "Select all", "Not selected", "Can't be selected" }, Labels());
        var cape = items.First(r => r.CanTick && r.Group.File == "sample_cape.flver");
        cape.IsTicked = true;
        Assert.Equal(new[] { "Select all", "Selected", "Not selected", "Can't be selected" }, Labels());

        // Selected: the ticked row only, and only its file's header.
        ChooseTicks(window, "Selected");
        Assert.Equal(new[] { cape }, ShownRows(window));
        Assert.Equal(new[] { "sample_cape.flver" }, window.Rows.View.Cast<RowView>().Where(e => e.IsHeader).Select(e => e.Group.File));
        Assert.True(header.ShowsActive);
        Assert.True(window.ClearFiltersShown);
        Assert.Equal($"1 of {items.Count} rows shown", window.FilterInfoText);

        // Unticked, the row stays until the list refreshes; a select button doesn't refresh it, Collapse all does.
        cape.IsTicked = false;
        Assert.Equal(new[] { cape }, ShownRows(window));
        Click(window.SelectButtons.First(b => b.Rule.Id == "clear").Button);
        Assert.Equal(new[] { cape }, ShownRows(window));
        Click(window.CollapseAll);
        Click(window.ExpandAll);
        Assert.Empty(ShownRows(window));

        // Not selected: rows that can be ticked and aren't. Can't be selected: Info rows, the unreadable file and the
        // file with no meshes.
        ChooseTicks(window, "Not selected");
        Assert.Equal(items.Where(r => r.CanTick).ToList(), ShownRows(window));
        ChooseTicks(window, "Can't be selected");
        var cannot = items.Where(r => !r.CanTick).ToList();
        Assert.Equal(cannot, ShownRows(window));
        Assert.Contains(cannot, r => r.Row.ReadError != null);
        Assert.Contains(cannot, r => r.Row.Result is null && r.Row.ReadError is null);
        Assert.Contains(cannot, r => r.Row.Result?.Verdict == Verdict.Info);

        // A ticked row the filter hides is counted as hidden.
        cape.IsTicked = true;
        Assert.Equal("1 selected, 1 of them hidden by filters", window.TickCountText);

        window.Rows.Filter.Clear();
        Assert.False(header.ShowsActive);
        Assert.False(window.ClearFiltersShown);
        Assert.Equal(items.Count, ShownRows(window).Count);
    });

    [Fact]
    public void TheTickFilterSpeaksChineseAndALanguageSwitchRefilters() => Sta.Run(async () =>
    {
        var window = await Filled();
        var cape = window.Rows.Items.First(r => r.CanTick && r.Group.File == "sample_cape.flver");
        cape.IsTicked = true;
        ChooseTicks(window, "Selected");
        cape.IsTicked = false;
        Assert.Equal(new[] { cape }, ShownRows(window));
        // A language switch refreshes the list while a filter is on, so the unticked row goes.
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Empty(ShownRows(window));
        var header = window.TickFilterHeader;
        header.Open();
        Assert.Equal(new[] { "全选", "未选", "不可选" }, FindLogical<CheckBox>(header.DropDown.Child).Select(b => (string)b.Content));
    });

    [Fact]
    public void FixSelectedIsEnabledOnceARowIsTicked() => Sta.Run(async () =>
    {
        // Until 3d it was always disabled, with a "later build" tooltip; FixWindowTests covers the flow.
        var window = await Filled();
        Assert.False(window.Fix.IsEnabled);
        Click(window.SelectButtons.First(b => b.Rule.Id == "all").Button);
        Assert.True(window.Fix.IsEnabled);
        Assert.Null(window.Fix.ToolTip);
    });

    [Fact]
    public void TheStatusLineSumsUpTheRun() => Sta.Run(async () =>
    {
        var window = await Filled();
        Assert.Equal("3 files: 4 pass, 1 need user review, 3 fail, 1 inconclusive, 1 not read", window.StatusText);
    });

    [Fact]
    public void NeedUserReviewRowsCanBeTickedAndOnlySelectAllTakesThem() => Sta.Run(async () =>
    {
        var window = await Filled();
        var review = window.Rows.Items.Single(r => r.Verdict == "Review");
        Assert.True(review.CanTick);
        Assert.Equal("Need User Review", review.VerdictText);
        foreach (var (rule, button) in window.SelectButtons)
        {
            Click(button);
            Assert.Equal(rule.Id == "all", review.IsTicked);
        }
    });

    [Fact]
    public void ALanguageChangeSetsEveryTextAtOnce() => Sta.Run(async () =>
    {
        var window = await Filled();
        window.ApplySettings(new AppSettings { Language = "zh-CN" });
        Assert.Equal("zh-CN", window.Culture.Name);
        Assert.Equal("修复所选", window.Fix.Content);
        Assert.Equal("网格索引", ((FilterHeader)window.Grid.Columns[1].Header).Title);
        Assert.Equal("可信度", ((FilterHeader)window.Grid.Columns[4].Header).Title);
        Assert.Equal("全部展开", window.ExpandAll.Content);
        Assert.Equal("未通过 2 项", window.Rows.Groups[0].FailText);
        Assert.Equal("切线方向", window.Rows.Items[0].CheckText);
        Assert.StartsWith("3 个文件", window.StatusText);
        window.ApplySettings(new AppSettings { Language = "en" });
        Assert.Equal("Fix selected", window.Fix.Content);
        Assert.Equal("Tangent direction", window.Rows.Items[0].CheckText);
    });

    [Fact]
    public void TheProgressBarShowsHowManyFilesAreCheckedAndHidesAfterwards() => Sta.Run(async () =>
    {
        var waiting = new WaitingSource(reportDone: 1);
        var window = Window(waiting);
        Assert.Equal(Visibility.Collapsed, window.Progress.Visibility);
        var run = window.CheckAsync(samples.Files(Samples.Outcomes()));
        await waiting.Started.Task;
        Sta.Settle(System.Windows.Threading.DispatcherPriority.Background);
        Assert.Equal(Visibility.Visible, window.Progress.Visibility);
        Assert.False(window.Progress.IsIndeterminate);
        Assert.Equal(3, window.Progress.Maximum);
        Assert.Equal(1, window.Progress.Value);
        Assert.Equal("Checked 1 of 3 files", window.StatusText);
        window.CancelCheck();
        await run;
        Assert.Equal(Visibility.Collapsed, window.Progress.Visibility);

        var filled = await Filled();
        Assert.Equal(Visibility.Collapsed, filled.Progress.Visibility);
    });

    [Fact]
    public void TheProgressBarRunsWithoutAnEndWhileFilesAreFound() => Sta.Run(async () =>
    {
        var window = Window(new FixedSource(Samples.Outcomes()));
        var run = window.CheckAsync(samples.Files(Samples.Outcomes()));
        // CheckAsync returns at its first await, the search for files, with the bar running and no count yet.
        Assert.True(window.Progress.IsIndeterminate);
        Assert.Equal(Visibility.Visible, window.Progress.Visibility);
        Assert.Equal("Looking for .flver files", window.StatusText);
        await run;
        Assert.Equal(Visibility.Collapsed, window.Progress.Visibility);
    });

    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    public void EveryTextHasAString(string language) => Sta.Run(async () =>
    {
        // A missing key comes back as the key itself, so no text may start with "gui.".
        var window = await Filled();
        window.ApplySettings(new AppSettings { Language = language });
        var settings = new SettingsWindow(new AppSettings { Language = language }, window.Culture, English, () => LightWindows);
        var texts = AllTexts(window).Concat(AllTexts(settings))
            .Concat(window.Grid.Columns.Select(c => (c.Header as FilterHeader)?.Title ?? c.Header as string ?? "")).ToList();
        Assert.Contains(window.Fix.Content as string, texts);
        Assert.Contains(settings.Title, texts);
        Assert.All(texts, t => Assert.False(t.StartsWith("gui.", StringComparison.Ordinal), t));
        settings.Close();
    });

    [Fact]
    public void CancelStopsARunAndKeepsTheList() => Sta.Run(async () =>
    {
        var source = new WaitingSource(reportDone: 1);
        var window = Window(source);
        var run = window.CheckAsync(samples.Files(Samples.Outcomes()));
        await source.Started.Task;
        Assert.True(window.IsChecking);
        window.CancelCheck();
        await run;
        Assert.False(window.IsChecking);
        Assert.Empty(window.Rows.Items);
        Assert.Equal("Check cancelled; the list is unchanged.", window.StatusText);
    });

    [Fact]
    public void OtherFilesAreLeftOut() => Sta.Run(async () =>
    {
        var window = Window(new FixedSource(Samples.Outcomes()));
        string dds = Path.Combine(samples.Folder, "a_n.dds");
        File.WriteAllBytes(dds, Array.Empty<byte>());
        await window.CheckAsync(new[] { dds });
        Assert.Empty(window.Rows.Items);
        Assert.Equal(Strings.Get("cli.no_files", Strings.English), window.StatusText);
    });

    [Fact]
    public void TheNormalMapsTabShowsTheTexconvBandUntilAPathIsSet() => Sta.Run(() =>
    {
        var window = Window(new FixedSource(Samples.Outcomes()));
        Assert.True(window.TexconvBandShown);
        string texconv = Path.Combine(samples.Folder, "texconv.exe");
        File.WriteAllBytes(texconv, Array.Empty<byte>());
        window.ApplySettings(new AppSettings { TexconvPath = texconv });
        Assert.False(window.TexconvBandShown);
    });

    [Fact]
    public void TheSettingsWindowSwitchesItsLanguageAtOnceAndGivesTheChoices() => Sta.Run(() =>
    {
        var dialog = new SettingsWindow(new AppSettings(), Strings.English, English, () => LightWindows);
        Assert.Equal("Settings", dialog.Title);
        dialog.LanguageChoice.SelectedIndex = 2;
        Assert.Equal("设置", dialog.Title);
        dialog.ThemeChoice.SelectedIndex = 2;
        Assert.Equal(ThemeMode.Dark, dialog.ThemeMode);
        Assert.Equal(new AppSettings { Language = "zh-CN", Theme = "dark" }, dialog.Result);
        dialog.Close();
    });

    [Fact]
    public void TheSecondTangentChoiceShowsTheThreeChoicesAndGivesThePickedOne() => Sta.Run(() =>
    {
        var dialog = new SettingsWindow(new AppSettings { SecondTangent = "copy-where-matched" }, Strings.English, English, () => LightWindows);
        dialog.Show();
        Sta.Settle();
        var buttons = dialog.SecondTangentButtons;
        static string Label(RadioButton b) => ((TextBlock)b.Content).Text;
        Assert.Equal(new[]
        {
            "Always copy the first tangent into the second tangent (default)",
            "On meshes where the second tangent matched the first tangent, copy the first tangent; keep the others",
            "Leave the second tangent as it is",
        }, buttons.Select(Label));
        Assert.Equal(new bool?[] { false, true, false }, buttons.Select(b => b.IsChecked));
        // Pick "Leave" the way a user does, through its automation peer.
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(buttons[2]);
        ((System.Windows.Automation.Provider.ISelectionItemProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem)).Select();
        Sta.Settle();
        Assert.Equal(new bool?[] { false, false, true }, buttons.Select(b => b.IsChecked));
        Assert.Equal("leave", dialog.Result.SecondTangent);
        // The labels follow the language at once, and the choice stays.
        dialog.LanguageChoice.SelectedIndex = 2;
        Assert.Equal("第二组切线保持原样", Label(buttons[2]));
        Assert.Equal("leave", dialog.Result.SecondTangent);
        // The long label wraps inside the window instead of being cut off.
        Assert.True(buttons[1].ActualWidth <= dialog.ActualWidth, $"{buttons[1].ActualWidth} wide in a {dialog.ActualWidth} window");
        dialog.Close();
    });

    [Theory]
    [InlineData("light", false, false, "Light", false)]
    [InlineData("dark", false, false, "Dark", true)]
    [InlineData("system", true, false, "System", true)]
    [InlineData("system", false, false, "System", false)]
    [InlineData("dark", true, true, "None", false)]
    public void TheThemeSettingSetsTheModeTheColoursAndTheTitleBar(string setting, bool windowsDark, bool highContrast, string mode, bool dark) =>
        Sta.Run(() =>
        {
            var window = Window(new FixedSource(Samples.Outcomes()), new AppSettings { Theme = setting }, new SystemLook(windowsDark, highContrast));
            Assert.Equal(mode, window.ThemeMode.Value);
            Assert.Equal(dark, window.IsDarkTheme);
            Assert.Equal(Theme.ColourOf("Tag.Fail.Back", dark), ((SolidColorBrush)window.Resources["Tag.Fail.Back"]).Color);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryTagAndBandReadsClearly(bool dark)
    {
        // WCAG AA for normal text: a contrast ratio of at least 4.5.
        foreach (var prefix in Theme.PairPrefixes)
        {
            double ratio = Contrast(Theme.ColourOf(prefix + ".Back", dark), Theme.ColourOf(prefix + ".Fore", dark));
            Assert.True(ratio >= 4.5, $"{prefix} ({(dark ? "dark" : "light")}): {ratio:0.00}");
        }
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void ButtonEdgesStandOutFromTheButtonAndTheWindow(string theme) => Sta.Run(() =>
    {
        // WCAG's minimum for the edges of controls: a contrast of at least 3:1 against what is next to them. Fluent's
        // own button fill and window background are read from the theme, not assumed.
        var window = Window(new FixedSource(Samples.Outcomes()), new AppSettings { Theme = theme });
        window.Left = -4000;
        window.Top = -4000;
        window.ShowInTaskbar = false;
        window.Show();
        Sta.Settle();
        Color Read(string key) => Assert.IsType<SolidColorBrush>(window.TryFindResource(key)).Color;
        var page = Read("ApplicationBackgroundBrush");
        Assert.Equal(255, page.A);
        var edge = Read(Theme.EdgeKey);
        Assert.Equal(Theme.ColourOf(Theme.EdgeKey, theme == "dark"), edge);
        Assert.True(Contrast(edge, page) >= 3, $"edge on the window ({theme}): {Contrast(edge, page):0.00}");
        // Against the button's fill in each state; Fluent's fills are partly transparent, so each is blended over the
        // window background first.
        foreach (var fillKey in new[] { "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" })
        {
            var fill = Over(Read(fillKey), page);
            Assert.True(Contrast(edge, fill) >= 3, $"edge on {fillKey} ({theme}): {Contrast(edge, fill):0.00}");
        }
        window.Close();
    });

    static Color Over(Color top, Color under)
    {
        double a = top.A / 255.0;
        byte Mix(byte t, byte u) => (byte)Math.Round(t * a + u * (1 - a));
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    [Fact]
    public void TheDetailCellShowsTheWholeDetailAsATooltip() => Sta.Run(async () =>
    {
        var window = await Filled();
        window.Left = -4000;
        window.Top = -4000;
        window.ShowInTaskbar = false;
        window.Show();
        Sta.Settle();
        var row = FindAll<DataGridRow>(window.Grid).First(r => r.DataContext == window.Rows.Items[0]);
        var cell = (TextBlock)window.Grid.Columns[5].GetCellContent(row);
        Assert.Equal(window.Rows.Items[0].Detail, cell.ToolTip);
        Assert.Equal(TextTrimming.CharacterEllipsis, cell.TextTrimming);
        window.Close();
    });

    internal static double Contrast(Color a, Color b)
    {
        static double Channel(byte c)
        {
            double v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    static IEnumerable<string> AllTexts(DependencyObject node)
    {
        switch (node)
        {
            case Window w:
                yield return w.Title;
                break;
            case TextBlock t:
                yield return t.Text;
                break;
            case System.Windows.Documents.Run r:
                yield return r.Text;
                break;
            case HeaderedContentControl h when h.Header is string header:
                yield return header;
                break;
            case ContentControl c when c.Content is string content:
                yield return content;
                break;
        }
        if (node is ItemsControl items && node is not DataGrid)
            foreach (var item in items.Items)
                if (item is string s)
                    yield return s;
        if (node is FrameworkElement { ToolTip: string tip })
            yield return tip;
        if (node is HeaderedContentControl { Content: DependencyObject inner })
            foreach (var text in AllTexts(inner))
                yield return text;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach (var text in AllTexts(child))
                yield return text;
    }
}
