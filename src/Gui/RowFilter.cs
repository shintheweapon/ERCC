using ERConventionChecker.Core.Checks;

namespace ERConventionChecker.Gui;

/// <summary>The columns filtered by text: "contains", with case ignored.</summary>
enum TextColumn
{
    File,
    Mesh,
    Detail,
}

/// <summary>A row's tick state, as the tick column's filter sees it.</summary>
enum TickState
{
    Ticked,
    NotTicked,

    /// <summary>A row that can't be ticked: Info, an unreadable file, a file with no meshes.</summary>
    CannotTick,
}

/// <summary>
/// The list's filters, like Excel's: allowed values for the tick state, Check, Result and Confidence (null allows all),
/// and text that the file name, Mesh index and Detail must contain. The tick state is matched when the list refreshes,
/// so a row ticked or unticked meanwhile stays as it is until then. Mesh index and Detail are matched as shown, in the window's
/// language. The row of a file that couldn't be read, and of a file with no meshes, has no check, result or
/// confidence, so it passes only while those three filters are off.
/// </summary>
sealed class RowFilter
{
    /// <summary>The value of Confidence for a row without one (Info, Inconclusive, unreadable files).</summary>
    public const string NoConfidence = "";

    HashSet<string>? checks;
    HashSet<Verdict>? verdicts;
    HashSet<string>? confidences;
    HashSet<TickState>? ticks;
    readonly Dictionary<TextColumn, string> texts = new() { [TextColumn.File] = "", [TextColumn.Mesh] = "", [TextColumn.Detail] = "" };

    /// <summary>Raised after any filter changes.</summary>
    public event EventHandler? Changed;

    public IReadOnlySet<string>? Checks => checks;

    public IReadOnlySet<Verdict>? Verdicts => verdicts;

    /// <summary>Allowed confidences by name (High, Medium, Low), with <see cref="NoConfidence"/> for none.</summary>
    public IReadOnlySet<string>? Confidences => confidences;

    public IReadOnlySet<TickState>? Ticks => ticks;

    public string Text(TextColumn column) => texts[column];

    /// <summary>Whether any filter is on.</summary>
    public bool IsActive => ticks != null || checks != null || verdicts != null || confidences != null || texts.Values.Any(t => t.Length > 0);

    /// <summary>A row's tick state.</summary>
    public static TickState StateOf(RowView row) => !row.CanTick ? TickState.CannotTick : row.IsTicked ? TickState.Ticked : TickState.NotTicked;

    public void SetTicks(IEnumerable<TickState>? values) => Set(() => ticks = values is null ? null : new HashSet<TickState>(values));

    public void SetChecks(IEnumerable<string>? ids) => Set(() => checks = ids is null ? null : new HashSet<string>(ids));

    public void SetVerdicts(IEnumerable<Verdict>? values) => Set(() => verdicts = values is null ? null : new HashSet<Verdict>(values));

    public void SetConfidences(IEnumerable<string>? values) => Set(() => confidences = values is null ? null : new HashSet<string>(values));

    public void SetText(TextColumn column, string text)
    {
        text = text.Trim();
        if (texts[column] != text)
            Set(() => texts[column] = text);
    }

    /// <summary>Turns every filter off.</summary>
    public void Clear() => Set(() =>
    {
        ticks = null;
        checks = null;
        verdicts = null;
        confidences = null;
        foreach (var column in texts.Keys.ToList())
            texts[column] = "";
    });

    /// <summary>Whether a result row passes every filter.</summary>
    public bool Matches(RowView row)
    {
        var result = row.Row.Result;
        if (ticks != null && !ticks.Contains(StateOf(row)))
            return false;
        if (checks != null && (result is null || !checks.Contains(result.CheckId)))
            return false;
        if (verdicts != null && (result is null || !verdicts.Contains(result.Verdict)))
            return false;
        if (confidences != null && (result is null || !confidences.Contains(row.Confidence)))
            return false;
        // A source's rows match on the DDS's name or the image's.
        bool file = Contains(row.Group.Label, texts[TextColumn.File]) || row.SourceOf != null && Contains(row.SourceLabel, texts[TextColumn.File]);
        return file && Contains(row.Mesh, texts[TextColumn.Mesh])
            && Contains(row.Detail, texts[TextColumn.Detail]);
    }

    static bool Contains(string text, string part) => part.Length == 0 || text.Contains(part, StringComparison.OrdinalIgnoreCase);

    void Set(Action change)
    {
        change();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
