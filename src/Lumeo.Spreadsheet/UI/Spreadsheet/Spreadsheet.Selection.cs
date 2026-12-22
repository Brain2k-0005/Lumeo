using Lumeo.SpreadsheetEngine;

namespace Lumeo;

// The active cell, the selected range, and moving them with the keyboard.
//
// The selection is a rectangle (r1,c1)-(r2,c2) plus the active cell inside it. Shift+arrow moves the edge of the
// rectangle that is opposite the active cell, as in Excel. A row selection spans every column and a column selection
// every row, so Shift+Down on a selected row adds the next whole row.
public partial class Spreadsheet
{
    private int _ar, _ac;                 // the active cell (0-based)
    private int _r1, _c1, _r2, _c2;       // the selected range, ordered
    private string _lastNotified = "";

    /// <summary>The address of the active cell, where typing goes, such as <c>B3</c>.</summary>
    public string ActiveCell => CellAddress.Format(_ar, _ac);

    /// <summary>The selected range, such as <c>B3:D8</c>, or the active cell's address when only one cell is selected.</summary>
    public string SelectedRange => CellAddress.FormatRange(_r1, _c1, _r2, _c2);

    /// <summary>The sheet being shown.</summary>
    public Worksheet ActiveSheet => Sheets[Math.Clamp(_active, 0, Math.Max(0, Sheets.Count - 1))];

    internal (int R1, int C1, int R2, int C2) Selection => (_r1, _c1, _r2, _c2);
    internal int ActiveRow => _ar;
    internal int ActiveColumn => _ac;
    internal bool IsMultiCell => _r1 != _r2 || _c1 != _c2;
    internal bool IsInSelection(int row, int col) => row >= _r1 && row <= _r2 && col >= _c1 && col <= _c2;

    private bool FullRowSelection => _c1 == 0 && _c2 == ColCount - 1 && ColCount > 1;
    private bool FullColumnSelection => _r1 == 0 && _r2 == RowCount - 1 && RowCount > 1;

    /// <summary>Sets the active cell and the selected range, kept inside the grid. Marks the grid and formula bar for rendering.</summary>
    internal void SetSelection(int ar, int ac, int r1, int c1, int r2, int c2)
    {
        var rmax = RowCount - 1;
        var cmax = ColCount - 1;
        ar = Math.Clamp(ar, 0, rmax); ac = Math.Clamp(ac, 0, cmax);
        r1 = Math.Clamp(r1, 0, rmax); r2 = Math.Clamp(r2, 0, rmax);
        c1 = Math.Clamp(c1, 0, cmax); c2 = Math.Clamp(c2, 0, cmax);
        if (r1 > r2) (r1, r2) = (r2, r1);
        if (c1 > c2) (c1, c2) = (c2, c1);
        // the active cell always belongs to the range
        if (ar < r1 || ar > r2 || ac < c1 || ac > c2) { r1 = Math.Min(r1, ar); r2 = Math.Max(r2, ar); c1 = Math.Min(c1, ac); c2 = Math.Max(c2, ac); }
        if (ar == _ar && ac == _ac && r1 == _r1 && c1 == _c1 && r2 == _r2 && c2 == _c2) return;
        _ar = ar; _ac = ac; _r1 = r1; _c1 = c1; _r2 = r2; _c2 = c2;
        GridVersion++;
        BarVersion++;
    }

    internal void SelectCell(int row, int col)
    {
        row = Math.Clamp(row, 0, RowCount - 1);
        col = Math.Clamp(col, 0, ColCount - 1);
        SetSelection(row, col, row, col, row, col);
        ScrollCellIntoView(row, col);
    }

    /// <summary>Tells the app about a changed selection, once per change.</summary>
    internal async Task FlushSelectionAsync()
    {
        var key = _active + "|" + ActiveCell + "|" + SelectedRange;
        if (key == _lastNotified) return;
        _lastNotified = key;
        if (!OnSelectionChanged.HasDelegate) return;
        await OnSelectionChanged.InvokeAsync(new SheetSelectionEventArgs { SheetIndex = _active, ActiveCell = ActiveCell, Range = SelectedRange });
    }

    /// <summary>Renders what changed and reports the selection. Every interaction ends here.</summary>
    internal async Task CompleteInteractionAsync(bool announceSelection = false)
    {
        if (announceSelection && IsMultiCell) Announce(L["Spreadsheet.Selected", SelectedRange]);
        await FlushSelectionAsync();
        StateHasChanged();
    }

    // ── Public: select ───────────────────────────────────────────────────────────────────

    /// <summary>Selects a cell or range of the sheet being shown and scrolls it into view. The first corner becomes the active cell.</summary>
    /// <param name="range">A cell, such as <c>B3</c>, or a range, such as <c>B3:D8</c>.</param>
    /// <returns><c>true</c> when the address was valid.</returns>
    public async Task<bool> SelectAsync(string range)
    {
        if (!TryResolveRange(range, out var ar, out var ac, out var r1, out var c1, out var r2, out var c2)) return false;
        CancelEditSilently();
        SetSelection(ar, ac, r1, c1, r2, c2);
        ScrollCellIntoView(ar, ac);
        await CompleteInteractionAsync(announceSelection: true);
        return true;
    }

    /// <summary>Parses <c>B3</c> or <c>B3:D8</c> against the grid size; the first corner is the active cell.</summary>
    internal bool TryResolveRange(string? text, out int ar, out int ac, out int r1, out int c1, out int r2, out int c2)
    {
        ar = ac = r1 = c1 = r2 = c2 = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split(':');
        if (parts.Length > 2) return false;
        if (!CellAddress.TryParse(parts[0].Trim(), out ar, out ac)) return false;
        var br = ar; var bc = ac;
        if (parts.Length == 2 && !CellAddress.TryParse(parts[1].Trim(), out br, out bc)) return false;
        if (ar >= RowCount || br >= RowCount || ac >= ColCount || bc >= ColCount) return false;
        r1 = Math.Min(ar, br); r2 = Math.Max(ar, br);
        c1 = Math.Min(ac, bc); c2 = Math.Max(ac, bc);
        return true;
    }

    // ── Keyboard (not editing) ───────────────────────────────────────────────────────────

    private async Task HandleGridKeyAsync(string key, bool ctrl, bool shift, bool alt)
    {
        var lower = key.Length == 1 ? key.ToLowerInvariant() : key;
        if (ctrl && !alt)
        {
            switch (lower)
            {
                case "a": SetSelection(_ar, _ac, 0, 0, RowCount - 1, ColCount - 1); await CompleteInteractionAsync(true); return;
                case "z": if (shift) await RedoAsync(); else await UndoAsync(); return;
                case "y": await RedoAsync(); return;
                case "b": await ToggleFormatAsync(FormatFlag.Bold); return;
                case "i": await ToggleFormatAsync(FormatFlag.Italic); return;
                case "u": await ToggleFormatAsync(FormatFlag.Underline); return;
                case "c": await CopySelectionAsync(cut: false); return;
                case "x": await CopySelectionAsync(cut: true); return;
                case " ": SetSelection(_ar, _ac, 0, _c1, RowCount - 1, _c2); await CompleteInteractionAsync(true); return;
                case "Home": MoveTo(FirstVisibleRow(), 0, shift); await CompleteInteractionAsync(true); return;
                case "End": { var (mr, mc) = UsedBounds(); MoveTo(Math.Max(0, mr), Math.Max(0, mc), shift); await CompleteInteractionAsync(true); return; }
                case "ArrowUp": MoveEdge(-1, 0, shift); await CompleteInteractionAsync(true); return;
                case "ArrowDown": MoveEdge(1, 0, shift); await CompleteInteractionAsync(true); return;
                case "ArrowLeft": MoveEdge(0, _rtl ? 1 : -1, shift); await CompleteInteractionAsync(true); return;
                case "ArrowRight": MoveEdge(0, _rtl ? -1 : 1, shift); await CompleteInteractionAsync(true); return;
            }
            return;
        }
        if (key == " " && shift)
        {
            SetSelection(_ar, _ac, _r1, 0, _r2, ColCount - 1);
            await CompleteInteractionAsync(true);
            return;
        }
        switch (key)
        {
            case "ArrowUp": Step(-1, 0, shift); break;
            case "ArrowDown": Step(1, 0, shift); break;
            case "ArrowLeft": Step(0, _rtl ? 1 : -1, shift); break;
            case "ArrowRight": Step(0, _rtl ? -1 : 1, shift); break;
            case "PageUp": Step(-10, 0, shift); break;
            case "PageDown": Step(10, 0, shift); break;
            case "Home": MoveTo(MovingRow(shift), 0, shift); break;
            case "End":
                MoveTo(MovingRow(shift), LastFilledColumn(MovingRow(shift)), shift);
                break;
            case "F2":
            case "Enter":
                await BeginEditAsync();
                return;
            case "Delete":
            case "Backspace":
                await ClearSelectionAsync();
                return;
            default:
                return;
        }
        await CompleteInteractionAsync(true);
    }

    private int MovingRow(bool extend) => extend ? (_ar == _r1 ? _r2 : _r1) : _ar;
    private int MovingCol(bool extend) => extend ? (_ac == _c1 ? _c2 : _c1) : _ac;

    private void Step(int dr, int dc, bool extend)
    {
        // arrows and PgUp/PgDn count visible rows: a hidden row is passed over
        if (extend) ExtendTo(MoveVisibleRows(MovingRow(true), dr), MovingCol(true) + dc);
        else
        {
            var r = MoveVisibleRows(_ar, dr);
            var c = Math.Clamp(_ac + dc, 0, ColCount - 1);
            SelectCell(r, c);
        }
    }

    private void MoveTo(int row, int col, bool extend)
    {
        if (extend) ExtendTo(row, col); else SelectCell(row, col);
    }

    /// <summary>Moves the moving edge of the selection (or the active cell) to <paramref name="nr"/>, <paramref name="nc"/>.</summary>
    private void ExtendTo(int nr, int nc)
    {
        if (FullRowSelection && FullColumnSelection) return;
        nr = Math.Clamp(nr, 0, RowCount - 1);
        nc = Math.Clamp(nc, 0, ColCount - 1);
        var fullRows = FullRowSelection;
        var fullCols = FullColumnSelection;
        var r1 = fullCols ? 0 : Math.Min(_ar, nr);
        var r2 = fullCols ? RowCount - 1 : Math.Max(_ar, nr);
        var c1 = fullRows ? 0 : Math.Min(_ac, nc);
        var c2 = fullRows ? ColCount - 1 : Math.Max(_ac, nc);
        SetSelection(_ar, _ac, r1, c1, r2, c2);
        ScrollCellIntoView(fullCols ? _ar : nr, fullRows ? _ac : nc);
    }

    /// <summary>Ctrl+Arrow: to the edge of the block of filled cells, or to the next filled cell.</summary>
    private void MoveEdge(int dr, int dc, bool extend)
    {
        var r = MovingRow(extend);
        var c = MovingCol(extend);
        var nr = dr != 0 ? NextVisibleRow(r, dr) : r;       // hidden rows are not stops
        var nc = c + dc;
        if (nr < 0 || nr >= RowCount || nc < 0 || nc >= ColCount) return;
        if (HasValue(r, c) && HasValue(nr, nc))
        {
            r = nr; c = nc;
            while (true)
            {
                var pr = dr != 0 ? NextVisibleRow(r, dr) : r; var pc = c + dc;
                if (pr < 0 || pr >= RowCount || pc < 0 || pc >= ColCount || !HasValue(pr, pc)) break;
                r = pr; c = pc;
            }
        }
        else
        {
            r = nr; c = nc;
            while (!HasValue(r, c))
            {
                var pr = dr != 0 ? NextVisibleRow(r, dr) : r; var pc = c + dc;
                if (pr < 0 || pr >= RowCount || pc < 0 || pc >= ColCount) break;
                r = pr; c = pc;
            }
        }
        MoveTo(r, c, extend);
    }

    private bool HasValue(int row, int col) =>
        ActiveSheet.Cells.TryGetValue(CellAddress.Format(row, col), out var cell) && !string.IsNullOrEmpty(cell?.Value);

    private int LastFilledColumn(int row)
    {
        var last = -1;
        var prefix = row + 1;
        foreach (var kv in ActiveSheet.Cells)
        {
            if (string.IsNullOrEmpty(kv.Value?.Value)) continue;
            if (!CellAddress.TryParse(kv.Key, out var r, out var c) || r != row || c >= ColCount) continue;
            if (c > last) last = c;
        }
        _ = prefix;
        return last < 0 ? _ac : last;
    }

    /// <summary>
    /// Enter and Tab: moves the active cell down, up, right or left. Inside a selection of several cells it walks the
    /// selection and wraps, as in Excel; with one cell it moves and selects the neighbour.
    /// </summary>
    internal void AdvanceInSelection(int dr, int dc)
    {
        if (dr == 0 && dc == 0) return;
        if (!IsMultiCell)
        {
            SelectCell(dr != 0 ? MoveVisibleRows(_ar, dr) : _ar, _ac + dc);
            return;
        }
        var r = _ar + dr;
        var c = _ac + dc;
        if (dr != 0)
        {
            if (r > _r2) { r = _r1; c = _ac + 1; }
            else if (r < _r1) { r = _r2; c = _ac - 1; }
            if (c > _c2) c = _c1; else if (c < _c1) c = _c2;
        }
        else
        {
            if (c > _c2) { c = _c1; r = _ar + 1; }
            else if (c < _c1) { c = _c2; r = _ar - 1; }
            if (r > _r2) r = _r1; else if (r < _r1) r = _r2;
        }
        if (IsRowHidden(r)) r = NextVisibleRowWithin(r, dr >= 0 ? 1 : -1, _r1, _r2);
        SetSelection(r, c, _r1, _c1, _r2, _c2);
        ScrollCellIntoView(r, c);
    }

    // the nearest visible row from r (inclusive) in the direction, then the other one, inside the selection; r itself when none
    private int NextVisibleRowWithin(int r, int dir, int lo, int hi)
    {
        for (var i = r; i >= lo && i <= hi; i += dir) if (!IsRowHidden(i)) return i;
        for (var i = r; i >= lo && i <= hi; i -= dir) if (!IsRowHidden(i)) return i;
        return r;
    }
}
