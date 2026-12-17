using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lumeo;

// Structure: the context menu, inserting and deleting rows and columns, sorting, and freezing panes.
// (Resizing and fitting columns and rows is in Spreadsheet.Resize.cs.)
//
// Every change is a command on the history, so Ctrl+Z undoes it. The engine does the work (StructuralEdits): formulas on
// every sheet follow the moved cells and a formula that loses its cell shows #REF!. Under ReadOnly the menu offers Copy only
// and the methods do nothing.
public partial class Spreadsheet
{
    internal SpreadsheetStructureInterop StructureInterop { get; private set; } = default!;

    /// <summary>The component that draws the context menu; set by the host while it is mounted.</summary>
    internal SpreadsheetStructureHost? MenuHost { get; set; }

    partial void RegisterStructureFeature()
    {
        StructureInterop = new SpreadsheetStructureInterop(JS);
        KeyHandlers.Add(StructureKeyAsync);
        MenuItemSources.Add(StructureMenuItems);
        ToolbarItems.Add(new SpreadsheetToolbarItem("panes", 100, FreezeMenuFragment));
        ColumnHeaderExtras.Add(c => ReadOnly ? null : ColumnHandle);
        RowHeaderExtras.Add(r => ReadOnly ? null : RowHandle);
        AfterCommandHandlers.Add(AfterStructureCommandAsync);
    }

    private RenderFragment FreezeMenuFragment => b =>
    {
        b.OpenComponent<SpreadsheetFreezeMenu>(0);
        b.AddAttribute(1, nameof(SpreadsheetFreezeMenu.Owner), this);
        b.CloseComponent();
    };

    // ── Keys ──────────────────────────────────────────────────────────────────────────────

    private async Task<bool> StructureKeyAsync(SpreadsheetKeyEvent e)
    {
        if (e.Editing) return false;
        var opensMenu = e.Key == "ContextMenu" || (e.Key == "F10" && e.Shift && !e.Ctrl && !e.Alt);
        if (!opensMenu) return false;
        await OpenContextMenuFromKeyboardAsync();
        return true;
    }

    // ── Context menu ──────────────────────────────────────────────────────────────────────

    /// <summary>Opens the context menu at a point of the window (right-click, long press).</summary>
    internal async Task OpenContextMenuAtAsync(double x, double y)
    {
        if (_editing || MenuHost is null) return;
        await MenuHost.OpenAtAsync(x, y);
    }

    /// <summary>Opens the context menu just under the active cell (Shift+F10, the Menu key).</summary>
    internal async Task OpenContextMenuFromKeyboardAsync()
    {
        if (_editing || MenuHost is null) return;
        ScrollCellIntoView(_ar, _ac);
        var anchor = await StructureInterop.ActiveCellAnchorAsync(_scroll);
        await MenuHost.OpenAtAsync(anchor is { Length: 2 } ? anchor[0] : 8, anchor is { Length: 2 } ? anchor[1] : 8);
    }

    private IEnumerable<SpreadsheetMenuItem> StructureMenuItems()
    {
        var ctrl = L["Spreadsheet.KeyCtrl"];
        var ro = ReadOnly;
        var rowOps = !FullColumnSelection;      // whole columns are selected: rows cannot be inserted or deleted "around" them
        var colOps = !FullRowSelection;

        if (!ro) yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuCut"], () => CopySelectionAsync(cut: true), ctrl + "+X", false, "clipboard", 100);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuCopy"], () => CopySelectionAsync(cut: false), ctrl + "+C", false, "clipboard", 110);
        if (ro) yield break;
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuPaste"], PasteFromMenuAsync, ctrl + "+V", false, "clipboard", 120);

        var (r1, c1, r2, c2) = Selection;
        var rows = r2 - r1 + 1;
        var cols = c2 - c1 + 1;
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuInsertRowAbove"], () => InsertRowsAsync(r1, rows), null, !rowOps, "insert", 200);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuInsertRowBelow"], () => InsertRowsAsync(r2 + 1, rows), null, !rowOps, "insert", 210);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuInsertColumnBefore"], () => InsertColumnsAsync(c1, cols), null, !colOps, "insert", 220);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuInsertColumnAfter"], () => InsertColumnsAsync(c2 + 1, cols), null, !colOps, "insert", 230);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuDeleteRows"], () => DeleteRowsAsync(r1, rows), null, !rowOps, "delete", 300);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuDeleteColumns"], () => DeleteColumnsAsync(c1, cols), null, !colOps, "delete", 310);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuSortAscending"], () => SortAsync(false), null, false, "sort", 400);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuSortDescending"], () => SortAsync(true), null, false, "sort", 410);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuClear"], ClearSelectionAsync, "Del", false, "clear", 500);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuWidenColumn"], () => NudgeColumnsAsync(ColumnStep), null, false, "size", 600);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuNarrowColumn"], () => NudgeColumnsAsync(-ColumnStep), null, false, "size", 610);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuIncreaseRowHeight"], () => NudgeRowsAsync(RowStep), null, false, "size", 620);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuDecreaseRowHeight"], () => NudgeRowsAsync(-RowStep), null, false, "size", 630);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuFitColumn"], () => FitColumnsAsync(SelectedColumns()), null, false, "size", 640);
        yield return new SpreadsheetMenuItem(L["Spreadsheet.MenuFitRow"], () => FitRowsAsync(SelectedRows()), null, false, "size", 650);
    }

    /// <summary>
    /// Pastes what is on the system clipboard. The browser only lets a page read it after the person allowed that (or in a
    /// browser that asks on the spot). When it does not, nothing is pasted and a hint to use Ctrl+V is announced.
    /// </summary>
    internal async Task PasteFromMenuAsync()
    {
        if (ReadOnly) return;
        var text = await StructureInterop.ReadClipboardAsync();
        if (text is null)
        {
            AnnounceNow(L["Spreadsheet.PasteBlocked", L["Spreadsheet.KeyCtrl"] + "+V"]);
            return;
        }
        await PasteTextAsync(text);
    }

    // ── Insert and delete ─────────────────────────────────────────────────────────────────

    /// <summary>Inserts empty rows on the sheet being shown. Cells below move down, and formulas on every sheet follow them.</summary>
    /// <param name="row">The zero-based row before which the new rows are inserted.</param>
    /// <param name="count">How many rows to insert.</param>
    /// <returns>A task that completes once the rows are inserted.</returns>
    public Task InsertRowsAsync(int row, int count = 1) => EditAxisAsync(isRow: true, insert: true, row, count);

    /// <summary>Deletes rows on the sheet being shown. Cells below move up, and formulas that referred to a deleted cell show <c>#REF!</c>.</summary>
    /// <param name="row">The zero-based first row to delete.</param>
    /// <param name="count">How many rows to delete.</param>
    /// <returns>A task that completes once the rows are deleted.</returns>
    public Task DeleteRowsAsync(int row, int count = 1) => EditAxisAsync(isRow: true, insert: false, row, count);

    /// <summary>Inserts empty columns on the sheet being shown. Cells after them move along, and formulas on every sheet follow them.</summary>
    /// <param name="column">The zero-based column before which the new columns are inserted.</param>
    /// <param name="count">How many columns to insert.</param>
    /// <returns>A task that completes once the columns are inserted.</returns>
    public Task InsertColumnsAsync(int column, int count = 1) => EditAxisAsync(isRow: false, insert: true, column, count);

    /// <summary>Deletes columns on the sheet being shown. Cells after them move back, and formulas that referred to a deleted cell show <c>#REF!</c>.</summary>
    /// <param name="column">The zero-based first column to delete.</param>
    /// <param name="count">How many columns to delete.</param>
    /// <returns>A task that completes once the columns are deleted.</returns>
    public Task DeleteColumnsAsync(int column, int count = 1) => EditAxisAsync(isRow: false, insert: false, column, count);

    private async Task EditAxisAsync(bool isRow, bool insert, int at, int count)
    {
        if (ReadOnly || count < 1 || at < 0) return;
        var limit = isRow ? RowCount : ColCount;
        if (insert ? at > limit : at >= limit) return;
        if (!insert) count = Math.Min(count, limit - at);
        if (!WithinCap((long)count * (isRow ? ColCount : RowCount))) { await CompleteInteractionAsync(); return; }
        CancelEditSilently();

        var (sr1, sc1, sr2, sc2) = Selection;
        var sheets = Sheets;
        var index = _active;
        Func<EditUndo> edit = (isRow, insert) switch
        {
            (true, true) => () => StructuralEdits.InsertRows(sheets, index, at, count),
            (true, false) => () => StructuralEdits.DeleteRows(sheets, index, at, count),
            (false, true) => () => StructuralEdits.InsertColumns(sheets, index, at, count),
            _ => () => StructuralEdits.DeleteColumns(sheets, index, at, count),
        };
        var cmd = new StructureEditCommand(sheets, index, edit, isRow ? (r, _) => r >= at : (_, c) => c >= at);
        var next = Math.Min(at, limit - 1);
        if (isRow)
        {
            // an insert selects the new rows; a delete selects the row that took the place of the first deleted one
            cmd.SelectDo = insert ? (at, sc1, at + count - 1, sc2) : (next, sc1, next, sc2);
            cmd.SelectUndo = insert ? (sr1, sc1, sr2, sc2) : (at, sc1, at + count - 1, sc2);
        }
        else
        {
            cmd.SelectDo = insert ? (sr1, at, sr2, at + count - 1) : (sr1, next, sr2, next);
            cmd.SelectUndo = insert ? (sr1, sc1, sr2, sc2) : (sr1, at, sr2, at + count - 1);
        }
        await ExecuteAsync(cmd);
        var key = (isRow ? "Row" : "Column") + (insert ? "Inserted" : "Deleted");
        Announce(count == 1 ? L["Spreadsheet." + key] : L["Spreadsheet." + key.Replace("Row", "Rows").Replace("Column", "Columns"), count.ToString(CultureInfo.CurrentCulture)]);
        await CompleteInteractionAsync();
    }

    // ── Sort ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Sorts the rows in the selection by the active cell's column. With a single cell selected, the block of filled cells from A1 is
    /// sorted, leaving out a first row of headings. Empty cells go last either way, and formulas move with their rows.
    /// </summary>
    /// <param name="descending">Whether to sort largest first.</param>
    /// <returns>A task that completes once the rows are sorted.</returns>
    public async Task SortAsync(bool descending = false)
    {
        if (ReadOnly) return;
        CancelEditSilently();
        var (sr1, sc1, sr2, sc2) = Selection;
        int r1, r2, c1, c2;
        if (!IsMultiCell)
        {
            // one cell: the block of data that starts at A1 (filled cells that touch, as Excel's current region), its heading row left where it is
            if (!TryCurrentRegion(out r1, out c1, out r2, out c2) || _ac < c1 || _ac > c2) { Announce(L["Spreadsheet.NothingToSort"]); await CompleteInteractionAsync(); return; }
            if (r2 > r1 && FirstRowIsHeading(r1, c1, c2)) r1++;
        }
        else
        {
            var (usedRow, _) = UsedBounds();
            r1 = sr1; c1 = sc1; c2 = sc2;
            r2 = Math.Min(sr2, usedRow);        // a whole column selected sorts the part that has data
        }
        if (r2 <= r1) { Announce(L["Spreadsheet.NothingToSort"]); await CompleteInteractionAsync(); return; }
        if (!WithinCap((long)(r2 - r1 + 1) * (c2 - c1 + 1))) { await CompleteInteractionAsync(); return; }

        var key = Math.Clamp(_ac, c1, c2);
        var sheets = Sheets;
        var index = _active;
        var comparer = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        var (fr, fc, lr, lc) = (r1, c1, r2, c2);
        var cmd = new StructureEditCommand(sheets, index,
            () => StructuralEdits.SortRows(sheets, Calc, index, fr, lr, fc, lc, key, descending, comparer, IsRowHidden),
            (r, c) => r >= fr && r <= lr && c >= fc && c <= lc);
        await ExecuteAsync(cmd);
        Announce(L[descending ? "Spreadsheet.SortedDescending" : "Spreadsheet.SortedAscending", CellAddress.FormatRange(r1, c1, r2, c2), CellAddress.ColumnName(key)]);
        await CompleteInteractionAsync();
    }

    /// <summary>
    /// The bounds of the block of filled cells that starts at A1 (cells joined side to side or corner to corner, like Excel's current
    /// region) or, when A1 is empty, of the block under the active cell. <c>false</c> when there is no such block.
    /// </summary>
    private bool TryCurrentRegion(out int firstRow, out int firstCol, out int lastRow, out int lastCol)
    {
        firstRow = firstCol = int.MaxValue;
        lastRow = lastCol = -1;
        static long Key(int r, int c) => ((long)r << 20) | (uint)c;
        var filled = new HashSet<long>();
        foreach (var kv in ActiveSheet.Cells)
            if (!string.IsNullOrEmpty(kv.Value?.Value) && CellAddress.TryParse(kv.Key, out var r, out var c)) filled.Add(Key(r, c));
        var seed = filled.Contains(Key(0, 0)) ? (0, 0) : filled.Contains(Key(_ar, _ac)) ? (_ar, _ac) : (-1, -1);
        if (seed.Item1 < 0) return false;
        var seen = new HashSet<long> { Key(seed.Item1, seed.Item2) };
        var queue = new Queue<(int, int)>();
        queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            var (r, c) = queue.Dequeue();
            firstRow = Math.Min(firstRow, r); firstCol = Math.Min(firstCol, c);
            lastRow = Math.Max(lastRow, r); lastCol = Math.Max(lastCol, c);
            for (var dr = -1; dr <= 1; dr++)
                for (var dc = -1; dc <= 1; dc++)
                {
                    var (nr, nc) = (r + dr, c + dc);
                    if (nr < 0 || nc < 0 || !filled.Contains(Key(nr, nc)) || !seen.Add(Key(nr, nc))) continue;
                    queue.Enqueue((nr, nc));
                }
        }
        return true;
    }

    /// <summary>
    /// Whether the first row of the block is a row of headings, by Excel's rule of thumb: every filled cell in it is text, and under
    /// at least one of them the data is not text (a number) or the heading is bold where the data is not.
    /// </summary>
    private bool FirstRowIsHeading(int row, int c1, int c2)
    {
        var sheet = ActiveSheet;
        var any = false;
        var differs = false;
        for (var c = c1; c <= c2; c++)
        {
            var v = Calc.GetValue(_active, row, c);
            if (v.IsBlank) continue;
            if (!v.IsText) return false;
            any = true;
            var below = Calc.GetValue(_active, row + 1, c);
            if (!below.IsBlank && !below.IsText) differs = true;
            var boldHere = sheet.Cells.TryGetValue(CellAddress.Format(row, c), out var h) && h.Bold;
            var boldBelow = sheet.Cells.TryGetValue(CellAddress.Format(row + 1, c), out var d) && d.Bold;
            if (boldHere && !boldBelow) differs = true;
        }
        return any && differs;
    }

    // ── Freeze panes ──────────────────────────────────────────────────────────────────────

    /// <summary>Keeps rows at the top and columns at the start of the sheet being shown in view while the rest scrolls.</summary>
    /// <param name="rows">The number of rows to freeze, or <c>0</c> for none.</param>
    /// <param name="columns">The number of columns to freeze, or <c>0</c> for none.</param>
    public void FreezePanes(int rows, int columns) => _ = InvokeAsync(() => FreezePanesAsync(rows, columns));

    internal async Task FreezePanesAsync(int rows, int columns)
    {
        if (ReadOnly) return;
        rows = Math.Clamp(rows, 0, RowCount - 1);
        columns = Math.Clamp(columns, 0, ColCount - 1);
        var sheet = ActiveSheet;
        if (sheet.FrozenRows == rows && sheet.FrozenColumns == columns) return;
        CancelEditSilently();
        Announce(rows == 0 && columns == 0
            ? L["Spreadsheet.PanesUnfrozen"]
            : L["Spreadsheet.PanesFrozen", rows.ToString(CultureInfo.CurrentCulture), columns.ToString(CultureInfo.CurrentCulture)]);
        await ExecuteAsync(new FreezePanesCommand(Sheets, _active, rows, columns));
        await CompleteInteractionAsync();
    }

    private async Task AfterStructureCommandAsync(ISpreadsheetCommand command)
    {
        if (command is not (ResizeCommand or FreezePanesCommand)) return;
        InvalidateLayout();
        // headings and frozen panes never cover the active cell: bring it back into the part that scrolls
        if (command is FreezePanesCommand) ScrollCellIntoView(_ar, _ac);
        await RefreshAsync();
    }
}
