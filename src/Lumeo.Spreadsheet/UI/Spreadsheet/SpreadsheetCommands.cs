using Lumeo.SpreadsheetEngine;

namespace Lumeo;

/// <summary>
/// One undoable change to the workbook. Every edit the spreadsheet makes (a typed value, a paste, bold, a sheet rename,
/// and in later waves inserting rows or sorting) is a command pushed on the history with <c>Spreadsheet.Execute</c>,
/// so Ctrl+Z / Ctrl+Y cover everything the same way.
/// </summary>
internal interface ISpreadsheetCommand
{
    /// <summary>Applies the change, and applies it again on redo.</summary>
    void Do();

    /// <summary>Reverses the change exactly.</summary>
    void Undo();

    /// <summary>When true the engine recalculates the whole workbook after <see cref="Do"/> and <see cref="Undo"/>; otherwise only <see cref="Touched"/> cells and what depends on them.</summary>
    bool Structural { get; }

    /// <summary>The cells (on <see cref="SheetIndex"/>) the command changed, for incremental recalculation and <c>OnCellsChange</c>. Empty for sheet-level commands.</summary>
    IReadOnlyList<string> Touched { get; }

    /// <summary>The sheet the changed cells are on.</summary>
    int SheetIndex { get; }

    /// <summary>The sheet to show after <see cref="Do"/>, or -1 to leave the view alone.</summary>
    int SheetAfterDo { get; }

    /// <summary>The sheet to show after <see cref="Undo"/>, or -1 to leave the view alone.</summary>
    int SheetAfterUndo { get; }

    /// <summary>A range (r1,c1,r2,c2, zero-based) to select after <see cref="Do"/>, or <c>null</c> to keep the selection.</summary>
    (int R1, int C1, int R2, int C2)? SelectionAfterDo { get; }

    /// <summary>A range to select after <see cref="Undo"/>, so the person sees what was put back, or <c>null</c> to keep the selection.</summary>
    (int R1, int C1, int R2, int C2)? SelectionAfterUndo { get; }
}

/// <summary>Base class with the defaults most commands share.</summary>
internal abstract class SpreadsheetCommand : ISpreadsheetCommand
{
    public abstract void Do();
    public abstract void Undo();
    public virtual bool Structural => false;
    public virtual IReadOnlyList<string> Touched => Array.Empty<string>();
    public virtual int SheetIndex => -1;
    public virtual int SheetAfterDo => -1;
    public virtual int SheetAfterUndo => -1;
    public virtual (int R1, int C1, int R2, int C2)? SelectionAfterDo => null;
    public virtual (int R1, int C1, int R2, int C2)? SelectionAfterUndo => null;
}

/// <summary>A cell's content and formatting as a value, so a change can be put back exactly.</summary>
internal sealed record CellData(
    string? Value, bool Bold, bool Italic, bool Underline, SheetCellAlignment Alignment, SheetNumberFormat Format,
    string? FontFamily, double? FontSize, string? Color, string? Background)
{
    public static CellData Empty { get; } = new(null, false, false, false, SheetCellAlignment.General, SheetNumberFormat.General, null, null, null, null);

    public static CellData From(SheetCell? c) => c is null
        ? Empty
        : new CellData(c.Value, c.Bold, c.Italic, c.Underline, c.Alignment, c.Format, c.FontFamily, c.FontSize, c.Color, c.Background);

    /// <summary>True when the cell holds nothing and has default formatting: it should not exist in the model.</summary>
    public bool IsBlank => this == Empty || (string.IsNullOrEmpty(Value) && this with { Value = null } == Empty);

    /// <summary>Writes this state to the sheet: creates, updates in place, or removes the cell.</summary>
    public void ApplyTo(Worksheet sheet, string address)
    {
        if (IsBlank)
        {
            sheet.Cells.Remove(address);
            return;
        }
        if (!sheet.Cells.TryGetValue(address, out var c) || c is null)
        {
            c = new SheetCell();
            sheet.Cells[address] = c;
        }
        c.Value = string.IsNullOrEmpty(Value) ? null : Value;
        c.Bold = Bold; c.Italic = Italic; c.Underline = Underline;
        c.Alignment = Alignment; c.Format = Format;
        c.FontFamily = FontFamily; c.FontSize = FontSize; c.Color = Color; c.Background = Background;
    }
}

/// <summary>Sets the content/formatting of several cells of one sheet.</summary>
internal sealed class SetCellsCommand : SpreadsheetCommand
{
    private readonly IList<Worksheet> _sheets;
    private readonly int _sheet;
    private readonly List<(string Address, CellData Before, CellData After)> _changes = new();
    private List<string>? _touched;

    public SetCellsCommand(IList<Worksheet> sheets, int sheetIndex)
    {
        _sheets = sheets;
        _sheet = sheetIndex;
    }

    /// <summary>The range to select after the command is applied.</summary>
    public (int R1, int C1, int R2, int C2)? SelectDo { get; set; }

    /// <summary>The range to select after the command is undone.</summary>
    public (int R1, int C1, int R2, int C2)? SelectUndo { get; set; }

    public int Count => _changes.Count;

    /// <summary>Records a change; ignored when the cell would not change.</summary>
    public void Add(string address, CellData after)
    {
        var sheet = _sheets[_sheet];
        sheet.Cells.TryGetValue(address, out var existing);
        var before = CellData.From(existing);
        if (before == after || (before.IsBlank && after.IsBlank)) return;
        _changes.Add((address, before, after));
        _touched = null;
    }

    public override void Do()
    {
        var sheet = _sheets[_sheet];
        foreach (var (address, _, after) in _changes) after.ApplyTo(sheet, address);
    }

    public override void Undo()
    {
        var sheet = _sheets[_sheet];
        for (var i = _changes.Count - 1; i >= 0; i--) _changes[i].Before.ApplyTo(sheet, _changes[i].Address);
    }

    public override IReadOnlyList<string> Touched => _touched ??= _changes.Select(c => c.Address).ToList();
    public override int SheetIndex => _sheet;
    public override (int R1, int C1, int R2, int C2)? SelectionAfterDo => SelectDo;
    public override (int R1, int C1, int R2, int C2)? SelectionAfterUndo => SelectUndo;
}

/// <summary>Adds a sheet at the end.</summary>
internal sealed class AddSheetCommand : SpreadsheetCommand
{
    private readonly IList<Worksheet> _sheets;
    private readonly Worksheet _sheet;
    private readonly int _at;
    private readonly int _before;

    public AddSheetCommand(IList<Worksheet> sheets, Worksheet sheet, int viewBefore)
    {
        _sheets = sheets;
        _sheet = sheet;
        _at = sheets.Count;
        _before = viewBefore;
    }

    public override void Do() => _sheets.Insert(Math.Min(_at, _sheets.Count), _sheet);
    public override void Undo() => _sheets.Remove(_sheet);
    public override bool Structural => true;
    public override int SheetAfterDo => _at;
    public override int SheetAfterUndo => Math.Max(0, Math.Min(_before, _sheets.Count - 1));
}

/// <summary>Removes a sheet; formulas that named it show #REF! until undo puts it back.</summary>
internal sealed class RemoveSheetCommand : SpreadsheetCommand
{
    private readonly IList<Worksheet> _sheets;
    private readonly Worksheet _sheet;
    private readonly int _at;
    private readonly int _viewBefore;

    public RemoveSheetCommand(IList<Worksheet> sheets, int index, int viewBefore)
    {
        _sheets = sheets;
        _sheet = sheets[index];
        _at = index;
        _viewBefore = viewBefore;
    }

    public override void Do() => _sheets.Remove(_sheet);
    public override void Undo() => _sheets.Insert(Math.Min(_at, _sheets.Count), _sheet);
    public override bool Structural => true;
    public override int SheetAfterDo
    {
        get
        {
            // The sheet that was shown is gone: show the one that took its place (or the new last one).
            if (_viewBefore == _at) return Math.Max(0, Math.Min(_at, _sheets.Count - 1));
            return _viewBefore > _at ? _viewBefore - 1 : _viewBefore;
        }
    }

    public override int SheetAfterUndo => _viewBefore;
}

/// <summary>Renames a sheet and the formulas that name it, through the engine's structural edit.</summary>
internal sealed class RenameSheetCommand : SpreadsheetCommand
{
    private readonly IReadOnlyList<Worksheet> _sheets;
    private readonly int _index;
    private readonly string _name;
    private EditUndo? _undo;

    public RenameSheetCommand(IReadOnlyList<Worksheet> sheets, int index, string name)
    {
        _sheets = sheets;
        _index = index;
        _name = name;
    }

    /// <summary>False when the engine refuses the name (blank, forbidden characters, or used).</summary>
    public bool Applicable(out string? reason)
    {
        reason = null;
        var n = (_name ?? "").Trim();
        if (n.Length == 0 || n.Length > 31 || n.IndexOfAny(new[] { '[', ']', ':', '*', '?', '/', '\\' }) >= 0) { reason = "invalid"; return false; }
        for (var i = 0; i < _sheets.Count; i++)
            if (i != _index && string.Equals(_sheets[i].Name, n, StringComparison.OrdinalIgnoreCase)) { reason = "duplicate"; return false; }
        return true;
    }

    public override void Do() => _undo = StructuralEdits.RenameSheet(_sheets, _index, _name);
    public override void Undo() { _undo?.Undo(); _undo = null; }
    public override bool Structural => true;
}

/// <summary>Moves a sheet one place left or right in the tab order.</summary>
internal sealed class MoveSheetCommand : SpreadsheetCommand
{
    private readonly IList<Worksheet> _sheets;
    private readonly int _from;
    private readonly int _to;

    public MoveSheetCommand(IList<Worksheet> sheets, int from, int to)
    {
        _sheets = sheets;
        _from = from;
        _to = to;
    }

    public override void Do() => Move(_from, _to);
    public override void Undo() => Move(_to, _from);
    private void Move(int a, int b)
    {
        var s = _sheets[a];
        _sheets.RemoveAt(a);
        _sheets.Insert(b, s);
    }

    public override bool Structural => true;
    public override int SheetAfterDo => _to;
    public override int SheetAfterUndo => _from;
}

/// <summary>
/// Wraps an engine structural edit (<c>StructuralEdits.InsertRows</c>, <c>DeleteColumns</c>, ...) as a command. Later waves
/// create one per insert, delete or sort: <c>new EditUndoCommand(sheetIndex, () =&gt; StructuralEdits.InsertRows(sheets, sheetIndex, at, n))</c>.
/// </summary>
internal sealed class EditUndoCommand : SpreadsheetCommand
{
    private readonly Func<EditUndo> _edit;
    private readonly int _sheet;
    private EditUndo? _undo;

    public EditUndoCommand(int sheetIndex, Func<EditUndo> edit)
    {
        _sheet = sheetIndex;
        _edit = edit;
    }

    public override void Do() => _undo = _edit();
    public override void Undo() { _undo?.Undo(); _undo = null; }
    public override bool Structural => true;
    public override int SheetIndex => _sheet;
    public override int SheetAfterDo => _sheet;
    public override int SheetAfterUndo => _sheet;
}
