using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>
/// One row of the result list: a check's result for one mesh, a file that couldn't be read (a read error), or a file
/// with no meshes (neither a result nor a read error).
/// </summary>
sealed record ResultRow(string File, CheckResult? Result, string? ReadError, ReadErrorKind? ReadErrorKind = null);

/// <summary>A listed file by its full path, with its outcome and, for a DDS on the Normal maps tab, its source image.</summary>
sealed record ListedFile(string Path, ResultsJson.FileOutcome Outcome, ListedFile? Source = null);

/// <summary>
/// What Remove highlighted files takes off a list, by full path: <paramref name="Files"/>, each with its source, and the
/// sources of <paramref name="Sources"/> (DDS files that stay).
/// </summary>
sealed record ListRemoval(IReadOnlyList<string> Files, IReadOnlyList<string> Sources);

/// <summary>A row as the grid shows it: its text in the current language, its tags and its tick.</summary>
sealed class RowView : INotifyPropertyChanged
{
    readonly ResultRows owner;
    bool ticked;

    public RowView(ResultRow row, ResultRows owner, FileGroup group, bool isHeader = false, string? sourceOf = null, bool isSourceLine = false)
    {
        Row = row;
        this.owner = owner;
        Group = group;
        IsHeader = isHeader;
        SourceOf = sourceOf;
        IsSourceLine = isSourceLine;
    }

    /// <summary>Whether this entry is a file's header (drawn with the header template), not a result.</summary>
    public bool IsHeader { get; }

    /// <summary>
    /// The source image's full path, for a source line and the source's rows (in the DDS's group); null for the file's
    /// own rows.
    /// </summary>
    public string? SourceOf { get; }

    /// <summary>Whether this entry is a source line ("Source: name" and Remove source, drawn with its own template).</summary>
    public bool IsSourceLine { get; }

    /// <summary>Whether this is one of a source's rows, which the Check column indents.</summary>
    public bool IsSourceRow => SourceOf != null && !IsSourceLine;

    /// <summary>A source line's text: "Source: " and the image's label.</summary>
    public string SourceText => SourceOf is { } path
        ? Strings.Fill(Strings.Get("gui.source", owner.Culture), new Dictionary<string, object> { ["name"] = owner.LabelOf(path) })
        : "";

    /// <summary>The source line's link text.</summary>
    public string RemoveSourceText => Strings.Get("gui.remove_source", owner.Culture);

    /// <summary>The source image's label (its name, with its folder when another listed file shares it), or empty.</summary>
    public string SourceLabel => SourceOf is { } path ? owner.LabelOf(path) : "";

    /// <summary>Whether the row passes the list's filters (set by <see cref="ResultRows.Refresh"/>).</summary>
    public bool PassesFilter { get; internal set; } = true;

    /// <summary>The file this row belongs to.</summary>
    public FileGroup Group { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ResultRow Row { get; }

    /// <summary>Whether the row can be ticked: a result that isn't Info.</summary>
    public bool CanTick => Row.Result is { } r && Selection.CanTick(r);

    /// <summary>The tick. A row that can't be ticked stays unticked.</summary>
    public bool IsTicked
    {
        get => ticked;
        set
        {
            if (!CanTick || ticked == value)
                return;
            ticked = value;
            Changed(nameof(IsTicked));
            owner.OnTicksChanged();
        }
    }

    public string File => Row.File;

    /// <summary>
    /// The mesh index, and the mesh's material name after a middle dot when it has one; empty for a file row.
    /// </summary>
    public string Mesh => Row.Result is not { } r || r.Mesh == VersionCheck.FileRow ? ""
        : r.Material.Length == 0 ? r.Mesh.ToString(CultureInfo.InvariantCulture)
        : $"{r.Mesh.ToString(CultureInfo.InvariantCulture)} · {r.Material}";

    public string CheckText => Row.Result is { } r ? Strings.CheckName(r.CheckId, owner.Culture) : "";

    /// <summary>The verdict's name in English (Pass, Fail, Inconclusive, Info), which picks the tag's colours.</summary>
    public string Verdict => Row.Result?.Verdict.ToString() ?? "";

    public string VerdictText => Row.Result is { } r ? Strings.VerdictName(r.Verdict, owner.Culture) : "";

    /// <summary>The confidence's name in English (High, Medium, Low), or empty; it picks the tag's colours.</summary>
    public string Confidence => Row.Result?.Confidence?.ToString() ?? "";

    public string ConfidenceText => Strings.ConfidenceName(Row.Result?.Confidence, owner.Culture);

    /// <summary>
    /// The result's detail, why the file couldn't be read, or that the file has no meshes, in the window's language.
    /// </summary>
    public string Detail => IsSourceLine ? ""
        : Row.Result is { } r ? Strings.Detail(r, owner.Culture)
        : Row.ReadErrorKind is { } kind ? Strings.Get($"read.{ResultsJson.KindKey(kind)}", owner.Culture)
        : Row.ReadError is null ? Strings.Get("gui.no_meshes", owner.Culture)
        : Strings.Fill(Strings.Get("cli.read_error", owner.Culture), new Dictionary<string, object> { ["message"] = Row.ReadError ?? "" });

    /// <summary>The Detail cell's tooltip: the whole detail, or for a file that couldn't be read the reader's message.</summary>
    public string DetailTip => Row.Result is null && Row.ReadError != null ? Row.ReadError : Detail;

    /// <summary>Sets the tick without telling the owner (the owner sets many at once, then tells once).</summary>
    internal void SetTickQuietly(bool value)
    {
        value &= CanTick;
        if (ticked == value)
            return;
        ticked = value;
        Changed(nameof(IsTicked));
    }

    /// <summary>Tells the grid that every text changed (after a language switch).</summary>
    internal void Relocalize() => Changed(string.Empty);

    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// One file in the result list: its name, its counts by verdict for the group header, and whether its group is open.
/// </summary>
sealed class FileGroup : INotifyPropertyChanged
{
    readonly ResultRows owner;
    readonly Dictionary<Verdict, int> counts;
    bool expanded = true;
    int shade;

    public FileGroup(string path, string file, IEnumerable<CheckResult> results, ResultRows owner)
    {
        Path = path;
        File = file;
        this.owner = owner;
        counts = results.GroupBy(r => r.Verdict).ToDictionary(g => g.Key, g => g.Count());
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string File { get; }

    /// <summary>The file's full path: what the window knows the file by.</summary>
    public string Path { get; }

    /// <summary>The file's name, with its folder when another listed file has the same name (<see cref="FileLabels"/>).</summary>
    public string Label => owner.LabelOf(Path);

    /// <summary>The file's result rows (not its header).</summary>
    internal List<RowView> Rows { get; set; } = new();

    /// <summary>The source line, when a source image is shown under this file (its rows are in <see cref="Rows"/>).</summary>
    internal RowView? SourceLine { get; set; }

    /// <summary>Whether any of the file's rows passes the filters; a file without one is hidden, header and all.</summary>
    public bool HasMatch { get; internal set; } = true;

    /// <summary>Whether the group shows its rows; a change hides or shows them at once.</summary>
    public bool IsExpanded
    {
        get => expanded;
        set
        {
            if (SetExpandedQuietly(value))
                owner.Refresh();
        }
    }

    /// <summary>0 or 1 by turns down the groups shown, for the alternating shade.</summary>
    public int Shade
    {
        get => shade;
        internal set
        {
            if (shade == value)
                return;
            shade = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Shade)));
        }
    }

    internal bool SetExpandedQuietly(bool value)
    {
        if (expanded == value)
            return false;
        expanded = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        return true;
    }

    public int Count(Verdict verdict) => counts.GetValueOrDefault(verdict);

    public string FailText => Text(Verdict.Fail);

    public string ReviewText => Text(Verdict.Review);

    public string InconclusiveText => Text(Verdict.Inconclusive);

    public string PassText => Text(Verdict.Pass);

    /// <summary>A count and its verdict, such as "2 Fail", or empty when the file has none.</summary>
    string Text(Verdict verdict) => Count(verdict) == 0 ? ""
        : Strings.Fill(Strings.Get("gui.group.count", owner.Culture), new Dictionary<string, object>
        {
            ["count"] = (double)Count(verdict),
            ["verdict"] = Strings.VerdictName(verdict, owner.Culture),
        });

    internal void Relocalize() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}

/// <summary>
/// The rows of the result list and their ticks. A select button replaces the ticks with the rows its rule ticks;
/// a click on a tick box changes only that row.
/// </summary>
sealed class ResultRows
{
    List<RowView> items = new();
    List<RowView> entries = new();
    List<FileGroup> groups = new();
    IReadOnlyDictionary<string, string> labels = new Dictionary<string, string>();

    /// <summary>Raised when the ticks change, from a select button or a tick box.</summary>
    public event EventHandler? TicksChanged;

    /// <summary>The language of the rows' text.</summary>
    public CultureInfo Culture { get; private set; } = Strings.English;

    public IReadOnlyList<RowView> Items => items;

    /// <summary>The files, one group each, in list order.</summary>
    public IReadOnlyList<FileGroup> Groups => groups;

    /// <summary>
    /// What the grid shows: each file's header followed by its rows, as one flat list. A flat list keeps the grid's
    /// row virtualisation, which WPF's own grouping lost here (every row was built). Collapsed groups' rows are
    /// filtered out.
    /// </summary>
    public ListCollectionView View { get; private set; }

    public ResultRows() => View = FlatView(entries);

    /// <summary>The headers and rows in list order.</summary>
    public IReadOnlyList<RowView> Entries => entries;

    /// <summary>Opens or closes every file's group, then refreshes the list once.</summary>
    public void ExpandAll(bool expanded)
    {
        bool changed = false;
        foreach (var group in groups)
            changed |= group.SetExpandedQuietly(expanded);
        if (changed)
            Refresh();
    }

    static ListCollectionView FlatView(List<RowView> list) =>
        new(list) { Filter = entry => entry is RowView e && (e.IsHeader ? e.Group.HasMatch : e.PassesFilter && e.Group.IsExpanded) };

    /// <summary>The filters on the list; a change refreshes it (through the window).</summary>
    public RowFilter Filter { get; } = new();

    /// <summary>The result rows that pass the filters.</summary>
    public int ShownCount => items.Count(r => r.PassesFilter);

    /// <summary>The ticked rows that the filters hide.</summary>
    public int HiddenTickedCount => items.Count(r => r.IsTicked && !r.PassesFilter);

    /// <summary>
    /// Applies the filters and the open and closed files again, and renumbers the shades of the files shown, so
    /// neighbouring files always differ.
    /// </summary>
    internal void Refresh()
    {
        bool active = Filter.IsActive;
        foreach (var group in groups)
        {
            bool any = false;
            foreach (var row in group.Rows)
                any |= row.PassesFilter = !active || Filter.Matches(row);
            group.HasMatch = any;
            // A source line shows while one of its source's rows does.
            if (group.SourceLine is { } line)
                line.PassesFilter = group.Rows.Any(r => r.SourceOf != null && r.PassesFilter);
        }
        View.Refresh();
        int shown = 0;
        foreach (var group in groups.Where(g => g.HasMatch))
            group.Shade = shown++ % 2;
    }

    public int TickedCount => items.Count(r => r.IsTicked);

    /// <summary>The ticked results.</summary>
    public IEnumerable<CheckResult> TickedResults => items.Where(r => r.IsTicked).Select(r => r.Row.Result!);

    /// <summary>The ticked results file by file, each with its file's group (and so its full path), in list order.</summary>
    public IEnumerable<(FileGroup Group, IReadOnlyList<CheckResult> Results)> TickedByFile => groups
        .Select(g => (g, (IReadOnlyList<CheckResult>)g.Rows.Where(r => r.IsTicked).Select(r => r.Row.Result!).ToList()))
        .Where(f => f.Item2.Count > 0);

    /// <summary>
    /// The Normal maps tab's ticks, file by file in list order: each group with a tick, its own ticked results apart from
    /// those of the source image shown under it (<see cref="RowView.SourceOf"/>).
    /// </summary>
    public IEnumerable<(FileGroup Group, IReadOnlyList<CheckResult> Own, IReadOnlyList<CheckResult> Source)> TickedMaps => groups
        .Select(g => (g,
            (IReadOnlyList<CheckResult>)g.Rows.Where(r => r.IsTicked && r.SourceOf == null).Select(r => r.Row.Result!).ToList(),
            (IReadOnlyList<CheckResult>)g.Rows.Where(r => r.IsTicked && r.SourceOf != null).Select(r => r.Row.Result!).ToList()))
        .Where(f => f.Item2.Count + f.Item3.Count > 0);

    /// <summary>The labels of the listed files, by full path (<see cref="FileLabels"/>).</summary>
    public IReadOnlyDictionary<string, string> Labels => labels;

    /// <summary>A listed file's label.</summary>
    public string LabelOf(string path) => FileLabels.Of(labels, path);

    /// <summary>
    /// The outcomes as rows, with nothing ticked: file by file, and in a file in <see cref="CheckRegistry.Order"/>
    /// (mesh by mesh, the checks in the order of the convention table).
    /// </summary>
    public void Show(IEnumerable<(string Path, ResultsJson.FileOutcome Outcome)> listed) =>
        Show(listed.Select(f => new ListedFile(f.Path, f.Outcome)));

    /// <summary>
    /// The listed files as rows, with nothing ticked, as <see cref="Show(IEnumerable{ValueTuple{string, ResultsJson.FileOutcome}})"/>;
    /// a file's source image follows its own rows in its group: a source line, then the source's rows. The header counts
    /// both.
    /// </summary>
    public void Show(IEnumerable<ListedFile> listedFiles)
    {
        var rows = new List<RowView>();
        var all = new List<RowView>();
        var files = new List<FileGroup>();
        var listed = listedFiles.ToList();
        labels = FileLabels.For(listed.SelectMany(f => f.Source is { } s ? new[] { f.Path, s.Path } : new[] { f.Path }), Culture);
        foreach (var file in listed)
        {
            var o = file.Outcome;
            var group = new FileGroup(file.Path, o.File, o.Results.Concat(file.Source?.Outcome.Results ?? Array.Empty<CheckResult>()), this);
            files.Add(group);
            all.Add(new RowView(new ResultRow(o.File, null, null), this, group, isHeader: true));
            var fileRows = RowsOf(o, group, null);
            group.Rows = fileRows;
            all.AddRange(fileRows);
            if (file.Source is { } source)
            {
                var sourceRows = RowsOf(source.Outcome, group, source.Path);
                group.SourceLine = new RowView(new ResultRow(source.Outcome.File, null, null), this, group, sourceOf: source.Path, isSourceLine: true);
                all.Add(group.SourceLine);
                all.AddRange(sourceRows);
                fileRows.AddRange(sourceRows);
            }
            rows.AddRange(fileRows);
        }
        items = rows;
        entries = all;
        groups = files;
        View = FlatView(all);
        Refresh();
        OnTicksChanged();
    }

    /// <summary>
    /// Shows the listed files as <see cref="Show(IEnumerable{ListedFile})"/> does, then ticks and closes again what was
    /// ticked and closed before: a tick by its file's full path, its source (or none) and its result object; a closed
    /// file by its full path. Files taken off the list take their ticks with them.
    /// </summary>
    public void ShowKeeping(IEnumerable<ListedFile> listedFiles)
    {
        var ticked = items.Where(r => r.IsTicked)
            .Select(r => (r.Group.Path, r.SourceOf, Result: r.Row.Result!))
            .ToHashSet(TickKey.Comparer);
        var closed = groups.Where(g => !g.IsExpanded).Select(g => g.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Show(listedFiles);
        foreach (var row in items.Where(r => r.Row.Result is { } result && ticked.Contains((r.Group.Path, r.SourceOf, result))))
            row.SetTickQuietly(true);
        foreach (var group in groups.Where(g => closed.Contains(g.Path)))
            group.SetExpandedQuietly(false);
        Refresh();
        OnTicksChanged();
    }

    /// <summary>A tick's key: paths with case ignored, the result by reference (the same outcome can show in two places).</summary>
    sealed class TickKey : IEqualityComparer<(string Path, string? SourceOf, CheckResult Result)>
    {
        public static readonly TickKey Comparer = new();

        public bool Equals((string Path, string? SourceOf, CheckResult Result) a, (string Path, string? SourceOf, CheckResult Result) b) =>
            string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.SourceOf, b.SourceOf, StringComparison.OrdinalIgnoreCase)
            && ReferenceEquals(a.Result, b.Result);

        public int GetHashCode((string Path, string? SourceOf, CheckResult Result) key) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(key.Path),
            key.SourceOf is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(key.SourceOf),
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Result));
    }

    /// <summary>
    /// One file's rows in a group, its results in <see cref="CheckRegistry.Order"/> (mesh by mesh, the checks in the
    /// convention table's order), or its read error; a file read fine with no mesh's result has no meshes (every mesh
    /// gets a UseBoneWeights row) and gets a note row after its file rows, so it shows and the filters treat both alike.
    /// <paramref name="sourceOf"/> marks a source image's rows.
    /// </summary>
    List<RowView> RowsOf(ResultsJson.FileOutcome o, FileGroup group, string? sourceOf)
    {
        var fileRows = o.ReadError != null
            ? new List<RowView> { new(new ResultRow(o.File, null, o.ReadError, o.ReadErrorKind), this, group, sourceOf: sourceOf) }
            : CheckRegistry.Order(o.Results).Select(r => new RowView(new ResultRow(o.File, r, null), this, group, sourceOf: sourceOf)).ToList();
        if (o.ReadError == null && o.Results.All(r => r.Mesh == VersionCheck.FileRow))
            fileRows.Add(new(new ResultRow(o.File, null, null), this, group, sourceOf: sourceOf));
        return fileRows;
    }

    /// <summary>
    /// Replaces the ticks with the rows a select button's rule ticks, among the rows that pass the filters; rows the
    /// filters hide keep their ticks.
    /// </summary>
    public void Tick(SelectionRule rule)
    {
        foreach (var row in items.Where(r => r.PassesFilter))
            row.SetTickQuietly(row.Row.Result is { } r && rule.Ticks(r));
        OnTicksChanged();
    }

    /// <summary>Sets the rows' text language.</summary>
    public void Localize(CultureInfo culture)
    {
        Culture = culture;
        // The folder's brackets follow the language.
        labels = FileLabels.For(groups.Select(g => g.Path), culture);
        foreach (var row in items)
            row.Relocalize();
        foreach (var group in groups)
        {
            group.Relocalize();
            group.SourceLine?.Relocalize();
        }
        // Mesh index and Detail are matched as shown, so a language switch can change what passes.
        if (Filter.IsActive)
            Refresh();
    }

    internal void OnTicksChanged() => TicksChanged?.Invoke(this, EventArgs.Empty);
}
