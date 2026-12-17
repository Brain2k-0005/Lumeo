using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Lumeo;

// Column widths and row heights: dragging the edge of a heading, fitting to the contents, the stepwise menu entries,
// and the methods for code. Sizes live on the sheet (ColumnWidths keyed by column letters, RowHeights keyed by row number,
// both in pixels) and every change is one undoable command; a drag is one step however far it moves.
//
// How "fit" measures: the widest text of a column is measured in the browser with the grid's own font (canvas measureText),
// per distinct text and style, so it is exact for what is on the sheet, off-screen rows included. When the browser module is
// not available the width is estimated from the number of characters (7 px per character at the default size). A row has no
// wrapped text, so its fit is computed from the largest font size in it (line height 1.35 plus padding), never measured.
public partial class Spreadsheet
{
    internal const int MinColumnWidth = 24;
    internal const int MaxColumnWidth = 1000;
    internal const int MinRowHeight = 16;
    internal const int MaxRowHeight = 400;
    internal const int ColumnStep = 20;
    internal const int RowStep = 8;

    /// <summary>Space a fitted column keeps around its widest text: the cell's 6 px padding on both sides, the border and a little slack.</summary>
    private const int FitPadding = 16;
    private const double DefaultFontPx = 13;
    private const int MaxFitItems = 4000;

    // ── Handles ───────────────────────────────────────────────────────────────────────────

    private static readonly RenderFragment ColumnHandle = b =>
    {
        b.OpenElement(0, "span");
        b.AddAttribute(1, "class", "ss-rsz ss-rsz-c");
        b.AddAttribute(2, "data-rsz", "c");
        b.AddAttribute(3, "aria-hidden", "true");
        b.CloseElement();
    };

    private static readonly RenderFragment RowHandle = b =>
    {
        b.OpenElement(0, "span");
        b.AddAttribute(1, "class", "ss-rsz ss-rsz-r");
        b.AddAttribute(2, "data-rsz", "r");
        b.AddAttribute(3, "aria-hidden", "true");
        b.CloseElement();
    };

    // ── Which columns and rows ────────────────────────────────────────────────────────────

    /// <summary>The selected columns, or none (announced) when the selection is too wide.</summary>
    internal List<int> SelectedColumns()
    {
        var count = _c2 - _c1 + 1;
        return WithinCap(count) ? Enumerable.Range(_c1, count).ToList() : new List<int>();
    }

    /// <summary>The selected rows that are shown, or none (announced) when the selection is too tall.</summary>
    internal List<int> SelectedRows()
    {
        var count = _r2 - _r1 + 1;
        return WithinCap(count) ? VisibleRowsIn(_r1, _r2).ToList() : new List<int>();
    }

    // ── From the handles and from code ────────────────────────────────────────────────────

    /// <summary>Sets a column's width after the user drags the edge of its heading. Called by <c>Spreadsheet.attach</c>.</summary>
    /// <param name="column">The zero-based column.</param>
    /// <param name="width">The new width, in pixels.</param>
    [JSInvokable("ResizeColumn")]
    public void ResizeColumn(int column, int width) => _ = InvokeAsync(() => ResizeColumnAsync(column, width));

    /// <summary>Sets a row's height after the user drags the edge of its heading. Called by <c>Spreadsheet.attach</c>.</summary>
    /// <param name="row">The zero-based row.</param>
    /// <param name="height">The new height, in pixels.</param>
    [JSInvokable("ResizeRow")]
    public void ResizeRow(int row, int height) => _ = InvokeAsync(() => ResizeRowAsync(row, height));

    internal async Task ResizeColumnAsync(int column, int width)
    {
        if (ReadOnly || column < 0 || column >= ColCount) return;
        // dragging the edge of a heading that is part of a selection of whole columns resizes all of them
        var cols = FullColumnSelection && _c2 > _c1 && column >= _c1 && column <= _c2 ? SelectedColumns() : new List<int> { column };
        await SetColumnWidthsAsync(cols.Select(c => (c, (int?)width)).ToList());
    }

    internal async Task ResizeRowAsync(int row, int height)
    {
        if (ReadOnly || row < 0 || row >= RowCount) return;
        var rows = FullRowSelection && _r2 > _r1 && row >= _r1 && row <= _r2 ? SelectedRows() : new List<int> { row };
        await SetRowHeightsAsync(rows.Select(r => (r, (int?)height)).ToList());
    }

    /// <summary>Sets the width of a column on the sheet being shown.</summary>
    /// <param name="column">The column's letters, such as <c>B</c>.</param>
    /// <param name="width">The width in pixels, kept between 24 and 1000.</param>
    /// <returns><c>true</c> when the column was valid.</returns>
    public bool SetColumnWidth(string column, int width)
    {
        if (ReadOnly || string.IsNullOrWhiteSpace(column)) return false;
        var letters = column.Trim();
        if (!CellAddress.TryParseColumn(letters, out var c) || c >= ColCount) return false;
        _ = InvokeAsync(() => SetColumnWidthsAsync(new List<(int, int?)> { (c, width) }));
        return true;
    }

    /// <summary>Sets the height of a row on the sheet being shown.</summary>
    /// <param name="row">The row number, starting at 1.</param>
    /// <param name="height">The height in pixels, kept between 16 and 400.</param>
    /// <returns><c>true</c> when the row was valid.</returns>
    public bool SetRowHeight(int row, int height)
    {
        if (ReadOnly || row < 1 || row > RowCount) return false;
        _ = InvokeAsync(() => SetRowHeightsAsync(new List<(int, int?)> { (row - 1, height) }));
        return true;
    }

    /// <summary>One undoable step that sets the width of each column (<c>null</c> goes back to the default).</summary>
    internal async Task SetColumnWidthsAsync(IReadOnlyList<(int Column, int? Width)> targets)
    {
        if (ReadOnly || targets.Count == 0) return;
        var sheet = ActiveSheet;
        var changes = new List<SizeChange>();
        foreach (var (c, w) in targets)
        {
            var key = CellAddress.ColumnName(c);
            int? before = sheet.ColumnWidths.TryGetValue(key, out var b) ? b : null;
            int? after = w is { } x ? Math.Clamp(x, MinColumnWidth, MaxColumnWidth) : null;
            if (before == after) continue;
            changes.Add(new SizeChange(true, key, 0, before, after));
        }
        if (changes.Count == 0) return;
        var first = changes[0];
        Announce(first.After is { } width
            ? L["Spreadsheet.ColumnResized", first.Column, width.ToString(CultureInfo.CurrentCulture)]
            : L["Spreadsheet.ColumnReset", first.Column]);
        await ExecuteAsync(new ResizeCommand(Sheets, _active, changes));
    }

    /// <summary>One undoable step that sets the height of each row (<c>null</c> goes back to the default).</summary>
    internal async Task SetRowHeightsAsync(IReadOnlyList<(int Row, int? Height)> targets)
    {
        if (ReadOnly || targets.Count == 0) return;
        var sheet = ActiveSheet;
        var changes = new List<SizeChange>();
        foreach (var (r, h) in targets)
        {
            int? before = sheet.RowHeights.TryGetValue(r + 1, out var b) ? b : null;
            int? after = h is { } x ? Math.Clamp(x, MinRowHeight, MaxRowHeight) : null;
            if (before == after) continue;
            changes.Add(new SizeChange(false, "", r + 1, before, after));
        }
        if (changes.Count == 0) return;
        var first = changes[0];
        Announce(first.After is { } height
            ? L["Spreadsheet.RowResized", first.Row.ToString(CultureInfo.CurrentCulture), height.ToString(CultureInfo.CurrentCulture)]
            : L["Spreadsheet.RowReset", first.Row.ToString(CultureInfo.CurrentCulture)]);
        await ExecuteAsync(new ResizeCommand(Sheets, _active, changes));
    }

    // ── Menu: step ────────────────────────────────────────────────────────────────────────

    internal async Task NudgeColumnsAsync(int delta)
    {
        var cols = SelectedColumns();
        await SetColumnWidthsAsync(cols.Select(c => (c, (int?)(ColAxis.Size(c) + delta))).ToList());
        await CompleteInteractionAsync();
    }

    internal async Task NudgeRowsAsync(int delta)
    {
        var rows = SelectedRows();
        await SetRowHeightsAsync(rows.Select(r => (r, (int?)(RowAxis.Size(r) + delta))).ToList());
        await CompleteInteractionAsync();
    }

    // ── Fit to contents ───────────────────────────────────────────────────────────────────

    /// <summary>Fits columns to their widest text (see the notes at the top of this file for how it is measured). An empty column goes back to the default width.</summary>
    internal async Task FitColumnsAsync(IReadOnlyList<int> columns)
    {
        if (ReadOnly || columns.Count == 0) return;
        var sheet = ActiveSheet;
        var culture = CultureInfo.CurrentCulture;
        var index = new Dictionary<int, int>();
        for (var i = 0; i < columns.Count; i++) index[columns[i]] = i;
        var groups = columns.Select(_ => new Dictionary<string, FitItem>()).ToArray();

        foreach (var kv in sheet.Cells)
        {
            if (!CellAddress.TryParse(kv.Key, out var r, out var c) || r >= RowCount || !index.TryGetValue(c, out var g)) continue;
            var group = groups[g];
            if (group.Count >= MaxFitItems) continue;
            var text = Calc.GetDisplayText(_active, r, c, culture);
            if (text.Length == 0) continue;
            var cell = kv.Value;
            var px = cell?.FontSize is { } pt && pt >= 1 ? Math.Round(pt * 96 / 72, 2) : 0;
            var item = new FitItem(text, cell?.Bold ?? false, cell?.Italic ?? false, px, SpreadsheetStyles.SafeFontFamily(cell?.FontFamily));
            group[item.Key] = item;
        }

        var measured = await StructureInterop.MeasureAsync(_scroll, groups.Select(g => g.Values.Select(i => new { t = i.Text, b = i.Bold, i = i.Italic, s = i.SizePx, f = i.Family }).ToArray()).ToArray());
        var targets = new List<(int, int?)>();
        for (var i = 0; i < columns.Count; i++)
        {
            if (groups[i].Count == 0) { targets.Add((columns[i], null)); continue; }
            var widest = measured is not null && measured.Length == columns.Count ? measured[i] : Estimate(groups[i].Values);
            targets.Add((columns[i], (int)Math.Ceiling(widest) + FitPadding));
        }
        await SetColumnWidthsAsync(targets);
        if (columns.Count > 0) Announce(L["Spreadsheet.ColumnFitted", CellAddress.ColumnName(columns[0])]);
        await CompleteInteractionAsync();
    }

    /// <summary>Fits rows to their largest font. A row without a larger font goes back to the default height.</summary>
    internal async Task FitRowsAsync(IReadOnlyList<int> rows)
    {
        if (ReadOnly || rows.Count == 0) return;
        var wanted = rows.ToHashSet();
        var tallest = new Dictionary<int, double>();
        foreach (var kv in ActiveSheet.Cells)
        {
            if (!CellAddress.TryParse(kv.Key, out var r, out _) || !wanted.Contains(r) || string.IsNullOrEmpty(kv.Value?.Value)) continue;
            var px = kv.Value!.FontSize is { } pt && pt >= 1 ? pt * 96 / 72 : DefaultFontPx;
            tallest[r] = Math.Max(tallest.GetValueOrDefault(r), px);
        }
        var targets = new List<(int, int?)>();
        foreach (var r in rows)
        {
            var height = tallest.TryGetValue(r, out var px) ? (int)Math.Ceiling(px * 1.35) + 6 : DefaultRowHeight;
            targets.Add((r, height <= DefaultRowHeight ? null : height));
        }
        await SetRowHeightsAsync(targets);
        Announce(L["Spreadsheet.RowFitted", (rows[0] + 1).ToString(CultureInfo.CurrentCulture)]);
        await CompleteInteractionAsync();
    }

    private static double Estimate(IEnumerable<FitItem> items)
    {
        var widest = 0.0;
        foreach (var i in items)
        {
            var scale = (i.SizePx > 0 ? i.SizePx : DefaultFontPx) / DefaultFontPx;
            widest = Math.Max(widest, i.Text.Length * 7 * scale * (i.Bold ? 1.1 : 1));
        }
        return widest;
    }

    private sealed record FitItem(string Text, bool Bold, bool Italic, double SizePx, string? Family)
    {
        public string Key => Text + "\u0001" + (Bold ? "b" : "") + (Italic ? "i" : "") + SizePx.ToString(CultureInfo.InvariantCulture) + Family;
    }

    // ── From the handle's double-click ────────────────────────────────────────────────────

    internal Task FitColumnFromHandleAsync(int column)
    {
        if (ReadOnly || column < 0 || column >= ColCount) return Task.CompletedTask;
        var cols = FullColumnSelection && _c2 > _c1 && column >= _c1 && column <= _c2 ? SelectedColumns() : new List<int> { column };
        return FitColumnsAsync(cols);
    }

    internal Task FitRowFromHandleAsync(int row)
    {
        if (ReadOnly || row < 0 || row >= RowCount) return Task.CompletedTask;
        var rows = FullRowSelection && _r2 > _r1 && row >= _r1 && row <= _r2 ? SelectedRows() : new List<int> { row };
        return FitRowsAsync(rows);
    }

    private DotNetObjectReference<SpreadsheetStructureBridge>? _bridgeRef;

    /// <summary>The reference the structure module uses to open the menu and to fit on a double-click.</summary>
    internal DotNetObjectReference<SpreadsheetStructureBridge> BridgeReference => _bridgeRef ??= DotNetObjectReference.Create(new SpreadsheetStructureBridge(this));

    internal void DisposeBridge() { _bridgeRef?.Dispose(); _bridgeRef = null; }
}

/// <summary>The calls the structure module makes that are not part of the public API: the context menu and fit to contents.</summary>
internal sealed class SpreadsheetStructureBridge
{
    private readonly Spreadsheet _owner;

    public SpreadsheetStructureBridge(Spreadsheet owner) => _owner = owner;

    [JSInvokable("ContextMenuAt")]
    public Task ContextMenuAt(double x, double y) => _owner.OpenContextMenuAtAsync(x, y);

    [JSInvokable("FitColumn")]
    public Task FitColumn(int column) => _owner.FitColumnFromHandleAsync(column);

    [JSInvokable("FitRow")]
    public Task FitRow(int row) => _owner.FitRowFromHandleAsync(row);
}
