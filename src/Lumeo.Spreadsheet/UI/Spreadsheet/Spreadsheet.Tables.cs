using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Microsoft.AspNetCore.Components;

namespace Lumeo;

// Tables and filters.
//
// A table is a SheetTable in Worksheet.Tables: a range whose first row is the heading row. This file plugs the feature into the
// extension points of Spreadsheet.Extensions.cs and holds its public API:
//   CellClassContributors  the heading and banded-row classes
//   CellDecorators         the filter button on each heading (SpreadsheetTableFilterButton)
//   HiddenRowPredicates    the rows the filters hide
//   KeyHandlers            Alt+ArrowDown on a heading opens its filter
//   MenuItemSources        "Insert table", "Remove table", "Clear filters"
//   ToolbarItems           the table button
//   AfterCommandHandlers   filters are evaluated again after every change
//
// Filters stay live: the rows a table hides are worked out from the cells as they are NOW, after every command (typing, paste,
// undo, a sort). A row edited so that it no longer passes disappears at once. Excel keeps such a row on screen until the filter is
// reapplied; here the filter always shows what it says, and the active cell moves to the nearest visible row.
public partial class Spreadsheet
{
    // ── Parameters ────────────────────────────────────────────────────────────────────────

    /// <summary>Gets or sets the comparisons offered by table filters, in the order listed. <c>null</c> (the default) offers comparisons suited to each column: text comparisons such as "contains", or number comparisons such as "is greater than" for columns of numbers.</summary>
    [Parameter] public IReadOnlyList<FilterOperator>? FilterOperators { get; set; }

    /// <summary>Gets or sets whether table filters offer conditions, such as "is greater than 100". Defaults to <c>true</c>.</summary>
    [Parameter] public bool ShowFilterConditions { get; set; } = true;

    /// <summary>Gets or sets whether table filters list the column's values, with a checkbox for each. Defaults to <c>true</c>.</summary>
    [Parameter] public bool ShowFilterValues { get; set; } = true;

    // ── Registration ──────────────────────────────────────────────────────────────────────

    partial void RegisterTablesFeature()
    {
        CellClassContributors.Add(TableCellClass);
        CellDecorators.Add(TableCellDecorator);
        HiddenRowPredicates.Add(IsTableRowHidden);
        KeyHandlers.Add(TableKeyAsync);
        MenuItemSources.Add(TableMenuItems);
        ToolbarItems.Add(new SpreadsheetToolbarItem("insert", 100, TableToolbarButton));
        AfterCommandHandlers.Add(TableAfterCommandAsync);
    }

    // ── The tables of the sheet being shown ───────────────────────────────────────────────

    private readonly record struct TableView(SheetTable Table, TableBounds Bounds);

    // the parsed ranges: cheap, so they are read again whenever the grid is drawn again
    private Worksheet? _tvSheet;
    private int _tvVersion = -1;
    private List<TableView> _tvTables = new();

    // the rows the filters hide and the banded rows: costlier, so they are read again only when the data may have changed
    private Worksheet? _thSheet;
    private int _thStamp = -1;
    private int _tablesStamp;
    private HashSet<int> _thHidden = new();
    private HashSet<int> _thBanded = new();
    private HashSet<int>? _thLastApplied;
    private Worksheet? _thLastAppliedSheet;

    /// <summary>
    /// A table's range read from the model, kept inside the grid (<see cref="Rows"/> x <see cref="Columns"/>): stored data can declare
    /// <c>A1:XFD1048576</c>, and everything the filters do loops over the table. False when the table starts outside the grid.
    /// </summary>
    internal bool TryTableBounds(SheetTable table, out TableBounds bounds)
    {
        bounds = default;
        if (!TableBounds.TryParse(table.Range, out var b) || b.R1 >= RowCount || b.C1 >= ColCount) return false;
        bounds = b with { R2 = Math.Min(b.R2, RowCount - 1), C2 = Math.Min(b.C2, ColCount - 1) };
        return true;
    }

    /// <summary>Whether the table's (clamped) area is small enough for filtering, sorting and listing values (<see cref="MaxOperationCells"/>).</summary>
    private static bool TableWithinCap(TableBounds b) => (long)(b.R2 - b.R1 + 1) * b.Columns <= MaxOperationCells;

    /// <summary>The most values a filter popover lists; the rest are counted, not rendered.</summary>
    internal const int MaxFilterValues = 1000;

    private List<TableView> TablesOfSheet()
    {
        var sheet = ActiveSheet;
        if (ReferenceEquals(_tvSheet, sheet) && _tvVersion == GridVersion) return _tvTables;
        var list = new List<TableView>(sheet.Tables.Count);
        foreach (var t in sheet.Tables)
            if (TryTableBounds(t, out var b)) list.Add(new TableView(t, b));
        _tvSheet = sheet;
        _tvVersion = GridVersion;
        _tvTables = list;
        return list;
    }

    private bool TryTableAt(int row, int col, out TableView view)
    {
        var tables = TablesOfSheet();
        for (var i = 0; i < tables.Count; i++)
            if (tables[i].Bounds.Contains(row, col)) { view = tables[i]; return true; }
        view = default;
        return false;
    }

    private HashSet<int> ComputeHidden(out HashSet<int> banded)
    {
        var hidden = new HashSet<int>();
        banded = new HashSet<int>();
        var culture = CultureInfo.CurrentCulture;
        foreach (var (table, b) in TablesOfSheet())
        {
            if (!TableWithinCap(b)) continue;   // too large to filter: shown as it is, and refused when someone tries
            var rows = TableEdits.HiddenRows(table, b, (r, c) => Calc.GetValue(_active, r, c), (r, c) => Calc.GetDisplayText(_active, r, c, culture));
            hidden.UnionWith(rows);
            // banding follows what is on screen: the second visible data row is the first banded one
            var ordinal = 0;
            for (var r = b.FirstDataRow; r <= b.R2; r++)
            {
                if (rows.Contains(r)) continue;
                if (ordinal++ % 2 == 1) banded.Add(r);
            }
        }
        return hidden;
    }

    private void EnsureHidden()
    {
        var sheet = ActiveSheet;
        if (ReferenceEquals(_thSheet, sheet) && _thStamp == _tablesStamp) return;
        _thHidden = ComputeHidden(out var banded);
        _thBanded = banded;
        _thSheet = sheet;
        _thStamp = _tablesStamp;
    }

    /// <summary>Whether a table of the sheet being shown hides the row (0-based).</summary>
    private bool IsTableRowHidden(int row)
    {
        EnsureHidden();
        return _thHidden.Count > 0 && _thHidden.Contains(row);
    }

    /// <summary>The tables of the sheet being shown, for the filter parts.</summary>
    internal IReadOnlyList<SheetTable> TablesOfActiveSheet() => ActiveSheet.Tables;

    /// <summary>Called by <see cref="Refresh"/> and the commands: the cells changed, so what the filters hide is worked out again.</summary>
    internal void MarkTablesChanged() => _tablesStamp++;

    // ── Rendering ─────────────────────────────────────────────────────────────────────────

    private string? TableCellClass(int row, int col)
    {
        if (!TryTableAt(row, col, out var v)) return null;
        // the cell that hosts an open popover rises above the sticky headings and the active cell's own stacking context
        if (row == v.Bounds.R1) return IsTableFilterOpen(v.Table, col - v.Bounds.C1) ? "ss-thead ss-tfopen" : "ss-thead";
        EnsureHidden();
        return _thBanded.Contains(row) ? "ss-tcell ss-tband" : "ss-tcell";
    }

    private RenderFragment? TableCellDecorator(int row, int col)
    {
        if (!TryTableAt(row, col, out var v) || row != v.Bounds.R1) return null;
        var table = v.Table;
        var offset = col - v.Bounds.C1;
        return b =>
        {
            b.OpenComponent<SpreadsheetTableFilterButton>(0);
            b.AddAttribute(1, nameof(SpreadsheetTableFilterButton.Owner), this);
            b.AddAttribute(2, nameof(SpreadsheetTableFilterButton.Table), table);
            b.AddAttribute(3, nameof(SpreadsheetTableFilterButton.Offset), offset);
            b.CloseComponent();
        };
    }

    private void TableToolbarButton(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder b)
    {
        b.OpenComponent<SpreadsheetTableToolbarButton>(0);
        b.AddAttribute(1, nameof(SpreadsheetTableToolbarButton.Owner), this);
        b.CloseComponent();
    }

    // ── The filter popover ────────────────────────────────────────────────────────────────

    private (SheetTable Table, int Offset)? _openFilter;

    internal bool IsTableFilterOpen(SheetTable table, int offset) => _openFilter is { } o && ReferenceEquals(o.Table, table) && o.Offset == offset;

    internal void SetTableFilterOpen(SheetTable table, int offset, bool open)
    {
        if (open)
        {
            if (ReadOnly) return;
            _openFilter = (table, offset);
        }
        else if (IsTableFilterOpen(table, offset)) _openFilter = null;
        else return;
        _ = RefreshAsync();   // the heading cell's class follows the popover
    }

    /// <summary>The text of a table's heading cell for a column offset, or "Column N" when it is blank.</summary>
    internal string TableHeading(SheetTable table, int offset)
    {
        if (!TryTableBounds(table, out var b)) return "";
        var text = Calc.GetDisplayText(_active, b.R1, b.C1 + offset, CultureInfo.CurrentCulture);
        return string.IsNullOrWhiteSpace(text) ? L["Spreadsheet.ColumnN", offset + 1] : text;
    }

    internal bool IsTableColumnFiltered(SheetTable table, int offset) => TableEdits.IsFiltered(table, offset);

    /// <summary>The distinct values of a column of a table, for the filter's checkbox list.</summary>
    internal List<TableEdits.FilterValue> TableColumnValues(SheetTable table, int offset)
    {
        if (!TryTableBounds(table, out var b) || offset < 0 || offset >= b.Columns || !TableWithinCap(b)) return new();
        var culture = CultureInfo.CurrentCulture;
        return TableEdits.DistinctValues(b, offset, (r, c) => Calc.GetValue(_active, r, c), (r, c) => Calc.GetDisplayText(_active, r, c, culture));
    }

    internal bool IsTableColumnNumeric(SheetTable table, int offset) =>
        TryTableBounds(table, out var b) && offset >= 0 && offset < b.Columns && TableWithinCap(b)
        && TableEdits.IsNumericColumn(b, offset, (r, c) => Calc.GetValue(_active, r, c));

    /// <summary>The comparisons a table filter offers for a column: the <see cref="FilterOperators"/> when set, otherwise text or number comparisons to suit the column.</summary>
    internal IReadOnlyList<FilterOperator> OperatorsForTableColumn(SheetTable table, int offset)
    {
        if (FilterOperators is { Count: > 0 } custom) return custom;
        return IsTableColumnNumeric(table, offset) ? NumberOperators : TextOperators;
    }

    internal static readonly FilterOperator[] TextOperators =
    {
        FilterOperator.Contains, FilterOperator.NotContains, FilterOperator.Equals, FilterOperator.NotEquals,
        FilterOperator.StartsWith, FilterOperator.EndsWith, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty,
    };

    internal static readonly FilterOperator[] NumberOperators =
    {
        FilterOperator.Equals, FilterOperator.NotEquals, FilterOperator.GreaterThan, FilterOperator.GreaterThanOrEqual,
        FilterOperator.LessThan, FilterOperator.LessThanOrEqual, FilterOperator.Between, FilterOperator.IsEmpty, FilterOperator.IsNotEmpty,
    };

    /// <summary>Applies a column's filter as one undoable step. <paramref name="keep"/> is the values that stay (<c>null</c> keeps all of them).</summary>
    internal async Task ApplyTableFilterAsync(SheetTable table, int offset, ColumnFilter? condition, IEnumerable<string>? keep)
    {
        SetTableFilterOpen(table, offset, false);
        if (ReadOnly) { await RefreshAsync(); return; }
        var index = _active;
        if (!ActiveSheet.Tables.Contains(table)) { await RefreshAsync(); return; }
        if (!TryTableBounds(table, out var area) || !WithinCap((long)(area.R2 - area.R1 + 1) * area.Columns)) { await RefreshAsync(); return; }
        var command = TableFilterCommand.ForColumn(index, table, offset, condition, keep);
        await ExecuteAsync(command);
        AnnounceRowsShown(table);
        _focusGrid = true;
        await CompleteInteractionAsync();
        await RefreshAsync();
    }

    /// <summary>Removes every condition and value list of a table, as one undoable step.</summary>
    internal async Task ClearTableFiltersAsync(SheetTable table)
    {
        if (ReadOnly || !ActiveSheet.Tables.Contains(table) || !TableEdits.HasAnyFilter(table)) return;
        await ExecuteAsync(TableFilterCommand.ClearAll(_active, table));
        AnnounceRowsShown(table);
        await CompleteInteractionAsync();
    }

    private void AnnounceRowsShown(SheetTable table)
    {
        if (!TryTableBounds(table, out var b)) return;
        var culture = CultureInfo.CurrentCulture;
        var hidden = TableEdits.HiddenRows(table, b, (r, c) => Calc.GetValue(_active, r, c), (r, c) => Calc.GetDisplayText(_active, r, c, culture)).Count;
        Announce(L["Spreadsheet.RowsShown", b.DataRows - hidden, b.DataRows]);
    }

    /// <summary>Sorts the data rows of a table by one of its columns (cells, formulas and formatting move with their row), as one undoable step.</summary>
    internal async Task SortTableAsync(SheetTable table, int offset, bool ascending)
    {
        SetTableFilterOpen(table, offset, false);
        if (ReadOnly || !ActiveSheet.Tables.Contains(table) || !TryTableBounds(table, out var b) || offset < 0 || offset >= b.Columns)
        {
            await RefreshAsync();
            return;
        }
        if (!WithinCap((long)(b.R2 - b.R1 + 1) * b.Columns)) { await RefreshAsync(); return; }
        var index = _active;
        var order = TableEdits.SortOrder(b, offset, ascending, (r, c) => Calc.GetValue(index, r, c), IsRowHidden);
        if (!TableEdits.IsIdentity(b, order))
            await ExecuteAsync(new EditUndoCommand(index, () => TableEdits.SortRows(Sheets, index, b, order)));
        Announce(L[ascending ? "Spreadsheet.TableSortedAscending" : "Spreadsheet.TableSortedDescending", TableHeading(table, offset)]);
        _focusGrid = true;
        await CompleteInteractionAsync();
        await RefreshAsync();
    }

    // ── After every change ────────────────────────────────────────────────────────────────

    private async Task TableAfterCommandAsync(ISpreadsheetCommand command)
    {
        _tablesStamp++;
        var before = ReferenceEquals(_thLastAppliedSheet, ActiveSheet) ? _thLastApplied : null;
        EnsureHidden();
        // Only a change in the hidden rows (or the first time) has to redo the layout.
        var changed = before is null ? _thHidden.Count > 0 : !before.SetEquals(_thHidden);
        _thLastApplied = new HashSet<int>(_thHidden);
        _thLastAppliedSheet = ActiveSheet;
        if (!changed) return;
        if (IsRowHidden(_ar))
        {
            var near = NextVisibleRow(_ar, -1);
            if (near < 0) near = NextVisibleRow(_ar, 1);
            if (near >= 0) SetSelection(near, _ac, near, _ac, near, _ac);
        }
        InvalidateLayout();
        await RefreshAsync();
    }

    // ── Keys ──────────────────────────────────────────────────────────────────────────────

    private async Task<bool> TableKeyAsync(SpreadsheetKeyEvent e)
    {
        if (e.Editing || e.Key != "ArrowDown" || !e.Alt || e.Ctrl || e.Meta || ReadOnly) return false;
        if (!TryTableAt(_ar, _ac, out var v) || _ar != v.Bounds.R1) return false;
        _openFilter = (v.Table, _ac - v.Bounds.C1);
        await RefreshAsync();
        return true;
    }

    // ── Menu and toolbar ──────────────────────────────────────────────────────────────────

    private IEnumerable<SpreadsheetMenuItem> TableMenuItems()
    {
        if (ReadOnly) yield break;      // read only: the menu offers Copy only (the table button of the toolbar is disabled)
        yield return new SpreadsheetMenuItem(L["Spreadsheet.InsertTable"], OpenInsertTableDialogAsync, Group: "table", Order: 700);
        if (TryTableAt(_ar, _ac, out var v))
        {
            var table = v.Table;
            if (TableEdits.HasAnyFilter(table))
                yield return new SpreadsheetMenuItem(L["Spreadsheet.ClearTableFilters"], () => ClearTableFiltersAsync(table), Group: "table", Order: 701);
            yield return new SpreadsheetMenuItem(L["Spreadsheet.RemoveTable"], () => { RemoveTable(table); return Task.CompletedTask; }, Group: "table", Order: 702);
        }
    }

    // ── Insert table ──────────────────────────────────────────────────────────────────────

    /// <summary>What the "Insert table" dialog edits.</summary>
    internal sealed class TableInsertState
    {
        public string Range { get; init; } = "";
        public bool HasHeaders { get; set; } = true;
    }

    /// <summary>The range "Insert table" would use: the selection, or for a single cell the block of data around it.</summary>
    internal string? RangeForNewTable()
    {
        var (r1, c1, r2, c2) = Selection;
        if (r1 == r2 && c1 == c2)
        {
            var cells = ActiveSheet.Cells;
            var b = TableEdits.CurrentRegion((r, c) => cells.TryGetValue(CellAddress.Format(r, c), out var cell) && !string.IsNullOrEmpty(cell.Value), r1, c1, RowCount, ColCount);
            (r1, c1, r2, c2) = (b.R1, b.C1, b.R2, b.C2);
        }
        return CellAddress.FormatRange(r1, c1, r2, c2);
    }

    /// <summary>Asks for the range and whether it has headings, then makes the selection a table. Called by the toolbar button and the menu entry.</summary>
    internal async Task OpenInsertTableDialogAsync()
    {
        if (ReadOnly) return;
        var range = RangeForNewTable();
        // As in Excel the dialog opens for any range, an empty single cell included (it is a table of one cell, and without headers
        // gets a Column1 heading above it). Only a range that cannot be read is refused.
        if (range is null || !TableBounds.TryParse(range, out var b))
        {
            Announce(L["Spreadsheet.TableNeedsRange"]);
            await RefreshAsync();
            return;
        }
        if (TablesOfSheet().Any(t => t.Bounds.Overlaps(b)))
        {
            Announce(L["Spreadsheet.TableOverlaps"]);
            await RefreshAsync();
            return;
        }
        // Excel ticks "My table has headers" only when the first row holds something.
        var firstRowFilled = false;
        for (var c = b.C1; c <= b.C2 && !firstRowFilled; c++)
            firstRowFilled = !string.IsNullOrWhiteSpace(ActiveSheet.Cells.GetValueOrDefault(CellAddress.Format(b.R1, c))?.Value);
        var state = new TableInsertState { Range = range, HasHeaders = firstRowFilled };
        await OpenDialogAsync(new SpreadsheetDialogModel(
            L["Spreadsheet.InsertTable"],
            L["Spreadsheet.InsertTableMessage", range],
            L["Spreadsheet.InsertTableConfirm"],
            L["Spreadsheet.Cancel"],
            async () => { await AddTableAsync(state.Range, state.HasHeaders); await CompleteInteractionAsync(); },
            ReturnFocusId: GridId,
            Body: builder =>
            {
                builder.OpenComponent<SpreadsheetTableInsertBody>(0);
                builder.AddAttribute(1, nameof(SpreadsheetTableInsertBody.Range), state.Range);
                builder.AddAttribute(2, nameof(SpreadsheetTableInsertBody.HasHeaders), state.HasHeaders);
                builder.AddAttribute(3, nameof(SpreadsheetTableInsertBody.HasHeadersChanged), EventCallback.Factory.Create<bool>(this, on => state.HasHeaders = on));
                builder.CloseComponent();
            }));
    }

    // ── Public API ────────────────────────────────────────────────────────────────────────

    /// <summary>Turns a range of the sheet being shown into a table, with a heading row, banded rows, and a filter on each column. Without headings, a row is inserted above the range for them, named <c>Column1</c>, <c>Column2</c>, and so on.</summary>
    /// <param name="range">The range, such as <c>A1:D20</c>.</param>
    /// <param name="hasHeaders">Whether the first row of the range holds the column headings.</param>
    /// <returns>The new table, or <c>null</c> if the range is invalid or overlaps another table (or the spreadsheet is read-only).</returns>
    public async Task<SheetTable?> AddTableAsync(string range, bool hasHeaders = true)
    {
        EnsureWorkbook();
        if (ReadOnly || !TableBounds.TryParse(range, out var b) || b.R2 >= RowCount || b.C2 >= ColCount) return null;
        if (ActiveSheet.Tables.Any(t => TryTableBounds(t, out var o) && o.Overlaps(b))) return null;
        CancelEditSilently();
        var command = new AddTableCommand(Sheets, _active, b, insertHeading: !hasHeaders);
        await ExecuteAsync(command);
        Announce(L["Spreadsheet.TableAdded", command.Table.Range]);
        _focusGrid = true;
        await CompleteInteractionAsync();
        return command.Table;
    }

    /// <summary>Turns a table back into plain cells, keeping their contents, and shows every row hidden by its filters. The change can be undone.</summary>
    /// <param name="table">The table on the sheet being shown.</param>
    /// <returns><c>true</c> when the table was removed.</returns>
    public bool RemoveTable(SheetTable table)
    {
        if (ReadOnly || table is null || !ActiveSheet.Tables.Contains(table)) return false;
        _openFilter = null;
        var command = new RemoveTableCommand(Sheets, _active, table);
        _ = RemoveTableCoreAsync(command);
        return true;
    }

    private async Task RemoveTableCoreAsync(RemoveTableCommand command)
    {
        await ExecuteAsync(command);
        Announce(L["Spreadsheet.TableRemoved"]);
        await CompleteInteractionAsync();
    }
}
