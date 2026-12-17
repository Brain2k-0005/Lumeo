using System.Globalization;

namespace Lumeo.SpreadsheetEngine;

/// <summary>A table's rectangle on its sheet (0-based, inclusive). The first row is the heading row.</summary>
internal readonly record struct TableBounds(int R1, int C1, int R2, int C2)
{
    /// <summary>The number of columns.</summary>
    public int Columns => C2 - C1 + 1;

    /// <summary>The first row below the heading.</summary>
    public int FirstDataRow => R1 + 1;

    /// <summary>The number of rows below the heading.</summary>
    public int DataRows => R2 - R1;

    /// <summary>The range as written in the model, such as <c>A1:D20</c>.</summary>
    public string Range => CellAddress.FormatRange(R1, C1, R2, C2);

    public bool Contains(int row, int col) => row >= R1 && row <= R2 && col >= C1 && col <= C2;

    public bool Overlaps(TableBounds o) => R1 <= o.R2 && o.R1 <= R2 && C1 <= o.C2 && o.C1 <= C2;

    public static bool TryParse(string? range, out TableBounds bounds)
    {
        bounds = default;
        if (!CellAddress.TryParseRange(range, out var r1, out var c1, out var r2, out var c2)) return false;
        bounds = new TableBounds(r1, c1, r2, c2);
        return true;
    }
}

/// <summary>
/// What a table needs from the engine: which rows its filters hide, the values a filter column offers, sorting the data
/// rows, and finding the block of data around a cell. Everything works on plain values, so it is testable without a component.
/// </summary>
internal static class TableEdits
{
    /// <summary>The widest block "Insert table" will pick up around a single selected cell.</summary>
    public const int MaxRegionCells = 250_000;

    // ── Filters ───────────────────────────────────────────────────────────────────────────

    /// <summary>Whether a comparison needs a value to compare with.</summary>
    public static bool NeedsValue(FilterOperator op) => op is not (FilterOperator.IsEmpty or FilterOperator.IsNotEmpty);

    /// <summary>A condition without the value it needs filters nothing (a half-filled editor must not hide rows).</summary>
    public static bool IsActive(ColumnFilter? f) =>
        f is not null && (!NeedsValue(f.Operator) || !string.IsNullOrEmpty(f.Value)) &&
        (f.Operator != FilterOperator.Between || !string.IsNullOrEmpty(f.Value2));

    /// <summary>Whether the column (a 0-based offset within the table) has a condition or a value list.</summary>
    public static bool IsFiltered(SheetTable table, int offset) =>
        (table.Conditions.TryGetValue(offset, out var c) && IsActive(c)) || table.Filters.ContainsKey(offset);

    public static bool HasAnyFilter(SheetTable table) =>
        table.Conditions.Any(kv => IsActive(kv.Value)) || table.Filters.Count > 0;

    /// <summary>True when a number could be read from the text, in the invariant culture first and the current one second.</summary>
    public static bool TryNumber(string? text, out double number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number);
    }

    /// <summary>
    /// Whether a value passes a condition. The comparisons are the ones a <c>DataGrid</c> column filter applies
    /// (<see cref="DataGridFilterOperator.Evaluate"/>): numbers are compared as numbers when the cell and the value are
    /// numbers, everything else as text. A blank cell passes "is empty", "does not equal" and "does not contain".
    /// </summary>
    public static bool Passes(ColumnFilter filter, CellValue value, string display)
    {
        var op = filter.Operator;
        if (op == FilterOperator.IsEmpty) return value.IsBlank || display.Length == 0;
        if (op == FilterOperator.IsNotEmpty) return !value.IsBlank && display.Length > 0;
        if (!IsActive(filter)) return true;
        if (value.IsBlank) return op is FilterOperator.NotEquals or FilterOperator.NotContains;

        var textOnly = op is FilterOperator.Contains or FilterOperator.NotContains or FilterOperator.StartsWith or FilterOperator.EndsWith;
        if (!textOnly && value.IsNumber && TryNumber(filter.Value, out var a))
        {
            double b = 0;
            if (op != FilterOperator.Between || TryNumber(filter.Value2, out b))
                return DataGridFilterOperator.Evaluate(new FilterDescriptor("", op, a, op == FilterOperator.Between ? b : null, DataGridFilterType.Number), value.Number);
        }
        var ordering = op is FilterOperator.GreaterThan or FilterOperator.GreaterThanOrEqual or FilterOperator.LessThan
            or FilterOperator.LessThanOrEqual or FilterOperator.Between;
        if (ordering && value.IsNumber) return false;   // a number cannot be compared with non-numeric text
        return DataGridFilterOperator.Evaluate(new FilterDescriptor("", op, filter.Value, filter.Value2, DataGridFilterType.Text), display);
    }

    /// <summary>The 0-based rows of the table's data that its filters hide.</summary>
    public static HashSet<int> HiddenRows(SheetTable table, TableBounds bounds, Func<int, int, CellValue> value, Func<int, int, string> display)
    {
        var hidden = new HashSet<int>();
        if (!HasAnyFilter(table) || bounds.DataRows < 1) return hidden;

        var checks = new List<(int Col, ColumnFilter? Condition, HashSet<string>? Keep)>();
        for (var off = 0; off < bounds.Columns; off++)
        {
            table.Conditions.TryGetValue(off, out var cond);
            if (!IsActive(cond)) cond = null;
            HashSet<string>? keep = null;
            if (table.Filters.TryGetValue(off, out var set)) keep = new HashSet<string>(set, StringComparer.OrdinalIgnoreCase);
            if (cond is not null || keep is not null) checks.Add((bounds.C1 + off, cond, keep));
        }
        for (var r = bounds.FirstDataRow; r <= bounds.R2; r++)
        {
            foreach (var (col, cond, keep) in checks)
            {
                var text = display(r, col);
                if ((keep is not null && !keep.Contains(text)) || (cond is not null && !Passes(cond, value(r, col), text)))
                {
                    hidden.Add(r);
                    break;
                }
            }
        }
        return hidden;
    }

    /// <summary>One value a column offers in its filter.</summary>
    internal readonly record struct FilterValue(string Text, int Count);

    /// <summary>The distinct displayed values of a column's data rows (case-insensitive), numbers first in ascending order, then text, blanks (the empty text) last.</summary>
    public static List<FilterValue> DistinctValues(TableBounds bounds, int offset, Func<int, int, CellValue> value, Func<int, int, string> display)
    {
        var col = bounds.C1 + offset;
        var counts = new Dictionary<string, (string Text, CellValue Sample, int Count)>(StringComparer.OrdinalIgnoreCase);
        for (var r = bounds.FirstDataRow; r <= bounds.R2; r++)
        {
            var text = display(r, col);
            counts[text] = counts.TryGetValue(text, out var e) ? (e.Text, e.Sample, e.Count + 1) : (text, value(r, col), 1);
        }
        return counts.Values
            .OrderBy(e => e.Text.Length == 0 ? 3 : e.Sample.IsNumber ? 0 : e.Sample.IsText ? 1 : 2)
            .ThenBy(e => e.Sample.IsNumber ? e.Sample.Number : 0)
            .ThenBy(e => e.Text, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new FilterValue(e.Text, e.Count))
            .ToList();
    }

    /// <summary>Whether most of the column's non-blank data cells are numbers (the filter then offers number comparisons).</summary>
    public static bool IsNumericColumn(TableBounds bounds, int offset, Func<int, int, CellValue> value)
    {
        var col = bounds.C1 + offset;
        int numbers = 0, others = 0;
        for (var r = bounds.FirstDataRow; r <= bounds.R2; r++)
        {
            var v = value(r, col);
            if (v.IsBlank) continue;
            if (v.IsNumber) numbers++; else others++;
        }
        return numbers > 0 && numbers >= others;
    }

    // ── Sorting ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The new order of the table's data rows when sorted by a column: element <c>i</c> is the 0-based row (of the old order) that
    /// goes to data position <c>i</c>. Numbers sort before text, text before logical values, those before errors; blanks are always last.
    /// The sort is stable.
    /// </summary>
    public static int[] SortOrder(TableBounds bounds, int offset, bool ascending, Func<int, int, CellValue> value)
    {
        var col = bounds.C1 + offset;
        var rows = Enumerable.Range(bounds.FirstDataRow, bounds.DataRows).ToArray();
        var keys = rows.ToDictionary(r => r, r => value(r, col));
        int Rank(CellValue v) => v.Kind switch { ValueKind.Number => 0, ValueKind.Text => 1, ValueKind.Bool => 2, ValueKind.Error => 3, _ => 4 };
        int Compare(int x, int y)
        {
            var a = keys[x]; var b = keys[y];
            var ra = Rank(a); var rb = Rank(b);
            if (ra == 4 || rb == 4) return ra == rb ? 0 : ra == 4 ? 1 : -1;   // blanks last in both directions
            int result;
            if (ra != rb) result = ra.CompareTo(rb);
            else result = a.Kind switch
            {
                ValueKind.Number => a.Number.CompareTo(b.Number),
                ValueKind.Text => string.Compare(a.Text, b.Text, StringComparison.InvariantCultureIgnoreCase),
                ValueKind.Bool => a.Bool.CompareTo(b.Bool),
                _ => ((int)a.Error).CompareTo((int)b.Error),
            };
            return ascending ? result : -result;
        }
        // OrderBy is stable; compare through a comparer that keeps the blanks rule out of the direction flip
        return rows.OrderBy(r => r, Comparer<int>.Create(Compare)).ToArray();
    }

    /// <summary>True when sorting would move nothing.</summary>
    public static bool IsIdentity(TableBounds bounds, int[] order)
    {
        for (var i = 0; i < order.Length; i++)
            if (order[i] != bounds.FirstDataRow + i) return false;
        return true;
    }

    /// <summary>
    /// Sorts the data rows of a table by one column, moving the cells of the table's columns (their values, formulas and formatting)
    /// with each row. Formulas keep their references relative to their row, as when a cell is copied down. Returns how to undo it.
    /// </summary>
    public static EditUndo SortRows(IReadOnlyList<Worksheet> sheets, int sheetIndex, TableBounds bounds, int[] order)
    {
        var sheet = sheets[sheetIndex];
        var snapshot = new List<(string Address, SheetCell? Cell, string? Value)>();
        for (var i = 0; i < order.Length; i++)
            for (var c = bounds.C1; c <= bounds.C2; c++)
            {
                var a = CellAddress.Format(bounds.FirstDataRow + i, c);
                sheet.Cells.TryGetValue(a, out var cell);
                snapshot.Add((a, cell, cell?.Value));
            }
        var width = bounds.Columns;

        // pick the source cells before writing anything: rows move onto each other
        var moved = new List<(string Address, SheetCell? Cell, string? Original, int Delta)>();
        for (var i = 0; i < order.Length; i++)
        {
            var from = order[i];
            var to = bounds.FirstDataRow + i;
            for (var c = bounds.C1; c <= bounds.C2; c++)
            {
                var src = snapshot[(from - bounds.FirstDataRow) * width + (c - bounds.C1)];
                moved.Add((CellAddress.Format(to, c), src.Cell, src.Value, to - from));
            }
        }
        foreach (var (address, cell, original, delta) in moved)
        {
            if (cell is null) { sheet.Cells.Remove(address); continue; }
            if (delta != 0 && original is { Length: > 0 } f && f[0] == '=') cell.Value = FormulaRewriter.Relocate(f, delta, 0);
            sheet.Cells[address] = cell;
        }

        return new EditUndo(() =>
        {
            foreach (var (address, cell, value) in snapshot)
            {
                if (cell is null) { sheet.Cells.Remove(address); continue; }
                cell.Value = value;
                sheet.Cells[address] = cell;
            }
        });
    }

    // ── Insert table ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The block of filled cells around a cell, as Excel's "current region": the box grows by one row or column at a time while
    /// the cells just outside it hold anything. A cell with nothing around it is its own region.
    /// </summary>
    public static TableBounds CurrentRegion(Func<int, int, bool> isFilled, int row, int col, int maxRows, int maxCols)
    {
        int r1 = row, r2 = row, c1 = col, c2 = col;
        bool grew;
        do
        {
            grew = false;
            if ((long)(r2 - r1 + 3) * (c2 - c1 + 3) > MaxRegionCells) break;
            bool AnyRow(int r) { for (var c = Math.Max(0, c1 - 1); c <= Math.Min(maxCols - 1, c2 + 1); c++) if (isFilled(r, c)) return true; return false; }
            bool AnyCol(int c) { for (var r = Math.Max(0, r1 - 1); r <= Math.Min(maxRows - 1, r2 + 1); r++) if (isFilled(r, c)) return true; return false; }
            if (r1 > 0 && AnyRow(r1 - 1)) { r1--; grew = true; }
            if (r2 < maxRows - 1 && AnyRow(r2 + 1)) { r2++; grew = true; }
            if (c1 > 0 && AnyCol(c1 - 1)) { c1--; grew = true; }
            if (c2 < maxCols - 1 && AnyCol(c2 + 1)) { c2++; grew = true; }
        } while (grew);
        return new TableBounds(r1, c1, r2, c2);
    }
}
