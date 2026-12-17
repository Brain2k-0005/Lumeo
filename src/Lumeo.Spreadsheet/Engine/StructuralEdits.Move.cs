namespace Lumeo.SpreadsheetEngine;

/// <summary>What a <see cref="StructuralEdits.MoveCells"/> changed: how to undo it and which cells it touched.</summary>
internal sealed record CellMove(EditUndo Undo, IReadOnlyList<string> SourceAddresses, IReadOnlyList<string> TargetAddresses);

internal static partial class StructuralEdits
{
    /// <summary>
    /// Moves a block of cells, which is what cut and paste does (a move, not a copy). The cells keep their contents and formatting;
    /// whatever was in the target block is replaced. As in Excel, every formula on every sheet that refers to a moved cell follows
    /// it: a reference to a cell inside the block, or to a range wholly inside it, now points at the new place (absolute
    /// references too). A moved formula keeps pointing at the cells it pointed at, and when it moves to another sheet its
    /// unqualified references get the name of the sheet they were on. A table that lies wholly inside the block moves with it. A reference to a cell the move overwrote becomes
    /// <c>#REF!</c>. Returns <c>null</c> (and changes nothing) when a block does not fit the grid or a sheet is not valid.
    /// </summary>
    public static CellMove? MoveCells(
        IReadOnlyList<Worksheet> sheets, int fromSheet, int r1, int c1, int r2, int c2, int toSheet, int toRow, int toCol)
    {
        if (fromSheet < 0 || fromSheet >= sheets.Count || toSheet < 0 || toSheet >= sheets.Count) return null;
        if (r1 > r2) (r1, r2) = (r2, r1);
        if (c1 > c2) (c1, c2) = (c2, c1);
        var dr = toRow - r1;
        var dc = toCol - c1;
        var tr2 = r2 + dr;
        var tc2 = c2 + dc;
        if (r1 < 0 || c1 < 0 || toRow < 0 || toCol < 0 || r2 >= CellAddress.MaxRows || c2 >= CellAddress.MaxColumns
            || tr2 >= CellAddress.MaxRows || tc2 >= CellAddress.MaxColumns) return null;

        var src = sheets[fromSheet];
        var dst = sheets[toSheet];
        var formulas = SnapshotFormulas(sheets);
        var srcCells = src.Cells.ToList();
        var dstCells = ReferenceEquals(src, dst) ? srcCells : dst.Cells.ToList();

        bool InSource(int row, int col) => row >= r1 && row <= r2 && col >= c1 && col <= c2;
        bool InTarget(int row, int col) => row >= toRow && row <= tr2 && col >= toCol && col <= tc2;

        // ---- 1. rewrite the references of every formula (a moved formula is judged by where it is going)
        for (var si = 0; si < sheets.Count; si++)
        {
            foreach (var kv in sheets[si].Cells)
            {
                if (!IsFormula(kv.Value)) continue;
                var moving = si == fromSheet && CellAddress.TryParse(kv.Key, out var hr, out var hc) && InSource(hr, hc);
                var hostAfter = moving ? toSheet : si;
                var host = si;
                kv.Value.Value = FormulaRewriter.Rewrite(kv.Value.Value!, r =>
                {
                    var target = r.Sheet is null ? host : IndexOfSheet(sheets, r.Sheet);
                    if (target < 0) return null;
                    r.Normalize();
                    if (target == fromSheet && InSource(r.Row1, r.Col1) && InSource(r.Row2, r.Col2))
                    {
                        r.Row1 += dr; r.Row2 += dr; r.Col1 += dc; r.Col2 += dc;
                        if (!(r.Sheet is null && hostAfter == toSheet)) r.Sheet = dst.Name;
                        return r.ToText();
                    }
                    if (target == toSheet && InTarget(r.Row1, r.Col1) && InTarget(r.Row2, r.Col2))
                        return FormulaRewriter.RefErrorText;
                    if (r.Sheet is null && hostAfter != host)
                    {
                        r.Sheet = sheets[host].Name;
                        return r.ToText();
                    }
                    return null;
                });
            }
        }

        // ---- 2. move the cells
        var moved = new List<(int Row, int Col, SheetCell Cell)>();
        var sourceAddresses = new List<string>();
        foreach (var kv in srcCells)
            if (CellAddress.TryParse(kv.Key, out var row, out var col) && InSource(row, col))
            {
                moved.Add((row, col, kv.Value));
                sourceAddresses.Add(kv.Key);
            }
        foreach (var (row, col, _) in moved) src.Cells.Remove(CellAddress.Format(row, col));
        var targetAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in dstCells)
            if (CellAddress.TryParse(kv.Key, out var row, out var col) && InTarget(row, col))
            {
                dst.Cells.Remove(kv.Key);
                targetAddresses.Add(kv.Key);
            }
        foreach (var (row, col, cell) in moved)
        {
            var a = CellAddress.Format(row + dr, col + dc);
            dst.Cells[a] = cell;
            targetAddresses.Add(a);
        }

        // ---- 3. a table that lies wholly inside the block moves with it (to the other sheet's tables when the block changes sheet)
        var srcTables = src.Tables.ToList();
        var dstTables = ReferenceEquals(src, dst) ? srcTables : dst.Tables.ToList();
        var tableRanges = srcTables.Select(t => (Table: t, t.Range)).ToList();
        foreach (var table in srcTables)
        {
            if (!CellAddress.TryParseRange(table.Range, out var tr1, out var tc1, out var trr2, out var tcc2)) continue;
            if (!InSource(tr1, tc1) || !InSource(trr2, tcc2)) continue;
            table.Range = CellAddress.FormatRange(tr1 + dr, tc1 + dc, trr2 + dr, tcc2 + dc);
            if (!ReferenceEquals(src, dst))
            {
                src.Tables.Remove(table);
                dst.Tables.Add(table);
            }
        }

        var undo = new EditUndo(() =>
        {
            foreach (var (table, range) in tableRanges) table.Range = range;
            src.Tables.Clear();
            foreach (var t in srcTables) src.Tables.Add(t);
            if (!ReferenceEquals(src, dst))
            {
                dst.Tables.Clear();
                foreach (var t in dstTables) dst.Tables.Add(t);
            }
            src.Cells.Clear();
            foreach (var kv in srcCells) src.Cells[kv.Key] = kv.Value;
            if (!ReferenceEquals(src, dst))
            {
                dst.Cells.Clear();
                foreach (var kv in dstCells) dst.Cells[kv.Key] = kv.Value;
            }
            RestoreFormulas(formulas);
        });
        return new CellMove(undo, sourceAddresses, targetAddresses.ToList());
    }

    private static int IndexOfSheet(IReadOnlyList<Worksheet> sheets, string name)
    {
        for (var i = 0; i < sheets.Count; i++)
            if (string.Equals(sheets[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
