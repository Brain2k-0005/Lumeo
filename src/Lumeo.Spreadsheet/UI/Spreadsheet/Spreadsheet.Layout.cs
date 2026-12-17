using System.Globalization;
using System.Text.RegularExpressions;
using Lumeo.SpreadsheetEngine;

namespace Lumeo;

// Sizes, the rendered window, and bringing a cell into view.
//
// The grid renders only the rows and columns in view plus an overscan, from the scroll position and the (known) row
// heights and column widths, so a sheet of 1000 rows stays as cheap to render as one of 30. JS reports the scroll
// position (Viewport) only when it leaves the rendered window, and .NET answers with the new window (setWindow).
public partial class Spreadsheet
{
    internal const int HeaderHeight = 24;
    internal const int RowHeaderWidth = 48;
    internal const int DefaultRowHeight = 24;
    private const int RowOverscan = 14;
    private const int ColumnOverscan = 3;
    internal const int MaxEagerColumns = 64;

    private SpreadsheetAxis? _rowAxis;
    private SpreadsheetAxis? _colAxis;
    private bool _layoutDirty = true;

    // The last scroll position and viewport size JS reported (defaults are used until it attaches, and in tests).
    private int _vpTop;
    private int _vpLeft;
    private int _vpW = 1024;
    private int _vpH = 480;
    private bool _rtl;
    private bool _scrollRequested;

    /// <summary>Whether the grid is laid out right to left, as JS last reported.</summary>
    internal bool IsRtl => _rtl;

    /// <summary>The number of rows, kept in range.</summary>
    internal int RowCount => Math.Clamp(Rows, 1, CellAddress.MaxRows);

    /// <summary>The number of columns, kept in range.</summary>
    internal int ColCount => Math.Clamp(Columns, 1, CellAddress.MaxColumns);

    /// <summary>Marks the row heights and column widths as changed, so they are read from the sheet again. Call it after changing <c>ColumnWidths</c>, <c>RowHeights</c> or the frozen panes from code.</summary>
    internal void InvalidateLayout()
    {
        _layoutDirty = true;
        GridVersion++;
    }

    internal SpreadsheetAxis RowAxis { get { EnsureLayout(); return _rowAxis!; } }
    internal SpreadsheetAxis ColAxis { get { EnsureLayout(); return _colAxis!; } }

    private void EnsureLayout()
    {
        if (!_layoutDirty && _rowAxis is not null && _colAxis is not null) return;
        var sheet = ActiveSheet;
        var rowOverrides = new List<KeyValuePair<int, int>>();
        foreach (var kv in sheet.RowHeights)
            if (kv.Key >= 1) rowOverrides.Add(new(kv.Key - 1, Math.Clamp(kv.Value, 16, 400)));
        AddAutoRowHeights(sheet, rowOverrides);   // rows grow with a larger text size (toolbar feature); explicit heights win
        var colOverrides = new List<KeyValuePair<int, int>>();
        foreach (var kv in sheet.ColumnWidths)
            if (CellAddress.TryParseColumn(kv.Key, out var col)) colOverrides.Add(new(col, Math.Clamp(kv.Value, 24, 1000)));
        if (HiddenRowPredicates.Count > 0)
        {
            // a hidden row has no height; it stays in the axis so every index and the scrollbar keep their meaning
            rowOverrides.RemoveAll(kv => IsRowHidden(kv.Key));
            for (var r = 0; r < RowCount; r++)
                if (IsRowHidden(r)) rowOverrides.Add(new(r, 0));
        }
        _rowAxis = new SpreadsheetAxis(RowCount, DefaultRowHeight, rowOverrides, allowZero: true);
        _colAxis = new SpreadsheetAxis(ColCount, Math.Clamp(ColumnWidth, 24, 1000), colOverrides);
        _layoutDirty = false;
    }

    /// <summary>The number of frozen rows of the sheet being shown, kept in range.</summary>
    internal int FrozenRows => Math.Clamp(ActiveSheet.FrozenRows, 0, RowCount);

    /// <summary>The number of frozen columns of the sheet being shown, kept in range.</summary>
    internal int FrozenColumns => Math.Clamp(ActiveSheet.FrozenColumns, 0, ColCount);

    /// <summary>The rows and columns the grid renders: the frozen ones plus the window around the viewport.</summary>
    internal readonly record struct RenderWindow(int FirstRow, int LastRow, int FirstCol, int LastCol, int FrozenRows, int FrozenCols);

    internal RenderWindow ComputeWindow()
    {
        var rows = RowAxis;
        var cols = ColAxis;
        var fr = FrozenRows;
        var fc = FrozenColumns;
        var frozenH = rows.Offset(fr);
        var frozenW = cols.Offset(fc);

        // Content coordinates: the rows area starts HeaderHeight below the top of the scrollable content.
        var topPx = Math.Max(0, _vpTop) + frozenH;
        var bottomPx = Math.Max(0, _vpTop) + Math.Max(0, _vpH - HeaderHeight);
        var leftPx = Math.Max(0, _vpLeft) + frozenW;
        var rightPx = Math.Max(0, _vpLeft) + Math.Max(0, _vpW - RowHeaderWidth);

        var firstRow = Math.Max(fr, rows.IndexAt(topPx) - RowOverscan);
        var lastRow = Math.Min(RowCount - 1, rows.IndexAt(bottomPx) + RowOverscan);
        // A sheet of up to MaxEagerColumns columns renders every column (horizontal scrolling then never asks the server for anything);
        // wider sheets render the columns in view plus an overscan.
        var firstCol = ColCount <= MaxEagerColumns ? fc : Math.Max(fc, cols.IndexAt(leftPx) - ColumnOverscan);
        var lastCol = ColCount <= MaxEagerColumns ? ColCount - 1 : Math.Min(ColCount - 1, cols.IndexAt(rightPx) + ColumnOverscan);
        if (lastRow < firstRow) lastRow = firstRow - 1;
        if (lastCol < firstCol) lastCol = firstCol - 1;
        return new RenderWindow(firstRow, lastRow, firstCol, lastCol, fr, fc);
    }

    /// <summary>The pixel bounds of what is rendered, which JS compares with the scroll position to know when to ask for a new window.</summary>
    internal object WindowForJs(RenderWindow w)
    {
        var rows = RowAxis;
        var cols = ColAxis;
        var totalH = HeaderHeight + rows.Total;
        var totalW = RowHeaderWidth + cols.Total;
        var atTop = w.FirstRow <= w.FrozenRows;
        var atBottom = w.LastRow >= RowCount - 1;
        var atStart = w.FirstCol <= w.FrozenCols;
        var atEnd = w.LastCol >= ColCount - 1;
        return new
        {
            top = atTop ? 0 : HeaderHeight + rows.Offset(w.FirstRow),
            bottom = atBottom ? totalH : HeaderHeight + rows.Offset(w.LastRow + 1),
            left = atStart ? 0 : RowHeaderWidth + cols.Offset(w.FirstCol),
            right = atEnd ? totalW : RowHeaderWidth + cols.Offset(w.LastCol + 1),
            totalH,
            totalW,
            marginY = RowOverscan / 2 * DefaultRowHeight,
            marginX = ColumnOverscan * Math.Max(24, cols.DefaultSize) / 2,
        };
    }

    /// <summary>
    /// Scrolls the grid, if needed, so a cell is fully in view, keeping clear of the sticky headings and frozen panes.
    /// The new position is applied to the render window at once and sent to JS after the render.
    /// </summary>
    internal void ScrollCellIntoView(int row, int col)
    {
        var rows = RowAxis;
        var cols = ColAxis;
        var fr = FrozenRows;
        var fc = FrozenColumns;
        var changed = false;

        if (row >= fr)
        {
            var frozenH = rows.Offset(fr);
            var cellTop = rows.Offset(row);                    // rows-area coordinates
            var cellBottom = cellTop + rows.Size(row);
            var visTop = _vpTop + frozenH;
            var visBottom = _vpTop + Math.Max(0, _vpH - HeaderHeight);
            if (cellTop < visTop) { _vpTop = (int)Math.Max(0, cellTop - frozenH); changed = true; }
            else if (cellBottom > visBottom) { _vpTop = (int)Math.Max(0, cellBottom - Math.Max(0, _vpH - HeaderHeight)); changed = true; }
        }
        if (col >= fc)
        {
            var frozenW = cols.Offset(fc);
            var cellLeft = cols.Offset(col);
            var cellRight = cellLeft + cols.Size(col);
            var visLeft = _vpLeft + frozenW;
            var visRight = _vpLeft + Math.Max(0, _vpW - RowHeaderWidth);
            if (cellLeft < visLeft) { _vpLeft = (int)Math.Max(0, cellLeft - frozenW); changed = true; }
            else if (cellRight > visRight) { _vpLeft = (int)Math.Max(0, cellRight - Math.Max(0, _vpW - RowHeaderWidth)); changed = true; }
        }
        if (changed) _scrollRequested = true;
    }

    private static readonly Regex SafeLength = new(@"^[0-9a-zA-Z.%()+\-*/, ]{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>The <see cref="Height"/> parameter as a CSS length, falling back to the default when it is not a plain length.</summary>
    internal string SafeHeight => !string.IsNullOrWhiteSpace(Height) && SafeLength.IsMatch(Height) ? Height.Trim() : "24rem";

    // ── Cell geometry, shared with the grid ──────────────────────────────────────────────

    /// <summary>The bounds of the cells that have content, as (maxRow, maxCol), or (-1,-1) when the sheet is empty.</summary>
    internal (int Row, int Col) UsedBounds(Worksheet? sheet = null)
    {
        sheet ??= ActiveSheet;
        var maxR = -1;
        var maxC = -1;
        foreach (var kv in sheet.Cells)
        {
            if (string.IsNullOrEmpty(kv.Value?.Value)) continue;
            if (!CellAddress.TryParse(kv.Key, out var r, out var c)) continue;
            if (r > maxR) maxR = r;
            if (c > maxC) maxC = c;
        }
        return (maxR, maxC);
    }

    /// <summary>The text a cell shows for the given sheet position, in the current culture.</summary>
    internal string DisplayAt(int sheet, int row, int col) => _calc!.GetDisplayText(sheet, row, col, CultureInfo.CurrentCulture);
}
