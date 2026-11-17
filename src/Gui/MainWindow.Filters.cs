using System.Windows;
using System.Windows.Threading;
using ERConventionChecker.Core.Checks;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>The main window's filters: a funnel in each filtered column header, and the file search above the list.</summary>
internal partial class MainWindow
{
    readonly List<FilterHeader> filterHeaders = new();
    readonly DispatcherTimer fileFilterWait = new() { Interval = TimeSpan.FromMilliseconds(300) };

    /// <summary>The filtered column headers: Mesh index, Check, Result, Confidence and Detail, in column order.</summary>
    internal IReadOnlyList<FilterHeader> FilterHeaders => filterHeaders;

    /// <summary>The tick column's filter header: a funnel with no title, listing Selected, Not selected, Can't be selected.</summary>
    internal FilterHeader TickFilterHeader { get; private set; } = null!;

    internal System.Windows.Controls.TextBox FileFilter => FileFilterBox;

    internal string FilterInfoText => FilterInfo.Text;

    internal bool ClearFiltersShown => ClearFiltersButton.Visibility == Visibility.Visible;

    void SetUpFilters()
    {
        var filter = rows.Filter;
        var present = () => rows.Items.Where(r => r.Row.Result != null).Select(r => r.Row.Result!).ToList();
        var headers = new[]
        {
            FilterHeader.ForText(() => culture, () => filter.Text(TextColumn.Mesh), t => filter.SetText(TextColumn.Mesh, t)),
            FilterHeader.ForList(() => culture,
                () => CheckRegistry.All.Select(c => c.Id).Where(id => present().Any(r => r.CheckId == id))
                    .Select(id => new FilterValue(id, Strings.CheckName(id, culture))).ToList(),
                () => filter.Checks?.Cast<object>().ToList(), ids => filter.SetChecks(ids?.Cast<string>())),
            FilterHeader.ForList(() => culture,
                () => Enum.GetValues<Verdict>().Where(v => present().Any(r => r.Verdict == v))
                    .Select(v => new FilterValue(v, Strings.VerdictName(v, culture))).ToList(),
                () => filter.Verdicts?.Cast<object>().ToList(), ids => filter.SetVerdicts(ids?.Cast<Verdict>())),
            FilterHeader.ForList(() => culture, () => ConfidenceValues(present()),
                () => filter.Confidences?.Cast<object>().ToList(), ids => filter.SetConfidences(ids?.Cast<string>())),
            FilterHeader.ForText(() => culture, () => filter.Text(TextColumn.Detail), t => filter.SetText(TextColumn.Detail, t)),
        };
        // The tick column: the states present, in a fixed order, labelled in the window's language.
        var tickLabels = new Dictionary<TickState, string>
        {
            [TickState.Ticked] = "gui.filter.ticked",
            [TickState.NotTicked] = "gui.filter.not_ticked",
            [TickState.CannotTick] = "gui.filter.cannot_tick",
        };
        TickFilterHeader = FilterHeader.ForList(() => culture,
            () => tickLabels.Keys.Where(s => rows.Items.Any(r => RowFilter.StateOf(r) == s))
                .Select(s => new FilterValue(s, Strings.Get(tickLabels[s], culture))).ToList(),
            () => filter.Ticks?.Cast<object>().ToList(), states => filter.SetTicks(states?.Cast<TickState>()));
        ResultGrid.Columns[0].Header = TickFilterHeader;
        for (int i = 0; i < headers.Length; i++)
        {
            var header = headers[i];
            ResultGrid.Columns[i + 1].Header = header;
            Localized(HeaderKeys[i + 1], s => header.Title = s);
            filterHeaders.Add(header);
        }
        Localized("gui.filter.files", s => FileFilterLabel.Text = s);
        Localized("gui.filter.clear", s => ClearFiltersButton.Content = s);
        FileFilterBox.TextChanged += (_, _) =>
        {
            fileFilterWait.Stop();
            fileFilterWait.Start();
        };
        fileFilterWait.Tick += (_, _) =>
        {
            fileFilterWait.Stop();
            filter.SetText(TextColumn.File, FileFilterBox.Text);
        };
        filter.Changed += (_, _) => OnFilterChanged();
    }

    /// <summary>The confidences present, highest first, then "none" when some rows have none.</summary>
    List<FilterValue> ConfidenceValues(List<CheckResult> results)
    {
        var values = new[] { Confidence.High, Confidence.Medium, Confidence.Low }
            .Where(c => results.Any(r => r.Confidence == c))
            .Select(c => new FilterValue(c.ToString(), Strings.ConfidenceName(c, culture))).ToList();
        if (results.Any(r => r.Confidence is null))
            values.Add(new FilterValue(RowFilter.NoConfidence, Strings.Get("gui.filter.none", culture)));
        return values;
    }

    void OnFilterChanged()
    {
        rows.Refresh();
        ShowTickCount();
        ShowFilterState();
    }

    /// <summary>The funnels, the "N of M rows shown" count and Clear filters, from the filter.</summary>
    void ShowFilterState()
    {
        foreach (var header in filterHeaders.Append(TickFilterHeader))
            header.ShowState();
        bool on = rows.Filter.IsActive;
        FilterInfo.Visibility = ClearFiltersButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        FilterInfo.Text = Strings.Fill(Strings.Get("gui.filter.shown", culture), new Dictionary<string, object>
        {
            ["shown"] = (double)rows.ShownCount,
            ["total"] = (double)rows.Items.Count,
        });
    }

    void OnClearFilters(object sender, RoutedEventArgs e)
    {
        fileFilterWait.Stop();
        FileFilterBox.Text = "";
        fileFilterWait.Stop();
        rows.Filter.Clear();
    }
}
