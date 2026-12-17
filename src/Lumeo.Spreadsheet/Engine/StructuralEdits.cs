namespace Lumeo.SpreadsheetEngine;

/// <summary>Reverses one structural edit exactly. Undo only after any later edits have been undone (stack order).</summary>
internal sealed class EditUndo
{
    private Action? _restore;

    internal EditUndo(Action restore) { _restore = restore; }

    /// <summary>Puts the model back as it was before the edit. Calling it twice does nothing the second time.</summary>
    public void Undo()
    {
        var r = _restore;
        _restore = null;
        r?.Invoke();
    }
}

/// <summary>
/// Inserting and deleting rows and columns, and renaming sheets, with Excel's rules for the formulas that refer
/// to the moved cells (on every sheet). The model is edited in place and an <see cref="EditUndo"/> is returned;
/// after an edit call <see cref="WorkbookCalculator.Recalculate"/>.
/// </summary>
internal static partial class StructuralEdits
{
    private readonly record struct AxisEdit(bool IsRow, bool Insert, int At, int Count)
    {
        /// <summary>The new index of a cell, or -1 when the edit deletes it.</summary>
        public int Map(int i)
        {
            if (Insert) return i >= At ? i + Count : i;
            if (i < At) return i;
            if (i >= At + Count) return i - Count;
            return -1;
        }

        /// <summary>Maps the span a..b (inclusive). Inserts inside grow it, deletes shrink it; false when nothing of it remains.</summary>
        public bool MapSpan(int a, int b, out int a2, out int b2)
        {
            if (Insert) { a2 = a >= At ? a + Count : a; b2 = b >= At ? b + Count : b; return true; }
            a2 = a < At ? a : (a >= At + Count ? a - Count : At);
            b2 = b < At ? b : (b >= At + Count ? b - Count : At - 1);
            return a2 <= b2;
        }

        public int Limit => IsRow ? CellAddress.MaxRows : CellAddress.MaxColumns;
    }

    public static EditUndo InsertRows(IReadOnlyList<Worksheet> sheets, int sheetIndex, int at, int count) =>
        Edit(sheets, sheetIndex, new AxisEdit(true, true, at, count));

    public static EditUndo DeleteRows(IReadOnlyList<Worksheet> sheets, int sheetIndex, int at, int count) =>
        Edit(sheets, sheetIndex, new AxisEdit(true, false, at, count));

    public static EditUndo InsertColumns(IReadOnlyList<Worksheet> sheets, int sheetIndex, int at, int count) =>
        Edit(sheets, sheetIndex, new AxisEdit(false, true, at, count));

    public static EditUndo DeleteColumns(IReadOnlyList<Worksheet> sheets, int sheetIndex, int at, int count) =>
        Edit(sheets, sheetIndex, new AxisEdit(false, false, at, count));

    // ------------------------------------------------------------------ rename

    /// <summary>
    /// Renames a sheet and rewrites the references that name it, on every sheet.
    /// Returns <c>null</c> (and changes nothing) when the name is blank, has characters Excel forbids, or is used by another sheet.
    /// </summary>
    public static EditUndo? RenameSheet(IReadOnlyList<Worksheet> sheets, int sheetIndex, string newName)
    {
        if (sheetIndex < 0 || sheetIndex >= sheets.Count) return null;
        newName = (newName ?? "").Trim();
        if (newName.Length == 0 || newName.IndexOfAny(new[] { '[', ']', ':', '*', '?', '/', '\\' }) >= 0) return null;
        for (var i = 0; i < sheets.Count; i++)
            if (i != sheetIndex && string.Equals(sheets[i].Name, newName, StringComparison.OrdinalIgnoreCase)) return null;

        var sheet = sheets[sheetIndex];
        var oldName = sheet.Name;
        var formulas = SnapshotFormulas(sheets);
        foreach (var s in sheets)
            foreach (var cell in s.Cells.Values)
                if (IsFormula(cell)) cell.Value = FormulaRewriter.RenameSheet(cell.Value!, oldName, newName);
        sheet.Name = newName;
        return new EditUndo(() =>
        {
            sheet.Name = oldName;
            RestoreFormulas(formulas);
        });
    }

    // ------------------------------------------------------------------ insert / delete

    private static EditUndo Edit(IReadOnlyList<Worksheet> sheets, int sheetIndex, AxisEdit e)
    {
        if (sheetIndex < 0 || sheetIndex >= sheets.Count || e.At < 0 || e.Count < 1) return new EditUndo(() => { });
        var sheet = sheets[sheetIndex];

        // ---- snapshot (everything the edit touches) so Undo is exact
        var formulas = SnapshotFormulas(sheets);
        var cells = sheet.Cells.ToList();
        var widths = sheet.ColumnWidths.ToList();
        var heights = sheet.RowHeights.ToList();
        var frozenRows = sheet.FrozenRows;
        var frozenCols = sheet.FrozenColumns;
        var tables = sheet.Tables.Select(t => (Table: t, t.Range, t.Conditions, t.Filters)).ToList();

        // ---- 1. rewrite formulas on every sheet
        var editedName = sheet.Name;
        for (var si = 0; si < sheets.Count; si++)
        {
            var own = si == sheetIndex;
            foreach (var cell in sheets[si].Cells.Values)
            {
                if (!IsFormula(cell)) continue;
                cell.Value = FormulaRewriter.Rewrite(cell.Value!, r =>
                {
                    var target = r.Sheet is null ? own : string.Equals(r.Sheet, editedName, StringComparison.OrdinalIgnoreCase);
                    return target ? MapRef(r, e) : null;
                });
            }
        }

        // ---- 2. move cells
        sheet.Cells.Clear();
        foreach (var kv in cells)
        {
            if (!CellAddress.TryParse(kv.Key, out var row, out var col)) { sheet.Cells[kv.Key] = kv.Value; continue; }
            if (e.IsRow)
            {
                var nr = e.Map(row);
                if (nr < 0 || nr >= CellAddress.MaxRows) continue;
                sheet.Cells[CellAddress.Format(nr, col)] = kv.Value;
            }
            else
            {
                var nc = e.Map(col);
                if (nc < 0 || nc >= CellAddress.MaxColumns) continue;
                sheet.Cells[CellAddress.Format(row, nc)] = kv.Value;
            }
        }

        // ---- 3. sizes
        if (e.IsRow)
        {
            sheet.RowHeights.Clear();
            foreach (var kv in heights)
            {
                var nr = e.Map(kv.Key - 1);
                if (nr >= 0 && nr < CellAddress.MaxRows) sheet.RowHeights[nr + 1] = kv.Value;
            }
            sheet.FrozenRows = Frozen(sheet.FrozenRows, e);
        }
        else
        {
            sheet.ColumnWidths.Clear();
            foreach (var kv in widths)
            {
                if (!CellAddress.TryParseColumn(kv.Key, out var col)) { sheet.ColumnWidths[kv.Key] = kv.Value; continue; }
                var nc = e.Map(col);
                if (nc >= 0 && nc < CellAddress.MaxColumns) sheet.ColumnWidths[CellAddress.ColumnName(nc)] = kv.Value;
            }
            sheet.FrozenColumns = Frozen(sheet.FrozenColumns, e);
        }

        // ---- 4. tables
        foreach (var (table, range, conditions, filters) in tables)
        {
            if (!CellAddress.TryParseRange(range, out var r1, out var c1, out var r2, out var c2)) continue;
            var a = e.IsRow ? r1 : c1;
            var b = e.IsRow ? r2 : c2;
            var headerDeleted = e.IsRow && !e.Insert && e.Map(r1) < 0;
            if (headerDeleted || !e.MapSpan(a, b, out var a2, out var b2) || b2 >= e.Limit)
            {
                sheet.Tables.Remove(table);
                continue;
            }
            if (e.IsRow) { r1 = a2; r2 = b2; } else { c1 = a2; c2 = b2; }
            table.Range = CellAddress.FormatRange(r1, c1, r2, c2);
            if (!e.IsRow)
            {
                table.Conditions = RemapOffsets(conditions, e, a, a2);
                table.Filters = RemapOffsets(filters, e, a, a2);
            }
        }

        return new EditUndo(() =>
        {
            sheet.Cells.Clear();
            foreach (var kv in cells) sheet.Cells[kv.Key] = kv.Value;
            sheet.ColumnWidths.Clear();
            foreach (var kv in widths) sheet.ColumnWidths[kv.Key] = kv.Value;
            sheet.RowHeights.Clear();
            foreach (var kv in heights) sheet.RowHeights[kv.Key] = kv.Value;
            sheet.FrozenRows = frozenRows;
            sheet.FrozenColumns = frozenCols;
            sheet.Tables.Clear();
            foreach (var (table, range, conditions, filters) in tables)
            {
                table.Range = range;
                table.Conditions = conditions;
                table.Filters = filters;
                sheet.Tables.Add(table);
            }
            RestoreFormulas(formulas);
        });
    }

    /// <summary>Re-keys a per-column dictionary (keys are 0-based offsets inside the table) after a column edit.</summary>
    private static Dictionary<int, T> RemapOffsets<T>(Dictionary<int, T> source, AxisEdit e, int oldFirst, int newFirst)
    {
        var result = new Dictionary<int, T>();
        foreach (var kv in source)
        {
            var mapped = e.Map(oldFirst + kv.Key);
            if (mapped < 0) continue;
            var offset = mapped - newFirst;
            if (offset >= 0) result[offset] = kv.Value;
        }
        return result;
    }

    private static int Frozen(int f, AxisEdit e)
    {
        if (f <= 0) return f;
        if (e.Insert) return e.At < f ? f + e.Count : f;
        if (e.At >= f) return f;
        var removed = Math.Min(e.At + e.Count, f) - e.At;
        return f - removed;
    }

    /// <summary>The reference text after the edit, <c>#REF!</c> when it points at deleted cells, or <c>null</c> when it is unaffected.</summary>
    private static string? MapRef(RefData r, AxisEdit e)
    {
        r.Normalize();
        var a = e.IsRow ? r.Row1 : r.Col1;
        var b = e.IsRow ? r.Row2 : r.Col2;
        if (!e.MapSpan(a, b, out var a2, out var b2) || a2 >= e.Limit || b2 >= e.Limit) return FormulaRewriter.RefErrorText;
        if (a2 == a && b2 == b) return null;
        if (e.IsRow) { r.Row1 = a2; r.Row2 = b2; } else { r.Col1 = a2; r.Col2 = b2; }
        return r.ToText();
    }

    private static bool IsFormula(SheetCell? cell) =>
        cell?.Value is { Length: > 1 } v && v[0] == '=';

    private static List<(SheetCell Cell, string? Value)> SnapshotFormulas(IReadOnlyList<Worksheet> sheets)
    {
        var list = new List<(SheetCell, string?)>();
        foreach (var s in sheets)
            foreach (var cell in s.Cells.Values)
                if (IsFormula(cell)) list.Add((cell, cell.Value));
        return list;
    }

    private static void RestoreFormulas(List<(SheetCell Cell, string? Value)> formulas)
    {
        foreach (var (cell, value) in formulas) cell.Value = value;
    }
}
