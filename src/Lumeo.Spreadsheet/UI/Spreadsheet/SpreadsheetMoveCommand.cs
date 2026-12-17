using Lumeo.SpreadsheetEngine;

namespace Lumeo;

/// <summary>
/// Cut and paste: moves a block of cells (to another place on the sheet or to another sheet) and makes every formula that
/// referred to the moved cells follow them, through <see cref="StructuralEdits.MoveCells"/>. Undo puts everything back.
/// </summary>
internal sealed class MoveCellsCommand : SpreadsheetCommand
{
    private readonly IReadOnlyList<Worksheet> _sheets;
    private readonly int _from, _r1, _c1, _r2, _c2;
    private readonly int _to, _toRow, _toCol;
    private EditUndo? _undo;
    private IReadOnlyList<string> _touched = Array.Empty<string>();

    public MoveCellsCommand(IReadOnlyList<Worksheet> sheets, int fromSheet, int r1, int c1, int r2, int c2, int toSheet, int toRow, int toCol)
    {
        _sheets = sheets;
        _from = fromSheet; _r1 = r1; _c1 = c1; _r2 = r2; _c2 = c2;
        _to = toSheet; _toRow = toRow; _toCol = toCol;
    }

    /// <summary>The cells the move took cells from; reported on the source sheet.</summary>
    public IReadOnlyList<string> SourceTouched { get; private set; } = Array.Empty<string>();

    public override void Do()
    {
        var move = StructuralEdits.MoveCells(_sheets, _from, _r1, _c1, _r2, _c2, _to, _toRow, _toCol);
        if (move is null) return;
        _undo = move.Undo;
        _touched = move.TargetAddresses;
        SourceTouched = move.SourceAddresses;
    }

    public override void Undo() { _undo?.Undo(); _undo = null; }
    public override bool Structural => true;
    public override IReadOnlyList<string> Touched => _touched;
    public override int SheetIndex => _to;
    public override int SheetAfterDo => _to;
    public override int SheetAfterUndo => _from;

    public override (int R1, int C1, int R2, int C2)? SelectionAfterDo => (_toRow, _toCol, _toRow + _r2 - _r1, _toCol + _c2 - _c1);
    public override (int R1, int C1, int R2, int C2)? SelectionAfterUndo => _from == _to ? (_r1, _c1, _r2, _c2) : null;
}

/// <summary>Reports cells that changed on a sheet without changing anything itself (the source sheet of a cut), so <c>OnCellsChange</c> names them.</summary>
internal sealed class TouchedOnlyCommand : SpreadsheetCommand
{
    private readonly int _sheet;
    private readonly Func<IReadOnlyList<string>> _addresses;

    public TouchedOnlyCommand(int sheetIndex, Func<IReadOnlyList<string>> addresses)
    {
        _sheet = sheetIndex;
        _addresses = addresses;
    }

    public override void Do() { }
    public override void Undo() { }
    public override IReadOnlyList<string> Touched => _addresses();
    public override int SheetIndex => _sheet;
}
