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
        int row1, int row2, int col1, int col2, int keyColumn, bool descending, StringComparer? textComparer = null)
    {
        var noop = new EditUndo(() => { });
        if (sheetIndex < 0 || sheetIndex >= sheets.Count) return noop;
        if (row1 < 0 || col1 < 0 || row2 < row1 || col2 < col1 || keyColumn < col1 || keyColumn > col2) return noop;
        if (row2 >= CellAddress.MaxRows || col2 >= CellAddress.MaxColumns) return noop;
        textComparer ??= StringComparer.CurrentCultureIgnoreCase;
        var sheet = sheets[sheetIndex];

        // the new order: order[i] is the source row that ends up in row1 + i
        var count = row2 - row1 + 1;
        var keys = new CellValue[count];
        for (var i = 0; i < count; i++) keys[i] = calc.GetValue(sheetIndex, row1 + i, keyColumn);
        var order = Enumerable.Range(0, count).ToArray();
        Array.Sort(order, (a, b) =>
        {
            var c = CompareKeys(keys[a], keys[b], descending, textComparer);
            return c != 0 ? c : a.CompareTo(b);
        });
        var identity = true;
        for (var i = 0; i < count; i++) if (order[i] != i) { identity = false; break; }
        if (identity) return noop;

        // snapshot the cells of the block
        var inBlock = new List<(int Row, int Col, string Address, SheetCell Cell, string? Value)>();
        foreach (var kv in sheet.Cells)
        {
            if (kv.Value is null || !CellAddress.TryParse(kv.Key, out var r, out var c)) continue;
            if (r < row1 || r > row2 || c < col1 || c > col2) continue;
            inBlock.Add((r, c, kv.Key, kv.Value, kv.Value.Value));
        }
        foreach (var e in inBlock) sheet.Cells.Remove(e.Address);

        // where each source row goes
        var destOf = new int[count];
        for (var i = 0; i < count; i++) destOf[order[i]] = row1 + i;
        foreach (var e in inBlock)
        {
            var dest = destOf[e.Row - row1];
            if (IsFormula(e.Cell) && dest != e.Row) e.Cell.Value = FormulaRewriter.Relocate(e.Cell.Value!, dest - e.Row, 0);
            sheet.Cells[CellAddress.Format(dest, e.Col)] = e.Cell;
        }

        return new EditUndo(() =>
        {
            var current = new List<string>();
            foreach (var kv in sheet.Cells)
            {
                if (!CellAddress.TryParse(kv.Key, out var r, out var c)) continue;
                if (r >= row1 && r <= row2 && c >= col1 && c <= col2) current.Add(kv.Key);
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
    private static int CompareKeys(CellValue a, CellValue b, bool descending, StringComparer text)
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
