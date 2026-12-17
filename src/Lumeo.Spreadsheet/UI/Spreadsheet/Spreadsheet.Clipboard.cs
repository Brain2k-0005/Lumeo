using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Microsoft.JSInterop;

namespace Lumeo;

// Copy, cut and paste.
//
// Copying puts tab-separated text (what the cells show) on the system clipboard and keeps an internal copy of the cells.
// A paste whose text matches that copy is an internal paste: formulas move with the cells (relative references shift,
// as in Excel) and formatting comes along. Anything else is split at tabs and line breaks into plain values. A single
// value fills the whole selection.
public partial class Spreadsheet
{
    /// <summary>What was copied: the cells as values, where they came from, and the text put on the clipboard.</summary>
    internal sealed record ClipboardSnapshot(int Sheet, int R1, int C1, int R2, int C2, CellData[,] Cells, string Tsv, bool IsCut)
    {
        /// <summary>The source row of each row of <see cref="Cells"/>: hidden rows are not copied, so the rows are not always R1..R2.</summary>
        public int[] SourceRows { get; init; } = Array.Empty<int>();
    }

    private ClipboardSnapshot? _clip;

    /// <summary>The tab-separated text of the last copy, which is what was put on the system clipboard.</summary>
    internal string? ClipboardText => _clip?.Tsv;

    /// <summary>Copies (or cuts) the selected cells. Called for Ctrl+C and Ctrl+X.</summary>
    internal async Task CopySelectionAsync(bool cut)
    {
        if (cut && ReadOnly) return;
        if (_editing) return;
        var (r1, c1, r2, c2) = Selection;
        // Whatever the selection, copy only as far as there is data: a selection of a million rows copies the used part.
        var (usedRow, usedCol) = UsedBounds();
        r2 = Math.Min(r2, Math.Max(usedRow, r1));
        c2 = Math.Min(c2, Math.Max(usedCol, c1));
        if (!WithinCap((long)(r2 - r1 + 1) * (c2 - c1 + 1))) { await CompleteInteractionAsync(); return; }
        var sheet = ActiveSheet;
        // as in Excel, hidden (filtered) rows are not copied
        var srcRows = VisibleRowsIn(r1, r2).ToArray();
        if (srcRows.Length == 0) { await CompleteInteractionAsync(); return; }
        var cells = new CellData[srcRows.Length, c2 - c1 + 1];
        var text = new List<IReadOnlyList<string>>(srcRows.Length);
        var culture = CultureInfo.CurrentCulture;
        for (var i = 0; i < srcRows.Length; i++)
        {
            var r = srcRows[i];
            var line = new List<string>(c2 - c1 + 1);
            for (var c = c1; c <= c2; c++)
            {
                cells[i, c - c1] = CellData.From(sheet.Cells.GetValueOrDefault(CellAddress.Format(r, c)));
                line.Add(Calc.GetDisplayText(_active, r, c, culture));
            }
            text.Add(line);
        }
        var tsv = SpreadsheetTsv.Build(text);
        _clip = new ClipboardSnapshot(_active, r1, c1, r2, c2, cells, tsv, cut) { SourceRows = srcRows };
        var range = CellAddress.FormatRange(r1, c1, r2, c2);
        Announce(L[cut ? "Spreadsheet.Cut" : "Spreadsheet.Copied", range]);
        await Interop.WriteClipboardAsync(tsv);
        await CompleteInteractionAsync();
    }

    /// <summary>
    /// Pastes text from the clipboard at the active cell. Called by <c>Spreadsheet.attach</c>. Cells copied from this
    /// spreadsheet keep their formulas, moved to their new positions, and retain their formatting. Other text is split
    /// into cells at tabs and line breaks. A single value fills the whole selection.
    /// </summary>
    /// <param name="text">The pasted text.</param>
    /// <returns>A task that completes once the cells have changed.</returns>
    [JSInvokable("PasteText")]
    public async Task PasteTextAsync(string? text)
    {
        if (ReadOnly || _editing) return;
        if (string.IsNullOrEmpty(text)) return;
        var clip = _clip;
        if (clip is not null && SpreadsheetTsv.Normalize(text) == SpreadsheetTsv.Normalize(clip.Tsv))
            await PasteInternalAsync(clip);
        else
            await PasteExternalAsync(text);
    }

    private async Task PasteInternalAsync(ClipboardSnapshot clip)
    {
        if (clip.IsCut && clip.Sheet >= 0 && clip.Sheet < Sheets.Count && IsContiguous(clip))
        {
            await PasteMovedAsync(clip);
            return;
        }
        var h = clip.Cells.GetLength(0);
        var w = clip.C2 - clip.C1 + 1;
        var (r1, c1, r2, c2) = Selection;
        var selH = r2 - r1 + 1;
        var selW = c2 - c1 + 1;
        var tilesY = selH > h && selH % h == 0 ? selH / h : 1;
        var tilesX = selW > w && selW % w == 0 ? selW / w : 1;
        if (!WithinCap((long)tilesY * h * tilesX * w)) { await CompleteInteractionAsync(); return; }
        var destSheet = _active;
        var pasted = (r1, c1, Math.Min(RowCount - 1, r1 + tilesY * h - 1), Math.Min(ColCount - 1, c1 + tilesX * w - 1));
        var cmd = new SetCellsCommand(Sheets, destSheet) { SelectDo = pasted, SelectUndo = pasted };
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var ty = 0; ty < tilesY; ty++)
            for (var tx = 0; tx < tilesX; tx++)
                for (var i = 0; i < h; i++)
                    for (var j = 0; j < w; j++)
                    {
                        var tr = r1 + ty * h + i;
                        var tc = c1 + tx * w + j;
                        if (tr >= RowCount || tc >= ColCount) continue;
                        var data = clip.Cells[i, j];
                        // Copied formulas shift their relative references; cut cells keep theirs, as in Excel.
                        if (!clip.IsCut && data.Value is { Length: > 1 } v && v[0] == '=')
                            data = data with { Value = FormulaRewriter.Relocate(v, tr - ClipSourceRow(clip, i), tc - (clip.C1 + j)) };
                        cmd.Add(CellAddress.Format(tr, tc), data);
                        sources.Add(destSheet + ":" + CellAddress.Format(tr, tc));
                    }

        ISpreadsheetCommand command = cmd;
        if (clip.IsCut && clip.Sheet >= 0 && clip.Sheet < Sheets.Count)
        {
            // Empty the source cells that the paste does not overwrite.
            var clear = new SetCellsCommand(Sheets, clip.Sheet);
            for (var i = 0; i < h; i++)
                for (var c = clip.C1; c <= clip.C2; c++)
                {
                    var a = CellAddress.Format(ClipSourceRow(clip, i), c);
                    if (sources.Contains(clip.Sheet + ":" + a)) continue;
                    if (Sheets[clip.Sheet].Cells.ContainsKey(a)) clear.Add(a, CellData.Empty);
                }
            if (clear.Count > 0) command = new CompositeCommand(new ISpreadsheetCommand[] { clear, cmd });
            _clip = null;
        }
        if (cmd.Count > 0 || command != cmd) await ExecuteAsync(command);
        FinishPaste(r1, c1, Math.Min(RowCount - 1, r1 + tilesY * h - 1), Math.Min(ColCount - 1, c1 + tilesX * w - 1));
        await CompleteInteractionAsync();
    }

    private static bool IsContiguous(ClipboardSnapshot clip)
    {
        for (var i = 0; i < clip.SourceRows.Length; i++)
            if (clip.SourceRows[i] != clip.R1 + i) return false;
        return clip.SourceRows.Length == clip.R2 - clip.R1 + 1 || clip.SourceRows.Length == 0;
    }

    /// <summary>
    /// Pastes cut cells as a move: the cells go to the active cell (once, a cut is not tiled), and the formulas that referred to them,
    /// on every sheet, follow them. One undo step puts everything back.
    /// </summary>
    private async Task PasteMovedAsync(ClipboardSnapshot clip)
    {
        var (r1, c1, _, _) = Selection;
        var h = clip.R2 - clip.R1 + 1;
        var w = clip.C2 - clip.C1 + 1;
        if (r1 + h > RowCount || c1 + w > ColCount)
        {
            Announce(L["Spreadsheet.CutDoesNotFit"]);
            await CompleteInteractionAsync();
            return;
        }
        var destSheet = _active;
        var move = new MoveCellsCommand(Sheets, clip.Sheet, clip.R1, clip.C1, clip.R2, clip.C2, destSheet, r1, c1);
        ISpreadsheetCommand command = move;
        if (clip.Sheet != destSheet || clip.R1 != r1 || clip.C1 != c1)
            command = new CompositeCommand(new ISpreadsheetCommand[] { move, new TouchedOnlyCommand(clip.Sheet, () => move.SourceTouched) });
        _clip = null;
        if (clip.Sheet != destSheet || clip.R1 != r1 || clip.C1 != c1) await ExecuteAsync(command);
        FinishPaste(r1, c1, r1 + h - 1, c1 + w - 1);
        await CompleteInteractionAsync();
    }

    private static int ClipSourceRow(ClipboardSnapshot clip, int i) => clip.SourceRows.Length > i ? clip.SourceRows[i] : clip.R1 + i;

    private async Task PasteExternalAsync(string text)
    {
        var rows = SpreadsheetTsv.Parse(text);
        if (rows.Count == 0) return;
        var width = rows.Max(r => r.Count);
        var (r1, c1, r2, c2) = Selection;
        var fillsSelection = rows.Count == 1 && width == 1;
        if (!WithinCap(fillsSelection ? (long)(r2 - r1 + 1) * (c2 - c1 + 1) : (long)rows.Count * width)) { await CompleteInteractionAsync(); return; }
        var cmd = new SetCellsCommand(Sheets, _active);
        var culture = CultureInfo.CurrentCulture;
        var sheet = ActiveSheet;

        void Put(int row, int col, string field)
        {
            if (row >= RowCount || col >= ColCount) return;
            var addr = CellAddress.Format(row, col);
            var before = CellData.From(sheet.Cells.GetValueOrDefault(addr));
            var stored = SpreadsheetInput.ToStored(field, culture, out var percent);
            var after = before with { Value = stored };
            if (percent && before.Format == SheetNumberFormat.General) after = after with { Format = SheetNumberFormat.Percent };
            cmd.Add(addr, after);
        }

        int endR, endC;
        if (rows.Count == 1 && width == 1)
        {
            // one value fills the whole selection
            for (var r = r1; r <= r2; r++)
                for (var c = c1; c <= c2; c++) Put(r, c, rows[0][0]);
            endR = r2; endC = c2;
        }
        else
        {
            for (var i = 0; i < rows.Count; i++)
                for (var j = 0; j < width; j++) Put(r1 + i, c1 + j, j < rows[i].Count ? rows[i][j] : "");
            endR = Math.Min(RowCount - 1, r1 + rows.Count - 1);
            endC = Math.Min(ColCount - 1, c1 + width - 1);
        }
        cmd.SelectDo = cmd.SelectUndo = (r1, c1, endR, endC);
        if (cmd.Count > 0) await ExecuteAsync(cmd);
        FinishPaste(r1, c1, endR, endC);
        await CompleteInteractionAsync();
    }

    private void FinishPaste(int r1, int c1, int r2, int c2)
    {
        SetSelection(r1, c1, r1, c1, r2, c2);
        Announce(L["Spreadsheet.Pasted", CellAddress.FormatRange(r1, c1, r2, c2)]);
    }
}
