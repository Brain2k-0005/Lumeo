using Microsoft.JSInterop;

namespace Lumeo;

// Selecting with the pointer. JS (Spreadsheet.attach) turns mouse and touch gestures into these calls: a press, the
// cell under the pointer while it drags, a double-click, and a context-menu request. A row of -1 is a column heading,
// a column of -1 is a row heading, and both -1 is the corner.
public partial class Spreadsheet
{
    private enum DragKind { Cell, Column, Row, All }

    private DragKind _drag = DragKind.Cell;

    /// <summary>
    /// Handles a press of the primary pointer button on the grid. Called by <c>Spreadsheet.attach</c>. A row of <c>-1</c> is a
    /// column heading, a column of <c>-1</c> is a row heading, and both set to <c>-1</c> is the corner, which selects every cell.
    /// While a formula is being typed, pressing a cell puts its reference into the formula instead.
    /// </summary>
    /// <param name="row">The zero-based row, or <c>-1</c>.</param>
    /// <param name="column">The zero-based column, or <c>-1</c>.</param>
    /// <param name="shift">Whether Shift was held, which extends the selection.</param>
    /// <returns>A task that completes once the selection has moved.</returns>
    [JSInvokable("PointerDown")]
    public async Task PointerDownAsync(int row, int column, bool shift)
    {
        if (_editing)
        {
            if (await TryInsertReferenceAsync(row, column))
            {
                _drag = DragKind.Cell;
                _referencePointing = true;
                StateHasChanged();
                return;
            }
            await CommitEditAsync(_editText);
        }
        _referencePointing = false;
        if (row >= RowCount) row = RowCount - 1;
        if (column >= ColCount) column = ColCount - 1;
        if (row < 0 && column < 0)
        {
            _drag = DragKind.All;
            SetSelection(_ar, _ac, 0, 0, RowCount - 1, ColCount - 1);
        }
        else if (row < 0)
        {
            _drag = DragKind.Column;
            if (shift) SetSelection(_ar, _ac, 0, Math.Min(_ac, column), RowCount - 1, Math.Max(_ac, column));
            else SetSelection(0, column, 0, column, RowCount - 1, column);
        }
        else if (column < 0)
        {
            _drag = DragKind.Row;
            if (shift) SetSelection(_ar, _ac, Math.Min(_ar, row), 0, Math.Max(_ar, row), ColCount - 1);
            else SetSelection(row, 0, row, 0, row, ColCount - 1);
        }
        else
        {
            _drag = DragKind.Cell;
            if (shift) SetSelection(_ar, _ac, Math.Min(_ar, row), Math.Min(_ac, column), Math.Max(_ar, row), Math.Max(_ac, column));
            else SelectCell(row, column);
        }
        _focusGrid = true;
        await CompleteInteractionAsync();
    }

    /// <summary>Extends the selection while the pointer is dragged across the grid. Called by <c>Spreadsheet.attach</c>.</summary>
    /// <param name="row">The zero-based row under the pointer, or <c>-1</c> over a column heading.</param>
    /// <param name="column">The zero-based column under the pointer, or <c>-1</c> over a row heading.</param>
    /// <returns>A task that completes once the selection has moved.</returns>
    [JSInvokable("PointerExtend")]
    public async Task PointerExtendAsync(int row, int column)
    {
        if (_editing)
        {
            if (_referencePointing) await ExtendReferenceAsync(row, column);
            return;
        }
        row = Math.Clamp(row, 0, RowCount - 1);
        column = Math.Clamp(column, 0, ColCount - 1);
        switch (_drag)
        {
            case DragKind.Cell:
                SetSelection(_ar, _ac, Math.Min(_ar, row), Math.Min(_ac, column), Math.Max(_ar, row), Math.Max(_ac, column));
                ScrollCellIntoView(row, column);
                break;
            case DragKind.Column:
                SetSelection(_ar, _ac, 0, Math.Min(_ac, column), RowCount - 1, Math.Max(_ac, column));
                break;
            case DragKind.Row:
                SetSelection(_ar, _ac, Math.Min(_ar, row), 0, Math.Max(_ar, row), ColCount - 1);
                break;
            default:
                return;
        }
        await CompleteInteractionAsync();
    }

    /// <summary>The pointer was released: announces the range that was selected. Called by <c>Spreadsheet.attach</c>.</summary>
    [JSInvokable("PointerUp")]
    public async Task PointerUpAsync()
    {
        _referencePointing = false;
        await CompleteInteractionAsync(announceSelection: true);
    }

    /// <summary>Starts editing a cell. Called by <c>Spreadsheet.attach</c> when the cell is double-clicked.</summary>
    /// <param name="row">The zero-based row.</param>
    /// <param name="column">The zero-based column.</param>
    /// <returns>A task that completes once the cell is being edited.</returns>
    [JSInvokable("PointerDoubleClick")]
    public async Task PointerDoubleClickAsync(int row, int column)
    {
        if (row < 0 || column < 0 || row >= RowCount || column >= ColCount) return;
        if (_editing) return;
        if (row != _ar || column != _ac || IsMultiCell) SelectCell(row, column);
        if (ReadOnly) { await CompleteInteractionAsync(); return; }
        await BeginEditAsync();
    }

    /// <summary>Selects the cell under the pointer before the context menu opens, unless it is already in the selection. Called by <c>Spreadsheet.attach</c>.</summary>
    /// <param name="row">The zero-based row, or <c>-1</c> on a column heading.</param>
    /// <param name="column">The zero-based column, or <c>-1</c> on a row heading.</param>
    /// <returns>A task that completes once the selection has moved.</returns>
    [JSInvokable("PointerContext")]
    public async Task PointerContextAsync(int row, int column)
    {
        if (_editing) return;
        var inside = row >= 0 && column >= 0 ? IsInSelection(row, column)
            : row < 0 && column >= 0 ? FullColumnSelection && column >= _c1 && column <= _c2
            : column < 0 && row >= 0 && FullRowSelection && row >= _r1 && row <= _r2;
        if (!inside) await PointerDownAsync(row, column, false);
        else await CompleteInteractionAsync();
    }

    private bool _referencePointing;
}
