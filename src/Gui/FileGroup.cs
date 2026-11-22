using System.ComponentModel;
using ERConventionChecker.Core.Checks;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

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

    /// <summary>Whether the file has a row that can be ticked, its own or its source image's (review round 3).</summary>
    public bool CanTick => Rows.Any(r => r.CanTick);

    /// <summary>
    /// Whether the file is ticked as a whole: every row that can be ticked is, its source image's too. On the Normal maps
    /// tab this is the box on the file's header; ticking it does what Select all does to that file.
    /// </summary>
    public bool IsTicked => CanTick && Rows.Where(r => r.CanTick).All(r => r.IsTicked);

    /// <summary>Whether the file's header shows its tick box: on a list ticked by file, when the file has something to tick.</summary>
    public bool ShowsTickBox => owner.TicksByFile && CanTick;

    /// <summary>Ticks or unticks every row of the file that can be ticked, then tells the list once.</summary>
    public void SetTicked(bool value)
    {
        foreach (var row in Rows)
            row.SetTickQuietly(value);
        TickChanged();
        owner.OnTicksChanged();
    }

    /// <summary>Tells the header that the file's tick may have changed (a row's tick changed).</summary>
    internal void TickChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsTicked)));
}
