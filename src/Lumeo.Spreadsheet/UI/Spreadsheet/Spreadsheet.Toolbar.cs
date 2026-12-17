using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Microsoft.AspNetCore.Components;
using Lumeo.Services;
using Microsoft.JSInterop;

namespace Lumeo;

// The toolbar feature: the formatting controls, fonts and colours, zoom, the status bar's numbers, full screen and export.
// The markup is SpreadsheetToolbar and SpreadsheetStatusBar; this file holds the parameters and everything those two call.
// It plugs into the shared extension points only through RegisterToolbarFeature.
public partial class Spreadsheet
{
    // ── Parameters ────────────────────────────────────────────────────────────────────────

    /// <summary>Gets or sets whether the formatting toolbar is shown above the formula bar. Defaults to <c>true</c>. Ctrl+B, Ctrl+I and Ctrl+U work without it.</summary>
    [Parameter] public bool ShowToolbar { get; set; } = true;

    /// <summary>Gets or sets whether zoom controls and a summary of the selected numbers are shown under the grid. Defaults to <c>true</c>.</summary>
    [Parameter] public bool ShowStatusBar { get; set; } = true;

    /// <summary>Gets or sets the fonts offered by the toolbar's font list, after a "Default" option that uses the theme's font. <c>null</c> (the default) offers Arial, Calibri, Cambria, Courier New, Georgia, Segoe UI, Times New Roman and Verdana. Each font is shown in its own typeface and falls back to the browser's font if it is not installed.</summary>
    [Parameter] public IReadOnlyList<string>? Fonts { get; set; }

    /// <summary>Gets or sets the text sizes offered by the toolbar's size list, in points. <c>null</c> (the default) offers sizes from 8 to 24. A row grows with its largest text, but text much larger than 18 points is cut off.</summary>
    [Parameter] public IReadOnlyList<double>? FontSizes { get; set; }

    /// <summary>Gets or sets the colours offered by the toolbar's text-colour menu. <c>null</c> (the default) offers ten dark colours with names in the app's language.</summary>
    [Parameter] public IReadOnlyList<SpreadsheetColor>? TextColors { get; set; }

    /// <summary>Gets or sets the colours offered by the toolbar's fill-colour menu. <c>null</c> (the default) offers nine light colours with names in the app's language. A filled cell without its own text colour gets black or white text, whichever reads better against the fill.</summary>
    [Parameter] public IReadOnlyList<SpreadsheetColor>? FillColors { get; set; }

    /// <summary>Gets or sets the grid's zoom level, in percent, between 25 and 400. Defaults to <c>100</c>. Only the grid is scaled, not the toolbar or the tabs.</summary>
    [Parameter] public int Zoom { get; set; } = 100;

    /// <summary>Gets or sets the callback invoked with the new zoom level after the user zooms.</summary>
    [Parameter] public EventCallback<int> ZoomChanged { get; set; }

    /// <summary>Gets or sets whether the status bar has a button to turn full-screen mode on and off. Defaults to <c>true</c>.</summary>
    [Parameter] public bool AllowFullScreen { get; set; } = true;

    /// <summary>Gets or sets whether the spreadsheet covers the whole window. Bind it with <c>@bind-FullScreen</c> to know when the user toggles it. The page behind stops scrolling while it is on, and Escape turns it off.</summary>
    [Parameter] public bool FullScreen { get; set; }

    /// <summary>Gets or sets the callback invoked when the user turns full-screen mode on or off.</summary>
    [Parameter] public EventCallback<bool> FullScreenChanged { get; set; }

    /// <summary>Gets or sets the formats offered by an export menu at the end of the toolbar, in the order listed. An empty list (the default) shows no export menu.</summary>
    [Parameter] public IReadOnlyList<SpreadsheetExportFormat> ExportFormats { get; set; } = Array.Empty<SpreadsheetExportFormat>();

    /// <summary>Gets or sets the name exported files are saved with, without the extension. Defaults to <c>workbook</c>.</summary>
    [Parameter] public string ExportFileName { get; set; } = "workbook";

    [Inject] private IComponentInteropService CoreInterop { get; set; } = default!;

    // What the spreadsheet shows is kept here. Zoom and FullScreen are inputs: they are adopted when the parent changes them
    // (so a parent that re-renders with the value it always passed does not undo what the user chose), and the user's own
    // changes are reported through ZoomChanged and FullScreenChanged.
    private int _zoom = 100;
    private int? _suppliedZoom;
    private bool _fullScreen;
    private bool? _suppliedFullScreen;
    private bool _scrollLocked;

    /// <summary>The zoom level in effect, in percent.</summary>
    internal int CurrentZoom => _zoom;

    /// <summary>Whether full-screen mode is in effect.</summary>
    internal bool IsFullScreen => _fullScreen;

    /// <summary>Adopts <see cref="Zoom"/> and <see cref="FullScreen"/> when the parent changed them. Called from OnParametersSet.</summary>
    private void SyncToolbarParameters()
    {
        if (Zoom != _suppliedZoom)
        {
            _suppliedZoom = Zoom;
            var clamped = ClampZoom(Zoom);
            if (clamped != _zoom) { _zoom = clamped; GridVersion++; BarVersion++; }
        }
        if (FullScreen != _suppliedFullScreen)
        {
            _suppliedFullScreen = FullScreen;
            if (FullScreen != _fullScreen) { _fullScreen = FullScreen; GridVersion++; BarVersion++; }
        }
    }

    // ── Registration ─────────────────────────────────────────────────────────────────────

    partial void RegisterToolbarFeature()
    {
        KeyHandlers.Add(HandleFullScreenKeyAsync);
        AfterCommandHandlers.Add(RefreshAutoRowHeightsAsync);
    }

    // ── Formatting ───────────────────────────────────────────────────────────────────────

    /// <summary>The formatting of the active cell, which the toolbar shows as pressed or selected.</summary>
    internal CellData ActiveFormat => CellData.From(ActiveSheet.Cells.GetValueOrDefault(ActiveCell));

    internal Task ToggleBoldAsync() => ToggleFromToolbarAsync(FormatFlag.Bold);
    internal Task ToggleItalicAsync() => ToggleFromToolbarAsync(FormatFlag.Italic);
    internal Task ToggleUnderlineAsync() => ToggleFromToolbarAsync(FormatFlag.Underline);

    private Task ToggleFromToolbarAsync(FormatFlag flag)
    {
        if (ReadOnly) return Task.CompletedTask;
        _focusGrid = true;
        return ToggleFormatAsync(flag);
    }

    /// <summary>Aligns the selected cells; choosing the alignment the active cell already has puts them back to General.</summary>
    internal Task SetAlignmentAsync(SheetCellAlignment alignment)
    {
        var next = ActiveFormat.Alignment == alignment ? SheetCellAlignment.General : alignment;
        return FormatAndReturnToGridAsync(d => d with { Alignment = next });
    }

    internal Task SetNumberFormatAsync(SheetNumberFormat format) => FormatAndReturnToGridAsync(d => d with { Format = format });

    /// <summary>Sets the font of the selected cells; <c>null</c> goes back to the theme's font.</summary>
    internal Task SetFontFamilyAsync(string? family) => FormatAndReturnToGridAsync(d => d with { FontFamily = string.IsNullOrEmpty(family) ? null : family });

    /// <summary>Sets the text size, in points, of the selected cells; <c>null</c> goes back to the default size.</summary>
    internal Task SetFontSizeAsync(double? points) => FormatAndReturnToGridAsync(d => d with { FontSize = points });

    /// <summary>Sets the text colour (a hex value) of the selected cells; <c>null</c> goes back to automatic.</summary>
    internal Task SetTextColorAsync(string? hex) => FormatAndReturnToGridAsync(d => d with { Color = hex });

    /// <summary>Sets the fill colour (a hex value) of the selected cells; <c>null</c> removes the fill.</summary>
    internal Task SetFillColorAsync(string? hex) => FormatAndReturnToGridAsync(d => d with { Background = hex });

    private Task FormatAndReturnToGridAsync(Func<CellData, CellData> change)
    {
        if (ReadOnly) return Task.CompletedTask;
        _focusGrid = true;
        return ApplyToSelectionAsync(change);
    }

    // ── Palettes ─────────────────────────────────────────────────────────────────────────

    /// <summary>One entry of a colour menu. A default colour has no value of its own: <see cref="CssVariable"/> names the custom property that defines it, and the hex is read from the page when it is chosen.</summary>
    internal sealed record ToolbarColor(string Name, string? Value, string? CssVariable);

    private static readonly string[] TextColorNames =
        { "Black", "DarkGray", "DarkRed", "DarkOrange", "DarkYellow", "DarkGreen", "DarkTeal", "DarkBlue", "DarkPurple", "DarkPink" };

    private static readonly string[] FillColorNames =
        { "LightYellow", "LightOrange", "LightRed", "LightPink", "LightPurple", "LightBlue", "LightTeal", "LightGreen", "LightGray" };

    internal IReadOnlyList<ToolbarColor> TextColorChoices => Choices(TextColors, TextColorNames, "text");
    internal IReadOnlyList<ToolbarColor> FillColorChoices => Choices(FillColors, FillColorNames, "fill");

    private IReadOnlyList<ToolbarColor> Choices(IReadOnlyList<SpreadsheetColor>? custom, string[] names, string kind)
    {
        if (custom is not null)
            return custom.Where(c => c is not null && SpreadsheetStyles.IsHex(c.Value)).Select(c => new ToolbarColor(c.Name, c.Value, null)).ToList();
        var list = new List<ToolbarColor>(names.Length);
        for (var i = 0; i < names.Length; i++)
            list.Add(new ToolbarColor(L["Spreadsheet.Color." + names[i]], null, "--lumeo-spreadsheet-" + kind + "-" + (i + 1).ToString(CultureInfo.InvariantCulture)));
        return list;
    }

    /// <summary>The hex a colour gives a cell: its own value, or, for a default colour, the value its CSS variable has on this spreadsheet now.</summary>
    internal async Task<string?> ResolveColorAsync(ToolbarColor color)
    {
        if (color.Value is not null) return color.Value;
        if (color.CssVariable is null || _scroll.Id is null) return null;
        var hex = await Interop.ResolveColorAsync(_scroll, color.CssVariable);
        return SpreadsheetStyles.IsHex(hex) ? hex : null;
    }

    internal async Task ChooseTextColorAsync(ToolbarColor? color)
    {
        if (color is null) { await SetTextColorAsync(null); return; }
        if (await ResolveColorAsync(color) is { } hex) await SetTextColorAsync(hex);
    }

    internal async Task ChooseFillColorAsync(ToolbarColor? color)
    {
        if (color is null) { await SetFillColorAsync(null); return; }
        if (await ResolveColorAsync(color) is { } hex) await SetFillColorAsync(hex);
    }

    internal IReadOnlyList<string> EffectiveFonts => Fonts ?? DefaultFonts;
    internal IReadOnlyList<double> EffectiveFontSizes => FontSizes ?? DefaultFontSizes;

    private static readonly string[] DefaultFonts =
        { "Arial", "Calibri", "Cambria", "Courier New", "Georgia", "Segoe UI", "Times New Roman", "Verdana" };

    private static readonly double[] DefaultFontSizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24 };

    // ── A row grows with its text size ───────────────────────────────────────────────────

    /// <summary>The tallest a row grows by itself: the height of 18 point text. Larger text is cut off, as the FontSizes remarks say.</summary>
    private const int MaxAutoRowHeight = 35;

    private Dictionary<int, int> _autoRows = new();

    /// <summary>The height a row needs for text of this size, in pixels (1 pt = 4/3 px, a line is 1.25 high, plus 5 px of padding: 11 points still fit the default 24).</summary>
    private static int AutoHeightFor(double points) =>
        Math.Min(MaxAutoRowHeight, (int)Math.Ceiling(points * 4.0 / 3.0 * 1.25) + 5);

    private Dictionary<int, int> ComputeAutoRowHeights(Worksheet sheet)
    {
        var result = new Dictionary<int, int>();
        foreach (var kv in sheet.Cells)
        {
            if (kv.Value?.FontSize is not { } points || points <= 0 || double.IsNaN(points)) continue;
            var h = AutoHeightFor(points);
            if (h <= DefaultRowHeight) continue;
            if (!CellAddress.TryParse(kv.Key, out var row, out _) || row >= RowCount) continue;
            if (sheet.RowHeights.ContainsKey(row + 1)) continue;   // an explicit height wins
            if (!result.TryGetValue(row, out var current) || h > current) result[row] = h;
        }
        return result;
    }

    /// <summary>Called by the layout: adds the heights rows get from their text size, for rows without an explicit height.</summary>
    internal void AddAutoRowHeights(Worksheet sheet, List<KeyValuePair<int, int>> overrides)
    {
        _autoRows = ComputeAutoRowHeights(sheet);
        foreach (var kv in _autoRows) overrides.Add(new(kv.Key, kv.Value));
    }

    private Task RefreshAutoRowHeightsAsync(ISpreadsheetCommand command)
    {
        var fresh = ComputeAutoRowHeights(ActiveSheet);
        if (fresh.Count == _autoRows.Count && fresh.All(kv => _autoRows.TryGetValue(kv.Key, out var h) && h == kv.Value)) return Task.CompletedTask;
        InvalidateLayout();
        return Task.CompletedTask;
    }

    // ── Zoom ─────────────────────────────────────────────────────────────────────────────

    internal const int MinZoom = 25;
    internal const int MaxZoom = 400;
    internal static readonly int[] ZoomSteps = { 50, 75, 100, 125, 150, 175, 200 };

    private static int ClampZoom(int zoom) => Math.Clamp(zoom, MinZoom, MaxZoom);

    /// <summary>The zoom level as a factor (1 = 100 %).</summary>
    internal double ZoomFactor => _zoom / 100.0;

    /// <summary>The next level on the 50 % to 200 % ladder in the given direction, or the current level when there is none.</summary>
    internal int NextZoomStep(int direction)
    {
        if (direction > 0) return ZoomSteps.Where(s => s > _zoom).DefaultIfEmpty(_zoom).Min();
        return ZoomSteps.Where(s => s < _zoom).DefaultIfEmpty(_zoom).Max();
    }

    /// <summary>Sets the zoom level and reports it through <see cref="ZoomChanged"/>.</summary>
    /// <param name="zoom">The zoom level in percent, kept between 25 and 400.</param>
    /// <returns>A task that completes once the zoom has changed.</returns>
    public async Task SetZoomAsync(int zoom)
    {
        var next = ClampZoom(zoom);
        if (next == _zoom) return;
        _zoom = next;
        GridVersion++;
        BarVersion++;
        Announce(L["Spreadsheet.ZoomLevel", next.ToString(CultureInfo.CurrentCulture)]);
        await ZoomChanged.InvokeAsync(next);
        await InvokeAsync(StateHasChanged);
    }

    // ── The numbers in the status bar ────────────────────────────────────────────────────

    /// <summary>The count and sum of the numbers in the selected cells, leaving out hidden rows.</summary>
    internal readonly record struct SelectionSummary(int Count, double Sum)
    {
        public double Average => Count == 0 ? 0 : Sum / Count;
    }

    internal SelectionSummary SummarizeSelection()
    {
        var (r1, c1, r2, c2) = Selection;
        var sheet = ActiveSheet;
        var index = ActiveIndex;
        var calc = Calc;
        var count = 0;
        var sum = 0.0;
        var area = (long)(r2 - r1 + 1) * (c2 - c1 + 1);
        if (area <= 4L * sheet.Cells.Count + 256)
        {
            foreach (var r in VisibleRowsIn(r1, r2))
                for (var c = c1; c <= c2; c++)
                {
                    var v = calc.GetValue(index, r, c);
                    if (v.Kind != ValueKind.Number) continue;
                    count++;
                    sum += v.Number;
                }
        }
        else
        {
            // a huge selection (a whole column, every cell): look only at the cells that exist
            foreach (var key in sheet.Cells.Keys)
            {
                if (!CellAddress.TryParse(key, out var r, out var c)) continue;
                if (r < r1 || r > r2 || c < c1 || c > c2 || IsRowHidden(r)) continue;
                var v = calc.GetValue(index, r, c);
                if (v.Kind != ValueKind.Number) continue;
                count++;
                sum += v.Number;
            }
        }
        return new SelectionSummary(count, sum);
    }

    /// <summary>A number as the status bar shows it, in the current culture.</summary>
    internal static string FormatSummaryNumber(double value) =>
        SheetFormatter.Format(CellValue.Of(value), SheetNumberFormat.General, CultureInfo.CurrentCulture);

    // ── Full screen ──────────────────────────────────────────────────────────────────────

    /// <summary>Turns full-screen mode on or off and reports it through <see cref="FullScreenChanged"/>.</summary>
    /// <param name="on">Whether the spreadsheet should cover the whole window.</param>
    /// <returns>A task that completes once full-screen mode has changed.</returns>
    public async Task SetFullScreenAsync(bool on)
    {
        if (on == _fullScreen) return;
        _fullScreen = on;
        GridVersion++;
        BarVersion++;
        Announce(L[on ? "Spreadsheet.FullScreenOn" : "Spreadsheet.FullScreenOff"]);
        await FullScreenChanged.InvokeAsync(on);
        await InvokeAsync(StateHasChanged);
    }

    /// <summary>Leaves full-screen mode. Called by <c>Spreadsheet.attach</c> when Escape is pressed outside the grid, such as on the toolbar.</summary>
    /// <returns>A task that completes once full-screen mode is off.</returns>
    [JSInvokable("ExitFullScreen")]
    public Task ExitFullScreenAsync() => _fullScreen ? SetFullScreenAsync(false) : Task.CompletedTask;

    /// <summary>Escape in the grid leaves full screen, but not while a cell is being edited, a dialog is open, or more than one cell is selected.</summary>
    private async Task<bool> HandleFullScreenKeyAsync(SpreadsheetKeyEvent e)
    {
        if (e.Key != "Escape" || e.Editing || e.Ctrl || e.Shift || e.Alt || e.Meta) return false;
        if (!_fullScreen || IsMultiCell || Dialog is not null) return false;
        await SetFullScreenAsync(false);
        return true;
    }

    /// <summary>Locks the page's scrolling while full screen is on, and frees it again after. Called after every render.</summary>
    private async Task SyncFullScreenLockAsync()
    {
        if (_fullScreen == _scrollLocked || _disposed) return;
        _scrollLocked = _fullScreen;
        try
        {
            if (_scroll.Id is not null) await Interop.SetFullScreenAsync(_scroll, _fullScreen);
            if (_scrollLocked) await CoreInterop.LockScroll();
            else await CoreInterop.UnlockScroll();
        }
        catch (Exception e) when (SpreadsheetInterop.IsIgnorable(e)) { }
    }

    private async Task ReleaseFullScreenLockAsync()
    {
        if (!_scrollLocked) return;
        _scrollLocked = false;
        try { await CoreInterop.UnlockScroll(); }
        catch (Exception e) when (SpreadsheetInterop.IsIgnorable(e)) { }
    }

    // ── Export ───────────────────────────────────────────────────────────────────────────

    /// <summary>Exports the workbook as a file and has the browser save it. The export is announced to screen readers. It works under <see cref="ReadOnly"/>.</summary>
    /// <param name="format">Excel holds every sheet; CSV holds the sheet being shown.</param>
    /// <param name="fileName">The name without its extension, or <c>null</c> for <see cref="ExportFileName"/>.</param>
    /// <returns>The file that was made.</returns>
    public async Task<ExportFile> ExportAsync(SpreadsheetExportFormat format, string? fileName = null)
    {
        var file = SpreadsheetExport.Export(Sheets, format, fileName ?? ExportFileName,
            sheetIndex: ActiveIndex, culture: CultureInfo.CurrentCulture, defaultColumnWidth: ColumnWidth);
        try { await CoreInterop.DownloadFile(file.FileName, Convert.ToBase64String(file.Content), file.ContentType); }
        catch (Exception e) when (SpreadsheetInterop.IsIgnorable(e)) { }
        Announce(L["Spreadsheet.Exported", file.FileName]);
        await InvokeAsync(StateHasChanged);
        return file;
    }
}
