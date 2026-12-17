using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Microsoft.JSInterop;

namespace Lumeo;

// Typing and editing a cell, and the commands that change cell contents and formatting.
//
// The in-cell editor is an uncontrolled <input>: while the user types, nothing goes to the server. JS holds the first
// keystrokes until the field exists (BeginTyping), and sends the field's text along with the key that ends the edit
// (Enter, Tab, Escape, or an arrow after typing). Only while a formula is being typed does .NET see the text early,
// because a click on another cell then inserts that cell's reference into it (SyncEdit, PointerDown).
public partial class Spreadsheet
{
    private bool _editing;
    private bool _editTyping;          // started by typing: arrow keys end the edit
    private string _editInit = "";
    private string _editText = "";     // the text as JS last reported it
    private int _editCaret;
    private int _editRow, _editCol;
    private (int Start, int Length)? _refSpan;
    private string? _refExpected;
    private (int Row, int Col)? _refAnchor;

    internal bool IsEditing => _editing;
    internal string EditInit => _editInit;
    internal bool EditStartedByTyping => _editTyping;
    internal string EditText => _editText;
    internal int EditRow => _editRow;
    internal int EditColumn => _editCol;

    /// <summary>Counts finished edits. The formula bar's content field is mirrored from the cell editor in the browser, so it is replaced (keyed on this) when an edit ends and shows the cell's own contents again.</summary>
    internal int EditEpoch { get; private set; }

    /// <summary>Enter in the formula bar while a cell is being edited in the grid: keeps the text and stays on the cell.</summary>
    internal async Task CommitEditFromBarAsync()
    {
        if (!_editing) return;
        var text = _scroll.Id is not null ? await Interop.ReadEditorAsync(_scroll) : null;
        await CommitEditAsync(text ?? _editText);
        await CompleteInteractionAsync();
    }

    /// <summary>Escape in the formula bar while a cell is being edited in the grid: throws the text away.</summary>
    internal async Task CancelEditFromBarAsync()
    {
        if (!_editing) return;
        CancelEditSilently();
        _focusGrid = true;
        await CompleteInteractionAsync();
    }

    /// <summary>The raw contents of the active cell: what the formula bar shows.</summary>
    internal string ActiveRaw => RawValue(_ar, _ac);

    /// <summary>Keeps text typed into the formula bar's content field in the cell it was typed for.</summary>
    internal async Task CommitFormulaBarAsync(string text, int sheet, int row, int col)
    {
        if (ReadOnly || sheet < 0 || sheet >= Sheets.Count) return;
        await SetTypedValueAsync(sheet, row, col, text);
        await CompleteInteractionAsync();
    }

    // ── Starting an edit ─────────────────────────────────────────────────────────────────

    private void StartEdit(string initial, bool typing)
    {
        _editing = true;
        _editTyping = typing;
        _editInit = initial;
        _editText = initial;
        _editCaret = initial.Length;
        _editRow = _ar;
        _editCol = _ac;
        _refSpan = null;
        _refExpected = null;
        _refAnchor = null;
        _focusEditor = true;
        GridVersion++;
    }

    private string RawValue(int row, int col) =>
        ActiveSheet.Cells.TryGetValue(CellAddress.Format(row, col), out var cell) ? cell?.Value ?? "" : "";

    /// <summary>Edits the active cell with the caret after its contents (Enter, F2, double-click).</summary>
    internal async Task BeginEditAsync()
    {
        if (ReadOnly || _editing) return;
        StartEdit(RawValue(_ar, _ac), typing: false);
        await CompleteInteractionAsync();
    }

    /// <summary>Starts editing after the user types a character into the grid. Called by <c>Spreadsheet.attach</c>, which holds the typed characters until the cell's field is ready, then puts them in.</summary>
    /// <returns>A task that completes once the cell's field is shown.</returns>
    [JSInvokable("BeginTyping")]
    public async Task BeginTypingAsync()
    {
        if (ReadOnly || _editing)
        {
            if (_scroll.Id is not null) await Interop.EndTypingAsync(_scroll);
            return;
        }
        StartEdit("", typing: true);
        await CompleteInteractionAsync();
    }

    /// <summary>Remembers the text and caret of the cell editor, so a click on another cell can insert a reference at the right place. Called by <c>Spreadsheet.attach</c> just before a pointer press while a formula is typed.</summary>
    [JSInvokable("SyncEdit")]
    public void SyncEdit(string? text, int caret)
    {
        if (!_editing) return;
        _editText = text ?? "";
        _editCaret = Math.Clamp(caret, 0, _editText.Length);
        if (_refSpan is not null && _editText != _refExpected) { _refSpan = null; _refAnchor = null; }
    }

    // ── The keys that end or steer an edit ───────────────────────────────────────────────

    /// <summary>
    /// A key pressed in the grid or its cell editor. Called by <c>Spreadsheet.attach</c> for the keys the spreadsheet handles
    /// (the others, Tab included, are left to the browser so focus is never trapped).
    /// </summary>
    /// <param name="key">The <c>KeyboardEvent.key</c>.</param>
    /// <param name="ctrl">Whether Ctrl or Command was held.</param>
    /// <param name="shift">Whether Shift was held.</param>
    /// <param name="alt">Whether Alt was held.</param>
    /// <param name="editText">The cell editor's text when the key was pressed in it.</param>
    [JSInvokable("KeyDown")]
    public Task KeyDownAsync(string key, bool ctrl, bool shift, bool alt, string? editText = null) =>
        KeyDownCoreAsync(new SpreadsheetKeyEvent(key, ctrl, shift, alt, false, _editing), editText);

    /// <summary>Offers the key to the registered key handlers, then to the built-in handling.</summary>
    internal async Task KeyDownCoreAsync(SpreadsheetKeyEvent e, string? editText = null)
    {
        var (key, ctrl, shift, alt) = (e.Key, e.Ctrl, e.Shift, e.Alt);
        if (KeyHandlers.Count > 0)
            foreach (var handler in KeyHandlers.ToArray())
                if (await handler(e)) return;
        if (_editing) await HandleEditKeyAsync(key, shift, editText);
        else await HandleGridKeyAsync(key, ctrl, shift, alt);
    }

    private async Task HandleEditKeyAsync(string key, bool shift, string? editText)
    {
        var text = editText ?? _editText;
        switch (key)
        {
            case "Escape":
                CancelEditSilently();
                _focusGrid = true;
                await CompleteInteractionAsync();
                return;
            case "Enter":
                await CommitEditAsync(text);
                AdvanceInSelection(shift ? -1 : 1, 0);
                break;
            case "Tab":
                await CommitEditAsync(text);
                AdvanceInSelection(0, shift ? -1 : 1);
                break;
            case "ArrowUp":
            case "ArrowDown":
            case "ArrowLeft":
            case "ArrowRight":
                if (!_editTyping) return;
                await CommitEditAsync(text);
                var dr = key == "ArrowUp" ? -1 : key == "ArrowDown" ? 1 : 0;
                var dc = key == "ArrowLeft" ? (_rtl ? 1 : -1) : key == "ArrowRight" ? (_rtl ? -1 : 1) : 0;
                SelectCell(_ar + dr, _ac + dc);
                break;
            default:
                return;
        }
        await CompleteInteractionAsync(announceSelection: false);
    }

    /// <summary>Stores the editor's text in the cell it was started on and leaves edit mode. The caller moves the selection.</summary>
    internal async Task CommitEditAsync(string? text)
    {
        if (!_editing) return;
        var row = _editRow;
        var col = _editCol;
        _editing = false;
        _refSpan = null;
        _refAnchor = null;
        _focusGrid = true;
        GridVersion++;
        EditEpoch++;
        BarVersion++;
        if (!ReadOnly) await SetTypedValueAsync(_active, row, col, text ?? "");
    }

    /// <summary>Leaves edit mode and throws the typed text away.</summary>
    internal void CancelEditSilently()
    {
        if (!_editing) return;
        _editing = false;
        _refSpan = null;
        _refAnchor = null;
        GridVersion++;
        EditEpoch++;
        BarVersion++;
    }

    // ── Setting values ───────────────────────────────────────────────────────────────────

    /// <summary>Stores what a person typed into one cell as a command: numbers parsed in the app's culture, kept invariant.</summary>
    private async Task SetTypedValueAsync(int sheetIndex, int row, int col, string typed)
    {
        var stored = SpreadsheetInput.ToStored(typed, CultureInfo.CurrentCulture, out var percent);
        var cmd = new SetCellsCommand(Sheets, sheetIndex) { SelectUndo = (row, col, row, col) };
        var addr = CellAddress.Format(row, col);
        Sheets[sheetIndex].Cells.TryGetValue(addr, out var existing);
        var before = CellData.From(existing);
        var after = before with { Value = stored };
        if (percent && before.Format == SheetNumberFormat.General) after = after with { Format = SheetNumberFormat.Percent };
        cmd.Add(addr, after);
        if (cmd.Count > 0) await ExecuteAsync(cmd);
    }

    /// <summary>Sets a cell's contents as if the user had typed them, so the change can be undone and is reported through <c>OnCellsChange</c>.</summary>
    /// <param name="address">The cell, such as <c>B3</c>.</param>
    /// <param name="value">A number, text, or formula starting with <c>=</c>, or <c>null</c> to empty the cell. A number is read in the current culture.</param>
    /// <param name="sheetIndex">The sheet's index, or <c>null</c> for the sheet being shown.</param>
    /// <returns><c>true</c> when the address and sheet were valid and the spreadsheet is not read-only.</returns>
    public async Task<bool> SetCellAsync(string address, string? value, int? sheetIndex = null)
    {
        var index = sheetIndex ?? _active;
        if (ReadOnly || index < 0 || index >= Sheets.Count || !CellAddress.TryParse(address, out var row, out var col)) return false;
        await SetTypedValueAsync(index, row, col, value ?? "");
        await CompleteInteractionAsync();
        return true;
    }

    // ── Clearing and formatting ──────────────────────────────────────────────────────────

    /// <summary>The cells that exist inside a range, found from whichever is smaller: the range or the sheet's cells.</summary>
    internal IEnumerable<(string Address, int Row, int Col)> ExistingCellsIn(Worksheet sheet, int r1, int c1, int r2, int c2)
    {
        var area = (long)(r2 - r1 + 1) * (c2 - c1 + 1);
        if (area <= sheet.Cells.Count)
        {
            for (var r = r1; r <= r2; r++)
                for (var c = c1; c <= c2; c++)
                {
                    var a = CellAddress.Format(r, c);
                    if (sheet.Cells.ContainsKey(a)) yield return (a, r, c);
                }
        }
        else
        {
            foreach (var kv in sheet.Cells.ToList())
                if (CellAddress.TryParse(kv.Key, out var r, out var c) && r >= r1 && r <= r2 && c >= c1 && c <= c2)
                    yield return (kv.Key, r, c);
        }
    }

    /// <summary>Empties the selected cells, keeping their formatting.</summary>
    internal async Task ClearSelectionAsync()
    {
        if (ReadOnly) return;
        var sheet = ActiveSheet;
        if (!WithinCap(Math.Min((long)(_r2 - _r1 + 1) * (_c2 - _c1 + 1), sheet.Cells.Count))) { await CompleteInteractionAsync(); return; }
        var cmd = new SetCellsCommand(Sheets, _active) { SelectDo = Selection, SelectUndo = Selection };
        foreach (var (addr, row, _) in ExistingCellsIn(sheet, _r1, _c1, _r2, _c2))
        {
            if (IsRowHidden(row)) continue;   // as in Excel, rows a filter hides are left alone
            var data = CellData.From(sheet.Cells[addr]);
            if (!string.IsNullOrEmpty(data.Value)) cmd.Add(addr, data with { Value = null });
        }
        if (cmd.Count == 0) { await CompleteInteractionAsync(); return; }
        await ExecuteAsync(cmd);
        Announce(L["Spreadsheet.Cleared", SelectedRange]);
        await CompleteInteractionAsync();
    }

    /// <summary>The most cells one operation (fill, paste, clear, formatting, copy) works on. Past it the operation is refused and announced, so a huge selection cannot make the server do unbounded work.</summary>
    internal const int MaxOperationCells = 100_000;

    /// <summary>True when an operation over <paramref name="area"/> cells is allowed; otherwise announces the refusal.</summary>
    internal bool WithinCap(long area)
    {
        if (area <= MaxOperationCells) return true;
        Announce(L["Spreadsheet.TooLarge", MaxOperationCells.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)]);
        return false;
    }

    internal enum FormatFlag { Bold, Italic, Underline }

    /// <summary>Ctrl+B, Ctrl+I, Ctrl+U: sets the flag on every selected cell, or clears it when the active cell already has it.</summary>
    private Task ToggleFormatAsync(FormatFlag flag)
    {
        var active = CellData.From(ActiveSheet.Cells.GetValueOrDefault(ActiveCell));
        var on = flag switch { FormatFlag.Bold => !active.Bold, FormatFlag.Italic => !active.Italic, _ => !active.Underline };
        return ApplyToSelectionAsync(d => flag switch
        {
            FormatFlag.Bold => d with { Bold = on },
            FormatFlag.Italic => d with { Italic = on },
            _ => d with { Underline = on },
        });
    }

    /// <summary>
    /// Applies a change to every selected cell as one undoable step. This is how formatting is applied: the toolbar buttons
    /// of a later wave call it with their own change (alignment, number format, font, colours). Cells that do not exist are
    /// created unless the selection is very large, in which case only existing cells change.
    /// </summary>
    internal async Task ApplyToSelectionAsync(Func<CellData, CellData> change)
    {
        if (ReadOnly) return;
        var sheet = ActiveSheet;
        var cmd = new SetCellsCommand(Sheets, _active) { SelectUndo = Selection };
        var area = (long)(_r2 - _r1 + 1) * (_c2 - _c1 + 1);
        if (!WithinCap(area)) { await CompleteInteractionAsync(); return; }
        if (area <= MaxOperationCells)
        {
            foreach (var r in VisibleRowsIn(_r1, _r2))   // rows a filter hides are left alone, as in Excel
                for (var c = _c1; c <= _c2; c++)
                {
                    var a = CellAddress.Format(r, c);
                    cmd.Add(a, change(CellData.From(sheet.Cells.GetValueOrDefault(a))));
                }
        }
        if (cmd.Count > 0) await ExecuteAsync(cmd);
        await CompleteInteractionAsync();
    }

    // ── Pointing at cells while typing a formula ─────────────────────────────────────────

    private static bool CanInsertReferenceAt(string text, int caret)
    {
        if (text.Length == 0 || text[0] != '=') return false;
        var i = Math.Min(caret, text.Length) - 1;
        while (i >= 0 && text[i] == ' ') i--;
        if (i < 0) return false;
        return "=+-*/^&(,<>;:".IndexOf(text[i]) >= 0;
    }

    /// <summary>When a formula is being typed and the caret is where a reference may go, inserts the cell's reference; returns whether it did.</summary>
    private async Task<bool> TryInsertReferenceAsync(int row, int col)
    {
        if (!_editing || row < 0 || col < 0 || !_editText.StartsWith('=')) return false;
        int start, end;
        if (_refSpan is { } sp && _editCaret == sp.Start + sp.Length) { start = sp.Start; end = sp.Start + sp.Length; }
        else if (CanInsertReferenceAt(_editText, _editCaret)) { start = end = _editCaret; }
        else return false;
        _refAnchor = (row, col);
        await ReplaceReferenceAsync(start, end, CellAddress.Format(row, col));
        return true;
    }

    private async Task ReplaceReferenceAsync(int start, int end, string reference)
    {
        var text = _editText[..start] + reference + _editText[end..];
        _editText = text;
        _editCaret = start + reference.Length;
        _refSpan = (start, reference.Length);
        _refExpected = text;
        if (_scroll.Id is not null) await Interop.SetEditorAsync(_scroll, text, _editCaret);
    }

    /// <summary>Extends the reference being pointed at to a range while the pointer is dragged.</summary>
    private async Task ExtendReferenceAsync(int row, int col)
    {
        if (_refSpan is not { } sp || _refAnchor is not { } a || row < 0 || col < 0) return;
        var r1 = Math.Min(a.Row, row); var r2 = Math.Max(a.Row, row);
        var c1 = Math.Min(a.Col, col); var c2 = Math.Max(a.Col, col);
        await ReplaceReferenceAsync(sp.Start, sp.Start + sp.Length, CellAddress.FormatRange(r1, c1, r2, c2));
    }
}
