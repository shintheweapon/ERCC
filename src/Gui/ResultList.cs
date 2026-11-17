using System.Drawing.Drawing2D;
using System.Globalization;
using ERConventionChecker.Core.Checks;
using ERConventionChecker.Core.Output;
using Strings = ERConventionChecker.Core.Output.Text;

namespace ERConventionChecker.Gui;

/// <summary>One row of the result list: a check's result for one mesh, or a file that couldn't be read.</summary>
sealed record ResultRow(string File, CheckResult? Result, string? ReadError);

/// <summary>The colours of the result and confidence tags.</summary>
static class Tags
{
    public static (Color Back, Color Fore) ForVerdict(Verdict verdict) => verdict switch
    {
        Verdict.Pass => (Color.FromArgb(0xE3, 0xF1, 0xDF), Color.FromArgb(0x2E, 0x6B, 0x1F)),
        Verdict.Fail => (Color.FromArgb(0xFB, 0xE3, 0xE1), Color.FromArgb(0xA1, 0x26, 0x1B)),
        Verdict.Inconclusive => (Color.FromArgb(0xFC, 0xEF, 0xD6), Color.FromArgb(0x8A, 0x5A, 0x00)),
        _ => (Color.FromArgb(0xEC, 0xEC, 0xEC), Color.FromArgb(0x55, 0x55, 0x55)),
    };

    /// <summary>Scheme B: one blue, dark for High to light for Low.</summary>
    public static (Color Back, Color Fore) ForConfidence(Confidence confidence) => confidence switch
    {
        Confidence.High => (Color.FromArgb(0x1F, 0x4E, 0x9A), Color.White),
        Confidence.Medium => (Color.FromArgb(0x6E, 0x96, 0xD6), Color.White),
        _ => (Color.FromArgb(0xD6, 0xE3, 0xF7), Color.FromArgb(0x1F, 0x4E, 0x9A)),
    };
}

/// <summary>
/// The FLVER result list: a tick box, File, Mesh, Check, Result, Confidence and Detail per row. The grid runs in
/// virtual mode, so the text is made in the current language when a cell is drawn. Info rows and unreadable files
/// can't be ticked; their tick cell is drawn empty.
/// </summary>
sealed class ResultList : DataGridView
{
    const int TickColumn = 0, FileColumn = 1, MeshColumn = 2, CheckColumn = 3, ResultColumn = 4, ConfidenceColumn = 5,
        DetailColumn = 6;

    static readonly string[] HeaderKeys =
        { "", "gui.column.file", "gui.column.mesh", "gui.column.check", "gui.column.result", "gui.column.confidence", "gui.column.detail" };

    readonly List<ResultRow> rows = new();
    bool[] ticked = Array.Empty<bool>();
    CultureInfo culture = Strings.English;

    /// <summary>Raised when the ticks change, from a select button or a click.</summary>
    public event EventHandler? TicksChanged;

    public ResultList()
    {
        VirtualMode = true;
        DoubleBuffered = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AllowUserToOrderColumns = false;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        BackgroundColor = SystemColors.Window;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        EnableHeadersVisualStyles = true;
        Columns.Add(new DataGridViewCheckBoxColumn { Width = 30, Resizable = DataGridViewTriState.False });
        int[] widths = { 0, 170, 52, 190, 110, 96, 0 };
        for (int i = FileColumn; i <= DetailColumn; i++)
            Columns.Add(new DataGridViewTextBoxColumn
            {
                ReadOnly = true,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                Width = widths[i],
                AutoSizeMode = i == DetailColumn ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                MinimumWidth = i == DetailColumn ? 120 : 30,
            });
        RowTemplate.Height = 24;
    }

    /// <summary>The rows shown.</summary>
    public IReadOnlyList<ResultRow> Shown => rows;

    /// <summary>
    /// Shows the outcomes of a run, with nothing ticked: file by file, and in a file mesh by mesh, with the checks in
    /// their usual order (the order is stable, so it stays as the checks gave it within a mesh).
    /// </summary>
    public void ShowOutcomes(IEnumerable<ResultsJson.FileOutcome> outcomes)
    {
        rows.Clear();
        foreach (var o in outcomes)
        {
            if (o.ReadError != null)
                rows.Add(new ResultRow(o.File, null, o.ReadError));
            else
                rows.AddRange(o.Results.OrderBy(r => r.Mesh).Select(r => new ResultRow(o.File, r, null)));
        }
        ticked = new bool[rows.Count];
        RowCount = 0;
        RowCount = rows.Count;
        ClearSelection();
        Invalidate();
        TicksChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sets the column headers, and the cell text from now on, in a language.</summary>
    public void Localize(CultureInfo language)
    {
        culture = language;
        for (int i = 0; i < Columns.Count; i++)
            Columns[i].HeaderText = HeaderKeys[i].Length == 0 ? "" : Strings.Get(HeaderKeys[i], culture);
        Invalidate();
    }

    /// <summary>Whether a row can be ticked: a result that isn't Info.</summary>
    public bool CanTick(int row) => rows[row].Result is { } r && Selection.CanTick(r);

    public bool IsTicked(int row) => ticked[row];

    /// <summary>Ticks a row, or unticks it; a row that can't be ticked stays as it is. Returns whether it changed.</summary>
    public bool SetTicked(int row, bool value)
    {
        if (!CanTick(row) || ticked[row] == value)
            return false;
        ticked[row] = value;
        InvalidateCell(TickColumn, row);
        TicksChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Replaces the ticks with the rows a select button's rule ticks.</summary>
    public void Tick(SelectionRule rule)
    {
        for (int i = 0; i < rows.Count; i++)
            ticked[i] = rows[i].Result is { } r && Selection.CanTick(r) && rule.Ticks(r);
        Invalidate();
        TicksChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The ticked results.</summary>
    public IEnumerable<CheckResult> TickedResults =>
        Enumerable.Range(0, rows.Count).Where(i => ticked[i]).Select(i => rows[i].Result!);

    protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
    {
        var row = rows[e.RowIndex];
        var r = row.Result;
        e.Value = e.ColumnIndex switch
        {
            TickColumn => ticked[e.RowIndex],
            FileColumn => row.File,
            MeshColumn => r?.Mesh.ToString(CultureInfo.InvariantCulture) ?? "",
            CheckColumn => r is null ? "" : Strings.CheckName(r.CheckId, culture),
            ResultColumn => r is null ? "" : Strings.VerdictName(r.Verdict, culture),
            ConfidenceColumn => Strings.ConfidenceName(r?.Confidence, culture),
            _ => r is null
                ? Strings.Fill(Strings.Get("cli.read_error", culture), new Dictionary<string, object> { ["message"] = row.ReadError ?? "" })
                : Strings.Detail(r, culture),
        };
        base.OnCellValueNeeded(e);
    }

    protected override void OnCellValuePushed(DataGridViewCellValueEventArgs e)
    {
        if (e.ColumnIndex == TickColumn)
            SetTicked(e.RowIndex, e.Value is true);
        base.OnCellValuePushed(e);
    }

    protected override void OnCellBeginEdit(DataGridViewCellCancelEventArgs e)
    {
        if (e.ColumnIndex != TickColumn || !CanTick(e.RowIndex))
            e.Cancel = true;
        base.OnCellBeginEdit(e);
    }

    protected override void OnCurrentCellDirtyStateChanged(EventArgs e)
    {
        // A click on a tick box commits at once, so the tick count follows the click.
        if (IsCurrentCellDirty)
            CommitEdit(DataGridViewDataErrorContexts.Commit);
        base.OnCurrentCellDirtyStateChanged(e);
    }

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (e.Handled || e.RowIndex < 0 || e.RowIndex >= rows.Count || e.Graphics is null)
            return;
        var r = rows[e.RowIndex].Result;
        if (e.ColumnIndex == TickColumn && !CanTick(e.RowIndex))
            Background(e);
        else if (e.ColumnIndex == ResultColumn && r != null)
            PaintTag(e, Tags.ForVerdict(r.Verdict), Strings.VerdictName(r.Verdict, culture));
        else if (e.ColumnIndex == ConfidenceColumn && r?.Confidence is { } c)
            PaintTag(e, Tags.ForConfidence(c), Strings.ConfidenceName(c, culture));
        else if (e.ColumnIndex == ConfidenceColumn)
            Background(e);
    }

    static void Background(DataGridViewCellPaintingEventArgs e)
    {
        e.PaintBackground(e.CellBounds, true);
        e.Handled = true;
    }

    static void PaintTag(DataGridViewCellPaintingEventArgs e, (Color Back, Color Fore) colours, string text)
    {
        e.PaintBackground(e.CellBounds, true);
        var g = e.Graphics!;
        var font = e.CellStyle?.Font ?? Control.DefaultFont;
        var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
        int padX = Math.Max(6, font.Height / 2), padY = Math.Max(2, font.Height / 8);
        int width = Math.Min(size.Width + 2 * padX, e.CellBounds.Width - 8);
        int height = Math.Min(size.Height + 2 * padY, e.CellBounds.Height - 4);
        var tag = new Rectangle(e.CellBounds.X + 4, e.CellBounds.Y + (e.CellBounds.Height - height) / 2, width, height);
        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(colours.Back))
            g.FillRoundedRectangle(brush, tag, new Size(height / 2, height / 2));
        g.SmoothingMode = oldMode;
        TextRenderer.DrawText(g, text, font, tag, colours.Fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        e.Handled = true;
    }
}
