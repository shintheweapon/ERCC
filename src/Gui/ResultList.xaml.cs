using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// A result list (moved out of the main window in 5c part 3, so both tabs can have one): the rows grouped by file, the
/// filters (ResultList.Filters.cs), the select buttons, the tick count, Expand all and Collapse all, and the confidence
/// help. The tab's own buttons go in <see cref="Actions"/>. The window sets the language (<see cref="Localize"/>) and
/// whether the theme is dark (<see cref="ApplyTheme"/>).
/// </summary>
internal partial class ResultList : UserControl
{
    static readonly string[] HeaderKeys =
        { "", "gui.column.mesh", "gui.column.check", "gui.column.result", "gui.column.confidence", "gui.column.detail" };

    readonly List<(string Key, Action<string> Set)> texts = new();
    readonly ResultRows rows = new();
    readonly List<(SelectionRule Rule, Button Button)> selectButtons = new();
    CultureInfo culture = Strings.English;
    bool dark;
    string helpKey = "gui.confidence_help";

    public ResultList()
    {
        InitializeComponent();
        foreach (var rule in Selection.Rules)
        {
            var button = new Button { Margin = new Thickness(0, 0, 8, 6) };
            button.Click += (_, _) => rows.Tick(rule);
            Localized($"gui.select.{rule.Id}", s => button.Content = s);
            selectButtons.Add((rule, button));
            FilterRowPanel.Children.Add(button);
        }
        Localized("gui.confidence_link", s => HelpLinkText.Text = s);
        Localized("gui.group.expand_all", s => ExpandAllButton.Content = s);
        Localized("gui.group.collapse_all", s => CollapseAllButton.Content = s);
        Localized("gui.remove_highlighted", s => RemoveButton.Content = s);
        Localized("gui.remove_all", s => RemoveAllButton.Content = s);
        SetUpFilters();

        rows.TicksChanged += (_, _) => ShowTickCount();
        ResultGrid.SelectionChanged += (_, _) =>
        {
            ShowRemoveButton();
            SelectedRowsChanged?.Invoke(this, EventArgs.Empty);
        };
        Loaded += (_, _) =>
        {
            ApplyRowStyle();
            FitColumns();
        };
        // Each row takes its file's shade as it is loaded or reused. A local value, because the grid replaces a row
        // background that comes from a style with its own RowBackground.
        ResultGrid.LoadingRow += (_, e) => e.Row.SetResourceReference(BackgroundProperty,
            e.Row.Item is RowView { Group.Shade: 1 } ? "Group.Shade.Odd" : "Group.Shade.Even");
    }

    /// <summary>Raised when the ticks change, from a select button or a tick box, or when the rows are replaced.</summary>
    public event EventHandler? TicksChanged;

    /// <summary>The tab's own buttons, on their own row above the tick count, from the left.</summary>
    public object? Actions
    {
        get => ActionsHost.Content;
        set => ActionsHost.Content = value;
    }

    /// <summary>The key of the text the confidence link shows.</summary>
    public string HelpKey
    {
        get => helpKey;
        set
        {
            helpKey = value;
            HelpText.Text = Strings.Get(helpKey, culture);
        }
    }

    internal ResultRows Rows => rows;

    internal DataGrid Grid => ResultGrid;

    internal Button ExpandAll => ExpandAllButton;

    internal Button CollapseAll => CollapseAllButton;

    internal IReadOnlyList<(SelectionRule Rule, Button Button)> SelectButtons => selectButtons;

    internal string TickCountText => TickCount.Text;

    /// <summary>Whether the Mesh index column shows (the FLVER tab's list); the Normal maps tab's has none.</summary>
    public bool ShowsMesh
    {
        get => ResultGrid.Columns[1].Visibility == Visibility.Visible;
        set => ResultGrid.Columns[1].Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Raised when the grid's selected rows change.</summary>
    public event EventHandler? SelectedRowsChanged;

    /// <summary>Raised when a source line's Remove source is clicked, with the DDS's full path.</summary>
    public event Action<string>? RemoveSourceRequested;

    /// <summary>Raised when Remove highlighted files is clicked, with the files and sources the highlighted rows name.</summary>
    public event Action<ListRemoval>? RemoveRequested;

    /// <summary>Remove highlighted files, after the file filter.</summary>
    internal Button Remove => RemoveButton;

    /// <summary>Remove all files, after Remove highlighted files (review round 3).</summary>
    internal Button RemoveAll => RemoveAllButton;

    /// <summary>The row above the list: the file filter, the Remove buttons and the select buttons.</summary>
    internal Panel FilterRow => FilterRowPanel;

    /// <summary>The row of the tab's own buttons, above the tick count.</summary>
    internal FrameworkElement ActionsRow => ActionsHost;

    /// <summary>The row with the tick count, Expand all, Collapse all and the help link.</summary>
    internal FrameworkElement CountRow => CountRowGrid;

    /// <summary>
    /// Whether a file is ticked as a whole, by a box on its header, and its rows show no boxes (the Normal maps tab;
    /// <see cref="ResultRows.TicksByFile"/>). Set before files are shown.
    /// </summary>
    public bool TicksByFile
    {
        get => rows.TicksByFile;
        set => rows.TicksByFile = value;
    }

    /// <summary>Remove all files takes every file off this list, as Remove highlighted files does with some; nothing on disk changes.</summary>
    void OnRemoveAll(object sender, RoutedEventArgs e) =>
        RemoveRequested?.Invoke(new ListRemoval(rows.Groups.Select(g => g.Path).ToList(), Array.Empty<string>()));

    /// <summary>Remove all files is there to click when the list has files and the window lets files be removed.</summary>
    void ShowRemoveAllButton() => RemoveAllButton.IsEnabled = canRemove && rows.Groups.Count > 0;

    /// <summary>
    /// A file's header box was ticked or unticked (Normal maps tab): ticks or unticks the whole file. A reused header row
    /// takes the box's value from its file through the binding, which also raises these events; the file is changed only
    /// when the box and the file differ, so that does nothing.
    /// </summary>
    void OnFileTickChanged(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: RowView { IsHeader: true, Group: var group } } box && (box.IsChecked == true) != group.IsTicked)
            group.SetTicked(box.IsChecked == true);
    }

    bool canRemove = true;

    /// <summary>Whether the window lets files be removed now (not while a check or fix runs); the button needs a highlighted row too.</summary>
    internal bool CanRemove
    {
        get => canRemove;
        set
        {
            canRemove = value;
            ShowRemoveButton();
            ShowRemoveAllButton();
        }
    }

    /// <summary>Remove highlighted files is there to click when a row is highlighted and the window lets files be removed.</summary>
    void ShowRemoveButton() => RemoveButton.IsEnabled = canRemove && ResultGrid.SelectedItems.Count > 0;

    /// <summary>
    /// What the highlighted rows name for removal, by full path: a file's header or own row names the file (with its
    /// source); a source's line or rows name only the source, unless its DDS is named too.
    /// </summary>
    internal static ListRemoval RemovalOf(IEnumerable<RowView> highlighted)
    {
        var rows = highlighted.ToList();
        var files = rows.Where(r => r.SourceOf == null).Select(r => r.Group.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sources = rows.Where(r => r.SourceOf != null).Select(r => r.Group.Path)
            .Where(dds => !files.Contains(dds, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new(files, sources);
    }

    void OnRemove(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(RemovalOf(ResultGrid.SelectedItems.OfType<RowView>()));

    /// <summary>The files of the selected rows, each once, in list order.</summary>
    internal IReadOnlyList<FileGroup> SelectedGroups =>
        rows.Groups.Where(g => ResultGrid.SelectedItems.OfType<RowView>().Any(r => r.Group == g)).ToList();

    /// <summary>Shows the outcomes as rows, with nothing ticked (<see cref="ResultRows.Show"/>).</summary>
    internal void Show(IEnumerable<(string Path, ResultsJson.FileOutcome Outcome)> listed) =>
        Show(listed.Select(f => new ListedFile(f.Path, f.Outcome)));

    /// <summary>Shows listed files, a DDS's source under it, as rows with nothing ticked.</summary>
    internal void Show(IEnumerable<ListedFile> listed)
    {
        rows.Show(listed);
        ResultGrid.ItemsSource = rows.View;
        FitColumns();
        ShowTickCount();
        ShowFilterState();
        ShowRemoveAllButton();
    }

    /// <summary>
    /// Shows listed files again after some were taken off, keeping the ticks and the open or closed state of the files
    /// left (<see cref="ResultRows.ShowKeeping"/>).
    /// </summary>
    internal void ShowKeeping(IEnumerable<ListedFile> listed)
    {
        rows.ShowKeeping(listed);
        ResultGrid.ItemsSource = rows.View;
        FitColumns();
        ShowTickCount();
        ShowFilterState();
        ShowRemoveAllButton();
    }

    /// <summary>Sets every text in the list, and the rows', in a language.</summary>
    internal void Localize(CultureInfo language)
    {
        culture = language;
        foreach (var (key, set) in texts)
            set(Strings.Get(key, culture));
        HelpText.Text = Strings.Get(helpKey, culture);
        rows.Localize(culture);
        FitColumns();
        ShowTickCount();
        ShowFilterState();
    }

    /// <summary>Whether the window shows the dark theme: the tick column's template follows it.</summary>
    internal void ApplyTheme(bool isDark)
    {
        dark = isDark;
        if (IsLoaded)
            ApplyRowStyle();
    }

    void Localized(string key, Action<string> set) => texts.Add((key, set));

    /// <summary>
    /// Mesh index, Check and Detail as wide as their longest text, every row's (<see cref="ColumnFit"/>); the list scrolls
    /// sideways when they are wider than it.
    /// </summary>
    void FitColumns() => ColumnFit.Apply(ResultGrid, rows.Entries);

    /// <summary>
    /// A cell asks to be brought into view, as a focused element does (a click focuses its cell, and so do the arrow
    /// keys): its row takes the request before the list's scroll viewer does, and brings itself into view at the list's
    /// sideways position, so the list scrolls up or down to it and not sideways. Since the columns fit their text, a
    /// Detail cell can be wider than the list, and a click on its row moved the list to its far right.
    /// </summary>
    void OnCellBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetObject is not DataGridCell || sender is not DataGridRow row || FindScroller(ResultGrid) is not { } scroller)
            return;
        e.Handled = true;
        // The row starts at the list's own left edge, which the scroll offset has moved left of what shows.
        row.BringIntoView(new Rect(scroller.HorizontalOffset, 0, 1, row.ActualHeight));
    }

    /// <summary>The first scroll viewer under an element: the grid's own, in its template.</summary>
    static ScrollViewer? FindScroller(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer found)
                return found;
            if (FindScroller(child) is { } deeper)
                return deeper;
        }
        return null;
    }

    void ShowTickCount()
    {
        int hidden = rows.HiddenTickedCount;
        TickCount.Text = Strings.Fill(Strings.Get(hidden > 0 ? "gui.ticked_hidden" : "gui.ticked", culture),
            new Dictionary<string, object> { ["ticked"] = (double)rows.TickedCount, ["hidden"] = (double)hidden });
        TicksChanged?.Invoke(this, EventArgs.Empty);
    }

    void OnHelp(object sender, RoutedEventArgs e) => HelpPopup.IsOpen = true;

    /// <summary>
    /// The rows' style, built on the theme's own row style: the header template for a file's header entry. It is built in
    /// code because the theme's style exists only once the theme is applied. The tick column's template and the source
    /// line's and the header's follow the theme too: in dark they add the selected row's accent bar (<c>TickCellDark</c>,
    /// <c>SourceLineDark</c> and <c>HeaderRowDark</c> in the XAML).
    /// </summary>
    void ApplyRowStyle()
    {
        ((DataGridTemplateColumn)ResultGrid.Columns[0]).CellTemplate = (DataTemplate)FindResource(dark ? "TickCellDark" : "TickCell");
        var style = new Style(typeof(DataGridRow), ResultGrid.TryFindResource(typeof(DataGridRow)) as Style);
        var header = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(RowView.IsHeader)), Value = true };
        header.Setters.Add(new Setter(TemplateProperty, FindResource(dark ? "HeaderRowDark" : "HeaderRow")));
        style.Triggers.Add(header);
        var sourceLine = new DataTrigger { Binding = new System.Windows.Data.Binding(nameof(RowView.IsSourceLine)), Value = true };
        sourceLine.Setters.Add(new Setter(TemplateProperty, FindResource(dark ? "SourceLineDark" : "SourceLine")));
        style.Triggers.Add(sourceLine);
        // A click or an arrow key brings a cell into view; the list then scrolls up or down to it, not sideways
        // (OnCellBringIntoView for a click's focus, SteadyCellsPanel for the keys).
        style.Setters.Add(new EventSetter(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(OnCellBringIntoView)));
        style.Setters.Add(new Setter(DataGridRow.ItemsPanelProperty, new ItemsPanelTemplate(new FrameworkElementFactory(typeof(SteadyCellsPanel)))));
        ResultGrid.RowStyle = style;
    }

    /// <summary>
    /// A header was clicked (the mouse, Enter, Space or a screen reader's Invoke): highlights it, as a click on a cell
    /// highlights its row (<see cref="Highlight"/>). The release that ends a double-click gives a second Click, which does
    /// nothing, so a double-click highlights as one click does (with Ctrl, it adds or takes off the header once).
    /// </summary>
    void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (endsDoubleClick)
            return;
        if (sender is FrameworkElement { DataContext: RowView { IsHeader: true } header })
            Highlight(header);
    }

    /// <summary>
    /// A header was double-clicked: opens or closes its file. The change waits until the click is over, as it rebuilds the
    /// rows, the clicked one included.
    /// </summary>
    void OnHeaderDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ChangedButton != System.Windows.Input.MouseButton.Left || sender is not FrameworkElement { DataContext: RowView { Group: var group } })
            return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => group.IsExpanded = !group.IsExpanded);
    }

    /// <summary>The click count of the last left press on a header (2 for a double-click's second press).</summary>
    int headerPressCount;

    /// <summary>Whether the left release being handled ends a double-click on a header; its Click then does nothing.</summary>
    bool endsDoubleClick;

    void OnHeaderPress(object sender, System.Windows.Input.MouseButtonEventArgs e) => headerPressCount = e.ClickCount;

    /// <summary>
    /// A left release on a header, before the button turns it into a Click. The mark lasts until this input is handled:
    /// the button raises its Click within it, and a release that brings no Click leaves no mark behind.
    /// </summary>
    void OnHeaderRelease(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (headerPressCount < 2)
            return;
        headerPressCount = 0;
        endsDoubleClick = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => endsDoubleClick = false);
    }

    /// <summary>A source line's Remove source was clicked: the window takes the source off its DDS.</summary>
    void OnRemoveSource(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkContentElement { DataContext: RowView { IsSourceLine: true, Group: var group } })
            RemoveSourceRequested?.Invoke(group.Path);
    }

    /// <summary>A press on a source line (not on its Remove source link) highlights the line (<see cref="Highlight"/>).</summary>
    void OnSourceLineMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkContentElement || sender is not FrameworkElement { DataContext: RowView { IsSourceLine: true } line })
            return;
        Highlight(line);
    }

    /// <summary>
    /// Highlights a row the grid's own click doesn't reach (a header or a source line has no cells), as a click on a cell
    /// highlights its row: with Ctrl it is added to the highlighted rows, or taken off them; otherwise it is the only one.
    /// Shift acts as a plain click (the grid keeps a Shift range's start where this code can't set it).
    /// </summary>
    void Highlight(RowView entry)
    {
        if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0)
        {
            if (ResultGrid.SelectedItems.Contains(entry))
                ResultGrid.SelectedItems.Remove(entry);
            else
                ResultGrid.SelectedItems.Add(entry);
        }
        else
            ResultGrid.SelectedItem = entry;
    }

    void OnExpandAll(object sender, RoutedEventArgs e) => rows.ExpandAll(true);

    void OnCollapseAll(object sender, RoutedEventArgs e) => rows.ExpandAll(false);
}
