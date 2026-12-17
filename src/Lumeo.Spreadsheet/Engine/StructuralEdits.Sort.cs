namespace Lumeo.SpreadsheetEngine;

// Sorting the rows of a block, with Excel's rules.
internal static partial class StructuralEdits
{
    /// <summary>
    /// Sorts the rows <paramref name="row1"/>..<paramref name="row2"/> of the columns <paramref name="col1"/>..<paramref name="col2"/>
    /// by the values of <paramref name="keyColumn"/> (inclusive, zero-based). Whole cells move, formatting with them, and a formula
    /// keeps its meaning the way Excel sorts: its relative references shift by the rows it moved. The columns outside the block stay put.
    /// <para>
    /// Order, ascending: numbers, text, logical values, errors; empty cells always come last, ascending or descending. Descending reverses
    /// the rest (as Excel does). Rows that compare equal keep their order. The key is the evaluated value from <paramref name="calc"/>,
    /// which must be up to date. Call <see cref="WorkbookCalculator.Recalculate"/> after the edit.
    /// </para>
    /// </summary>
    public static EditUndo SortRows(IReadOnlyList<Worksheet> sheets, WorkbookCalculator calc, int sheetIndex,
        int row1, int row2, int col1, int col2, int keyColumn, bool descending, StringComparer? textComparer = null,
        Func<int, bool>? isHidden = null)
    {
        var noop = new EditUndo(() => { });
        if (sheetIndex < 0 || sheetIndex >= sheets.Count) return noop;
        if (row1 < 0 || col1 < 0 || row2 < row1 || col2 < col1 || keyColumn < col1 || keyColumn > col2) return noop;
        if (row2 >= CellAddress.MaxRows || col2 >= CellAddress.MaxColumns) return noop;

        // Excel: rows hidden by a filter stay where they are, only the visible rows are reordered among themselves
        var positions = new List<int>(row2 - row1 + 1);
        for (var r = row1; r <= row2; r++)
            if (isHidden is null || !isHidden(r)) positions.Add(r);
        var sources = OrderRows(positions, r => calc.GetValue(sheetIndex, r, keyColumn), descending, textComparer);
        return MoveRows(sheets, sheetIndex, positions, sources, col1, col2);
    }

    /// <summary>
    /// The one sort order: <c>result[i]</c> is the row (one of <paramref name="rows"/>) whose content goes to <c>rows[i]</c>. Ascending: numbers, text,
    /// logical values, errors; empty cells always last; descending reverses everything but the empty cells. Stable.
    /// </summary>
    public static int[] OrderRows(IReadOnlyList<int> rows, Func<int, CellValue> key, bool descending, StringComparer? textComparer = null)
    {
        textComparer ??= StringComparer.CurrentCultureIgnoreCase;
        var keys = new CellValue[rows.Count];
        for (var i = 0; i < keys.Length; i++) keys[i] = key(rows[i]);
        var order = Enumerable.Range(0, rows.Count).ToArray();
        Array.Sort(order, (a, b) =>
        {
            var c = CompareKeys(keys[a], keys[b], descending, textComparer);
            return c != 0 ? c : a.CompareTo(b);
        });
        return order.Select(i => rows[i]).ToArray();
    }

    /// <summary>
    /// Moves whole rows within the columns <paramref name="col1"/>..<paramref name="col2"/>: the cells of <c>sources[i]</c> go to
    /// <c>targets[i]</c> (formulas shift their relative references by the rows they moved). Nothing moves when every row stays.
    /// </summary>
    public static EditUndo MoveRows(IReadOnlyList<Worksheet> sheets, int sheetIndex, IReadOnlyList<int> targets, IReadOnlyList<int> sources, int col1, int col2)
    {
        var noop = new EditUndo(() => { });
        var sheet = sheets[sheetIndex];
        var identity = true;
        for (var i = 0; i < targets.Count; i++) if (targets[i] != sources[i]) { identity = false; break; }
        if (identity) return noop;

        var destOf = new Dictionary<int, int>();
        for (var i = 0; i < targets.Count; i++) destOf[sources[i]] = targets[i];

        // snapshot the cells of the affected rows
        var inBlock = new List<(int Row, int Col, string Address, SheetCell Cell, string? Value)>();
        foreach (var kv in sheet.Cells)
        {
            if (kv.Value is null || !CellAddress.TryParse(kv.Key, out var r, out var c)) continue;
            if (c < col1 || c > col2 || !destOf.ContainsKey(r)) continue;
            inBlock.Add((r, c, kv.Key, kv.Value, kv.Value.Value));
        }
        foreach (var e in inBlock) sheet.Cells.Remove(e.Address);
        foreach (var e in inBlock)
        {
            var dest = destOf[e.Row];
            if (IsFormula(e.Cell) && dest != e.Row) e.Cell.Value = FormulaRewriter.Relocate(e.Cell.Value!, dest - e.Row, 0);
            sheet.Cells[CellAddress.Format(dest, e.Col)] = e.Cell;
        }

        return new EditUndo(() =>
        {
            var current = new List<string>();
            foreach (var kv in sheet.Cells)
            {
                if (!CellAddress.TryParse(kv.Key, out var r, out var c)) continue;
                if (c >= col1 && c <= col2 && destOf.ContainsKey(r)) current.Add(kv.Key);
            }
            foreach (var a in current) sheet.Cells.Remove(a);
            foreach (var e in inBlock)
            {
                e.Cell.Value = e.Value;
                sheet.Cells[e.Address] = e.Cell;
            }
        });
    }

    private static int Rank(CellValue v) => v.Kind switch
    {
        ValueKind.Number => 0,
        ValueKind.Text => 1,
        ValueKind.Bool => 2,
        ValueKind.Error => 3,
        _ => 4,
    };

    /// <summary>Compares two sort keys; empty cells are greater than everything in both directions.</summary>
    internal static int CompareKeys(CellValue a, CellValue b, bool descending, StringComparer text)
    {
        if (a.IsBlank || b.IsBlank) return a.IsBlank == b.IsBlank ? 0 : a.IsBlank ? 1 : -1;
        var ra = Rank(a);
        var rb = Rank(b);
        int c;
        if (ra != rb) c = ra.CompareTo(rb);
        else c = a.Kind switch
        {
            ValueKind.Number => a.Number.CompareTo(b.Number),
            ValueKind.Text => text.Compare(a.Text, b.Text),
            ValueKind.Bool => a.Bool.CompareTo(b.Bool),
            _ => ((int)a.Error).CompareTo((int)b.Error),
        };
        return descending ? -c : c;
    }
}
