using System.ComponentModel;
using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Flver;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>One row of the result list: a check's result for one mesh, or a file that couldn't be read.</summary>
sealed record ResultRow(string File, CheckResult? Result, string? ReadError, ReadErrorKind? ReadErrorKind = null);

/// <summary>A row as the grid shows it: its text in the current language, its tags and its tick.</summary>
sealed class RowView : INotifyPropertyChanged
{
    readonly ResultRows owner;
    bool ticked;

    public RowView(ResultRow row, ResultRows owner)
    {
        Row = row;
        this.owner = owner;
    }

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

    /// <summary>The mesh index, and the mesh's material name after a middle dot when it has one.</summary>
    public string Mesh => Row.Result is not { } r ? ""
        : r.Material.Length == 0 ? r.Mesh.ToString(CultureInfo.InvariantCulture)
        : $"{r.Mesh.ToString(CultureInfo.InvariantCulture)} · {r.Material}";

    public string CheckText => Row.Result is { } r ? Strings.CheckName(r.CheckId, owner.Culture) : "";

    /// <summary>The verdict's name in English (Pass, Fail, Inconclusive, Info), which picks the tag's colours.</summary>
    public string Verdict => Row.Result?.Verdict.ToString() ?? "";

    public string VerdictText => Row.Result is { } r ? Strings.VerdictName(r.Verdict, owner.Culture) : "";

    /// <summary>The confidence's name in English (High, Medium, Low), or empty; it picks the tag's colours.</summary>
    public string Confidence => Row.Result?.Confidence?.ToString() ?? "";

    public string ConfidenceText => Strings.ConfidenceName(Row.Result?.Confidence, owner.Culture);

    /// <summary>The result's detail, or why the file couldn't be read, in the window's language.</summary>
    public string Detail => Row.Result is { } r ? Strings.Detail(r, owner.Culture)
        : Row.ReadErrorKind is { } kind ? Strings.Get($"read.{ResultsJson.KindKey(kind)}", owner.Culture)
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
/// The rows of the result list and their ticks. A select button replaces the ticks with the rows its rule ticks;
/// a click on a tick box changes only that row.
/// </summary>
sealed class ResultRows
{
    List<RowView> items = new();

    /// <summary>Raised when the ticks change, from a select button or a tick box.</summary>
    public event EventHandler? TicksChanged;

    /// <summary>The language of the rows' text.</summary>
    public CultureInfo Culture { get; private set; } = Strings.English;

    public IReadOnlyList<RowView> Items => items;

    public int TickedCount => items.Count(r => r.IsTicked);

    /// <summary>The ticked results.</summary>
    public IEnumerable<CheckResult> TickedResults => items.Where(r => r.IsTicked).Select(r => r.Row.Result!);

    /// <summary>
    /// The outcomes as rows, with nothing ticked: file by file, and in a file in <see cref="CheckRegistry.Order"/>
    /// (mesh by mesh, the checks in the order of the convention table).
    /// </summary>
    public void Show(IEnumerable<ResultsJson.FileOutcome> outcomes)
    {
        var rows = new List<RowView>();
        foreach (var o in outcomes)
        {
            if (o.ReadError != null)
                rows.Add(new RowView(new ResultRow(o.File, null, o.ReadError, o.ReadErrorKind), this));
            else
                rows.AddRange(CheckRegistry.Order(o.Results).Select(r => new RowView(new ResultRow(o.File, r, null), this)));
        }
        items = rows;
        OnTicksChanged();
    }

    /// <summary>Replaces the ticks with the rows a select button's rule ticks.</summary>
    public void Tick(SelectionRule rule)
    {
        foreach (var row in items)
            row.SetTickQuietly(row.Row.Result is { } r && rule.Ticks(r));
        OnTicksChanged();
    }

    /// <summary>Sets the rows' text language.</summary>
    public void Localize(CultureInfo culture)
    {
        Culture = culture;
        foreach (var row in items)
            row.Relocalize();
    }

    internal void OnTicksChanged() => TicksChanged?.Invoke(this, EventArgs.Empty);
}
