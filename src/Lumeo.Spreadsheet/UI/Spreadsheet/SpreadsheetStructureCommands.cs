using Lumeo.SpreadsheetEngine;

namespace Lumeo;

/// <summary>
/// An engine edit that moves cells (insert or delete rows or columns, sort) as one undoable command. It differs from
/// <see cref="EditUndoCommand"/> in that it names the cells it changed, so <c>OnCellsChange</c> reports them, and it
/// carries the selection to show after it is applied and after it is undone.
/// </summary>
internal sealed class StructureEditCommand : SpreadsheetCommand
{
    private readonly IReadOnlyList<Worksheet> _sheets;
    private readonly int _sheet;
    private readonly Func<EditUndo> _edit;
    private readonly Func<int, int, bool> _affected;
    private EditUndo? _undo;
    private IReadOnlyList<string> _touched = Array.Empty<string>();

    /// <param name="sheets">The workbook.</param>
    /// <param name="sheetIndex">The sheet that is edited.</param>
    /// <param name="edit">Applies the edit and returns what undoes it.</param>
    /// <param name="affected">Whether a cell (row, column, zero-based) is in the region the edit changes; the cells there are reported as changed.</param>
    public StructureEditCommand(IReadOnlyList<Worksheet> sheets, int sheetIndex, Func<EditUndo> edit, Func<int, int, bool> affected)
    {
        _sheets = sheets;
        _sheet = sheetIndex;
        _edit = edit;
        _affected = affected;
    }

    /// <summary>The range to select after the edit is applied, or <c>null</c> to keep the selection.</summary>
    public (int R1, int C1, int R2, int C2)? SelectDo { get; set; }

    /// <summary>The range to select after the edit is undone, or <c>null</c> to keep the selection.</summary>
    public (int R1, int C1, int R2, int C2)? SelectUndo { get; set; }

    private HashSet<string> Region()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in _sheets[_sheet].Cells.Keys)
            if (CellAddress.TryParse(key, out var r, out var c) && _affected(r, c)) set.Add(key);
        return set;
    }

    public override void Do()
    {
        var before = Region();
        _undo = _edit();
        before.UnionWith(Region());
        _touched = before.ToList();
    }

    public override void Undo() { _undo?.Undo(); _undo = null; }
    public override bool Structural => true;
    public override IReadOnlyList<string> Touched => _touched;
    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
    public override (int R1, int C1, int R2, int C2)? SelectionAfterDo => SelectDo;
    public override (int R1, int C1, int R2, int C2)? SelectionAfterUndo => SelectUndo;
}

/// <summary>Sets how many rows and columns of a sheet stay in view while the rest scrolls.</summary>
internal sealed class FreezePanesCommand : SpreadsheetCommand
{
    private readonly IReadOnlyList<Worksheet> _sheets;
    private readonly int _sheet;
    private readonly int _rows;
    private readonly int _columns;
    private int _beforeRows;
    private int _beforeColumns;

    public FreezePanesCommand(IReadOnlyList<Worksheet> sheets, int sheetIndex, int rows, int columns)
    {
        _sheets = sheets;
        _sheet = sheetIndex;
        _rows = rows;
        _columns = columns;
    }

    public override void Do()
    {
        var s = _sheets[_sheet];
        _beforeRows = s.FrozenRows;
        _beforeColumns = s.FrozenColumns;
        s.FrozenRows = _rows;
        s.FrozenColumns = _columns;
    }

    public override void Undo()
    {
        var s = _sheets[_sheet];
        s.FrozenRows = _beforeRows;
        s.FrozenColumns = _beforeColumns;
    }

    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
}

/// <summary>One change of a column width or a row height. A <c>null</c> size means the sheet's default (no entry).</summary>
internal readonly record struct SizeChange(bool IsColumn, string Column, int Row, int? Before, int? After);

/// <summary>Changes the width of columns and the height of rows as one step, so a drag over several selected columns is one undo.</summary>
internal sealed class ResizeCommand : SpreadsheetCommand
{
    private readonly IReadOnlyList<Worksheet> _sheets;
    private readonly int _sheet;
    private readonly List<SizeChange> _changes;

    public ResizeCommand(IReadOnlyList<Worksheet> sheets, int sheetIndex, IEnumerable<SizeChange> changes)
    {
        _sheets = sheets;
        _sheet = sheetIndex;
        _changes = changes.ToList();
    }

    public int Count => _changes.Count;

    public override void Do() { foreach (var c in _changes) Set(c, c.After); }
    public override void Undo() { for (var i = _changes.Count - 1; i >= 0; i--) Set(_changes[i], _changes[i].Before); }

    private void Set(SizeChange c, int? size)
    {
        var s = _sheets[_sheet];
        if (c.IsColumn)
        {
            if (size is { } w) s.ColumnWidths[c.Column] = w; else s.ColumnWidths.Remove(c.Column);
        }
        else
        {
            if (size is { } h) s.RowHeights[c.Row] = h; else s.RowHeights.Remove(c.Row);
        }
    }

    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
}
