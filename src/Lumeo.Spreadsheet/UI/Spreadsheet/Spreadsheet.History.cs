using Lumeo.SpreadsheetEngine;

namespace Lumeo;

// The command stack behind Ctrl+Z and Ctrl+Y.
//
// Every change to the workbook is an ISpreadsheetCommand. ExecuteAsync applies it, recalculates what depends on it,
// reports the changed cells through OnCellsChange and puts it on the stack. Later waves add their own commands
// (insert and delete rows, sort, resize, freeze, tables) and push them with ExecuteAsync; for the engine's structural
// edits wrap them in EditUndoCommand.
public partial class Spreadsheet
{
    private const int MaxHistory = 200;
    private readonly List<ISpreadsheetCommand> _undo = new();
    private readonly List<ISpreadsheetCommand> _redo = new();

    internal int UndoDepth => _undo.Count;
    internal int RedoDepth => _redo.Count;

    /// <summary>Applies a command, puts it on the undo stack, and reports the change. This is the one way to change the workbook.</summary>
    internal async Task ExecuteAsync(ISpreadsheetCommand command)
    {
        if (ReadOnly) return;
        command.Do();
        ApplyEffects(command, undo: false);
        _undo.Add(command);
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
        await ReportChangeAsync(command);
    }

    /// <summary>Undoes the last change.</summary>
    /// <returns>A task that completes once the change has been undone.</returns>
    public async Task UndoAsync()
    {
        if (ReadOnly || _undo.Count == 0) return;
        CancelEditSilently();
        var command = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        command.Undo();
        ApplyEffects(command, undo: true);
        _redo.Add(command);
        Announce(L["Spreadsheet.Undone"]);
        await ReportChangeAsync(command);
        await CompleteInteractionAsync();
    }

    /// <summary>Redoes the last change that was undone.</summary>
    /// <returns>A task that completes once the change has been redone.</returns>
    public async Task RedoAsync()
    {
        if (ReadOnly || _redo.Count == 0) return;
        CancelEditSilently();
        var command = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        command.Do();
        ApplyEffects(command, undo: false);
        _undo.Add(command);
        Announce(L["Spreadsheet.Redone"]);
        await ReportChangeAsync(command);
        await CompleteInteractionAsync();
    }

    private void ApplyEffects(ISpreadsheetCommand command, bool undo)
    {
        var calc = Calc;
        if (command.Structural) calc.Recalculate();
        else
        {
            foreach (var address in command.Touched) calc.CellChanged(command.SheetIndex, address);
            calc.RecalculateDirty();
        }
        var target = undo ? command.SheetAfterUndo : command.SheetAfterDo;
        if (target >= 0) ShowSheet(target);
        else ClampActiveSheet();
        if (command.Structural) _layoutDirty = true;
        var selection = undo ? command.SelectionAfterUndo : command.SelectionAfterDo;
        if (selection is { } s && (command.SheetIndex < 0 || command.SheetIndex == _active))
        {
            SetSelection(s.R1, s.C1, s.R1, s.C1, s.R2, s.C2);
            ScrollCellIntoView(s.R1, s.C1);
        }
        GridVersion++;
        BarVersion++;
        TabsVersion++;
    }

    private async Task ReportChangeAsync(ISpreadsheetCommand command)
    {
        if (OnCellsChanged.HasDelegate)
        {
            foreach (var child in command is CompositeCommand c ? c.Children : new[] { command })
            {
                if (child.Touched.Count == 0 || child.SheetIndex < 0 || child.SheetIndex >= Sheets.Count) continue;
                await OnCellsChanged.InvokeAsync(new SheetChangeEventArgs
                {
                    SheetIndex = child.SheetIndex,
                    Sheet = Sheets[child.SheetIndex],
                    Addresses = child.Touched.ToList(),
                });
            }
        }
        await FlushActiveSheetAsync();
        await RunAfterCommandHandlersAsync(command);
    }

    /// <summary>Recalculates every formula and redraws, after the workbook was changed from code.</summary>
    public void Refresh()
    {
        EnsureWorkbook();
        Calc.Recalculate();
        MarkTablesChanged();
        _layoutDirty = true;
        ClampSelectionToGrid();
        GridVersion++;
        BarVersion++;
        TabsVersion++;
        StateHasChanged();
    }
}

/// <summary>Several commands that undo and redo as one (a cut that clears the source and fills the destination).</summary>
internal sealed class CompositeCommand : SpreadsheetCommand
{
    private readonly List<ISpreadsheetCommand> _children;

    public CompositeCommand(IEnumerable<ISpreadsheetCommand> children) => _children = children.ToList();

    public IReadOnlyList<ISpreadsheetCommand> Children => _children;

    public override void Do() { foreach (var c in _children) c.Do(); }
    public override void Undo() { for (var i = _children.Count - 1; i >= 0; i--) _children[i].Undo(); }

    public override bool Structural => _children.Any(c => c.Structural) || _children.Select(c => c.SheetIndex).Distinct().Count() > 1;
    public override IReadOnlyList<string> Touched => _children.SelectMany(c => c.Touched).ToList();
    public override int SheetIndex => _children.Count > 0 ? _children[0].SheetIndex : -1;
    public override int SheetAfterDo => _children.Select(c => c.SheetAfterDo).FirstOrDefault(i => i >= 0, -1);
    public override int SheetAfterUndo => _children.Select(c => c.SheetAfterUndo).FirstOrDefault(i => i >= 0, -1);
    public override (int R1, int C1, int R2, int C2)? SelectionAfterDo => _children.Select(c => c.SelectionAfterDo).FirstOrDefault(s => s is not null);
    public override (int R1, int C1, int R2, int C2)? SelectionAfterUndo => _children.Select(c => c.SelectionAfterUndo).FirstOrDefault(s => s is not null);
}
