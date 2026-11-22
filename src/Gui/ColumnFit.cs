using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ERConventionChecker.Gui;

/// <summary>
/// Fits a result list's text columns to their text (review round 3). Mesh index and Check are as wide as their longest
/// text, or their first width when that is wider. Detail still fills the rest, and is at least as wide as its longest
/// text, so the list scrolls sideways when the columns don't fit (a star column keeps its minimum width past the list's
/// width; WPF's DataGridColumnCollection). Every row counts, those the filters hide and those of closed files too, so the
/// widths don't change while filtering or scrolling. Only the longest texts by character count are measured: the game's
/// own files give about 58,000 rows. Mesh index and Check can't be narrowed by hand below their text; Detail's text and
/// the cells' ellipsis stay as before.
/// </summary>
static class ColumnFit
{
    /// <summary>How many of a column's longest texts, by character count, are measured.</summary>
    const int Measured = 200;

    /// <summary>
    /// A cell's room around its text: the text's margin (6 on each side, <c>CellText</c> in ResultList.xaml), and the 1 px
    /// border Fluent draws on each side of a focused cell (its <c>DefaultDataGridCellStyle</c> has no padding).
    /// </summary>
    const double CellRoom = 6 + 6 + 1 + 1;

    /// <summary>What a source image's Check text needs more: <c>CheckText</c>'s left margin on its rows is 24, not 6.</summary>
    const double SourceIndent = 24 - 6;

    const int MeshColumn = 1, CheckColumn = 2, DetailColumn = 5;

    /// <summary>Each grid's first widths (Mesh index, Check) and Detail's first minimum width, as the XAML sets them.</summary>
    static readonly ConditionalWeakTable<DataGrid, double[]> firstWidths = new();

    /// <summary>Sets the widths for these entries (headers and source lines have no cells, so they don't count).</summary>
    public static void Apply(DataGrid grid, IEnumerable<RowView> entries)
    {
        var columns = grid.Columns;
        var first = firstWidths.GetValue(grid, g =>
            new[] { g.Columns[MeshColumn].Width.Value, g.Columns[CheckColumn].Width.Value, g.Columns[DetailColumn].MinWidth });
        var rows = entries.Where(e => !e.IsHeader && !e.IsSourceLine).ToList();
        var measure = new Measure(grid);
        double mesh = measure.Longest(rows.Select(r => r.Mesh));
        double check = Math.Max(measure.Longest(rows.Where(r => !r.IsSourceRow).Select(r => r.CheckText)),
            measure.Longest(rows.Where(r => r.IsSourceRow).Select(r => r.CheckText)) is > 0 and var indented ? indented + SourceIndent : 0);
        double detail = measure.Longest(rows.Select(r => r.Detail));
        // Mesh index and Check take the width as their minimum too: the grid narrows a sized column to its minimum to
        // make room for a star column's minimum.
        foreach (var (column, width) in new[] { (columns[MeshColumn], Math.Max(first[0], Math.Ceiling(mesh + CellRoom))),
                     (columns[CheckColumn], Math.Max(first[1], Math.Ceiling(check + CellRoom))) })
        {
            column.MinWidth = width;
            column.Width = width;
        }
        columns[DetailColumn].MinWidth = Math.Max(first[2], Math.Ceiling(detail + CellRoom));
    }

    /// <summary>Text widths in the grid's font, which the cells' text takes.</summary>
    sealed class Measure(DataGrid grid)
    {
        readonly Typeface typeface = new(grid.FontFamily, grid.FontStyle, grid.FontWeight, grid.FontStretch);
        readonly double size = grid.FontSize;
        readonly double pixelsPerDip = VisualTreeHelper.GetDpi(grid).PixelsPerDip;

        /// <summary>The widest of the longest texts by character count, in DIPs; 0 with none.</summary>
        public double Longest(IEnumerable<string> texts)
        {
            double widest = 0;
            foreach (var text in texts.Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(t => t.Length).Take(Measured))
                widest = Math.Max(widest, new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size,
                    Brushes.Black, pixelsPerDip).WidthIncludingTrailingWhitespace);
            return widest;
        }
    }
}
