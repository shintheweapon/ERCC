using System.Windows.Controls;

namespace ERConventionChecker.Gui;

/// <summary>
/// The cells' panel of a result list's rows: WPF's own, except that it doesn't scroll the list sideways to bring a cell
/// into view (review round 3). When the arrow keys move to another row, the grid makes a cell of it the current one and
/// asks the row's cells panel to bring that cell into view (DataGrid's ScrollCellIntoView, then
/// DataGridCellsPanel.BringIndexIntoView, which sets the list's sideways offset; dotnet/wpf release/9.0). Since the
/// columns fit their text, a Detail cell can be wider than the list, and the list moved to its far right. The grid
/// still brings the row into view up or down first. Every column's cells are built (the grid doesn't virtualize
/// columns here), so there is nothing to build for the cell either. A click takes another path (ResultList's
/// OnCellBringIntoView).
/// </summary>
sealed class SteadyCellsPanel : DataGridCellsPanel
{
    protected override void BringIndexIntoView(int index)
    {
    }
}
