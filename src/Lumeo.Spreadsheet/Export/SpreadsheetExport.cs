using System.Globalization;
using System.Text;
using Lumeo.SpreadsheetEngine;
using Lumeo.Xlsx;

namespace Lumeo;

/// <summary>
/// Turns stored sheets into files without a browser or a component: Excel (.xlsx) and CSV. Everything here is
/// static and thread-safe, so it can run on a server, for example to email a report. Formulas are worked out
/// with the same engine the spreadsheet component uses.
/// </summary>
public static class SpreadsheetExport
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const string CsvContentType = "text/csv";
    private const string DefaultFileName = "workbook";

    /// <summary>
    /// Writes every sheet to an Excel workbook (.xlsx): values, formulas with their worked-out results,
    /// number formats, fonts, text and fill colors, alignment, frozen panes, column widths and row heights.
    /// </summary>
    /// <param name="sheets">The sheets, in tab order. An empty list produces a workbook with one empty sheet.</param>
    /// <param name="culture">The culture used to write currency formats, or <c>null</c> for <see cref="CultureInfo.CurrentCulture"/>.</param>
    /// <param name="defaultColumnWidth">The width in pixels of columns that have no entry in <see cref="Worksheet.ColumnWidths"/>. The component's default is 104.</param>
    /// <returns>The bytes of the .xlsx file.</returns>
    /// <remarks>
    /// <para>
    /// Sheet names are made valid for Excel (illegal characters become <c>_</c>, names are cut to 31 characters and
    /// made unique), and the sheet references inside formulas are rewritten to match, so formulas keep pointing
    /// at the right sheet. The sheets themselves are not changed.
    /// </para>
    /// <para>
    /// A table is saved as its cells; the table part (banding, filter buttons) is not written. The file asks Excel
    /// to work every formula out again when it opens.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="defaultColumnWidth"/> is not positive.</exception>
    public static byte[] ToExcel(IReadOnlyList<Worksheet> sheets, CultureInfo? culture = null, int defaultColumnWidth = 104)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        if (defaultColumnWidth <= 0) throw new ArgumentOutOfRangeException(nameof(defaultColumnWidth), defaultColumnWidth, "The width must be positive.");
        culture ??= CultureInfo.CurrentCulture;

        var calc = new WorkbookCalculator(sheets);
        calc.Recalculate();

        var requested = new string?[sheets.Count];
        for (var i = 0; i < sheets.Count; i++) requested[i] = sheets[i].Name;
        var names = XlsxNames.Sanitize(requested);

        // The calculator resolves a sheet reference to the first sheet with that name (case-insensitive).
        var indexByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sheets.Count; i++) indexByName.TryAdd(sheets[i].Name ?? "", i);

        var wb = new XlsxWorkbook { FullCalcOnLoad = true };
        for (var s = 0; s < sheets.Count; s++)
            wb.Sheets.Add(MapSheet(sheets[s], s, names, indexByName, calc, defaultColumnWidth));
        return XlsxWriter.Write(wb, culture);
    }

    /// <summary>
    /// Writes one sheet to CSV. Formulas cannot be worked out against other sheets from a single sheet, so a cell
    /// that refers to another sheet shows <c>#REF!</c>; use <see cref="ToCsv(IReadOnlyList{Worksheet}, int, CultureInfo?)"/>
    /// to get their values.
    /// </summary>
    /// <param name="sheet">The sheet to write.</param>
    /// <param name="culture">The culture numbers are displayed in, or <c>null</c> for <see cref="CultureInfo.CurrentCulture"/>.</param>
    /// <returns>UTF-8 bytes starting with a byte order mark.</returns>
    /// <remarks>See <see cref="ToCsv(IReadOnlyList{Worksheet}, int, CultureInfo?)"/> for the format.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="sheet"/> is <c>null</c>.</exception>
    public static byte[] ToCsv(Worksheet sheet, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return ToCsv(new[] { sheet }, 0, culture);
    }

    /// <summary>
    /// Writes one sheet of a workbook to CSV, with formulas worked out against the whole workbook.
    /// </summary>
    /// <param name="sheets">All sheets of the workbook, so formulas that refer to other sheets get their values.</param>
    /// <param name="sheetIndex">The 0-based index of the sheet to write.</param>
    /// <param name="culture">The culture numbers are displayed in, or <c>null</c> for <see cref="CultureInfo.CurrentCulture"/>.</param>
    /// <returns>UTF-8 bytes starting with a byte order mark.</returns>
    /// <remarks>
    /// <para>
    /// The file holds what each cell shows (<c>1234.5</c> with the Number format reads <c>1,234.50</c> in en-US and
    /// <c>1.234,50</c> in de-DE), over the used range from A1 to the last cell that has a value. An empty sheet
    /// gives a file with only the byte order mark.
    /// </para>
    /// <para>
    /// The format follows RFC 4180: fields are separated by a comma whatever the culture, records end with CRLF
    /// (including the last), and a field that contains a comma, a quote, a CR or an LF is wrapped in quotes with
    /// inner quotes doubled. The UTF-8 byte order mark lets Excel read umlauts correctly.
    /// </para>
    /// <para>
    /// To block CSV formula injection, a text value that starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a
    /// carriage return is written with a leading single quote, so a spreadsheet program shows it as text instead
    /// of running it. Real numbers (also negative ones) are never prefixed.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sheetIndex"/> is not a valid index into <paramref name="sheets"/>.</exception>
    public static byte[] ToCsv(IReadOnlyList<Worksheet> sheets, int sheetIndex, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        if (sheetIndex < 0 || sheetIndex >= sheets.Count)
            throw new ArgumentOutOfRangeException(nameof(sheetIndex), sheetIndex, "There is no sheet at this index.");
        culture ??= CultureInfo.CurrentCulture;

        var calc = new WorkbookCalculator(sheets);
        calc.Recalculate();

        var maxRow = -1;
        var maxCol = -1;
        foreach (var kv in sheets[sheetIndex].Cells)
        {
            if (kv.Value is null || string.IsNullOrEmpty(kv.Value.Value)) continue;
            if (!CellAddress.TryParse(kv.Key, out var r, out var c)) continue;
            if (r > maxRow) maxRow = r;
            if (c > maxCol) maxCol = c;
        }

        var sb = new StringBuilder();
        for (var r = 0; r <= maxRow; r++)
        {
            for (var c = 0; c <= maxCol; c++)
            {
                if (c > 0) sb.Append(',');
                var value = calc.GetValue(sheetIndex, r, c);
                if (value.IsBlank) continue;
                var text = calc.GetDisplayText(sheetIndex, r, c, culture);
                if (!value.IsNumber && text.Length > 0 && IsFormulaTrigger(text[0])) text = "'" + text;
                AppendField(sb, text);
            }
            sb.Append("\r\n");
        }

        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0);
        body.CopyTo(bytes, preamble.Length);
        return bytes;
    }

    /// <summary>
    /// Exports the sheets as a file: the bytes, a file name with its extension, and the media type.
    /// </summary>
    /// <param name="sheets">All sheets of the workbook.</param>
    /// <param name="format">The file format.</param>
    /// <param name="fileName">The name without its extension, or <c>null</c> for <c>workbook</c>. Characters that cannot be used in a file name (including path separators) become <c>_</c>.</param>
    /// <param name="sheetIndex">For CSV, the 0-based index of the sheet to write. Excel always holds every sheet.</param>
    /// <param name="culture">The culture for number display and currency formats, or <c>null</c> for <see cref="CultureInfo.CurrentCulture"/>.</param>
    /// <param name="defaultColumnWidth">For Excel, the width in pixels of columns without an explicit width. The component's default is 104.</param>
    /// <returns>An <see cref="ExportFile"/> with a <c>.xlsx</c> or <c>.csv</c> name and the media type <c>application/vnd.openxmlformats-officedocument.spreadsheetml.sheet</c> or <c>text/csv</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sheets"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is unknown, or <paramref name="sheetIndex"/> is not valid for CSV.</exception>
    public static ExportFile Export(
        IReadOnlyList<Worksheet> sheets,
        SpreadsheetExportFormat format,
        string? fileName = null,
        int sheetIndex = 0,
        CultureInfo? culture = null,
        int defaultColumnWidth = 104)
    {
        var name = SanitizeFileName(fileName);
        switch (format)
        {
            case SpreadsheetExportFormat.Excel:
                return new ExportFile(name + ".xlsx", ExcelContentType, ToExcel(sheets, culture, defaultColumnWidth));
            case SpreadsheetExportFormat.Csv:
                return new ExportFile(name + ".csv", CsvContentType, ToCsv(sheets, sheetIndex, culture));
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown export format.");
        }
    }

    // ------------------------------------------------------------------ internals

    internal static string SanitizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return DefaultFileName;
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(fileName.Length);
        foreach (var ch in fileName)
            sb.Append(ch < ' ' || ch == '/' || ch == '\\' || ch == ':' || Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        var s = sb.ToString().Trim().TrimEnd('.', ' ');
        return s.Length == 0 ? DefaultFileName : s;
    }

    private static bool IsFormulaTrigger(char c) => c is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static void AppendField(StringBuilder sb, string text)
    {
        if (text.AsSpan().IndexOfAny(",\"\r\n") < 0) { sb.Append(text); return; }
        sb.Append('"').Append(text.Replace("\"", "\"\"")).Append('"');
    }

    private static XlsxSheet MapSheet(
        Worksheet sheet, int sheetIndex, string[] names, Dictionary<string, int> indexByName,
        WorkbookCalculator calc, int defaultColumnWidth)
    {
        var xs = new XlsxSheet(names[sheetIndex])
        {
            FrozenRows = Math.Max(0, sheet.FrozenRows),
            FrozenColumns = Math.Max(0, sheet.FrozenColumns),
            DefaultColumnWidthPx = defaultColumnWidth,
        };

        foreach (var kv in sheet.ColumnWidths)
            if (kv.Value > 0 && CellAddress.TryParseColumn(kv.Key, out var col)) xs.ColumnWidthsPx[col] = kv.Value;
        foreach (var kv in sheet.RowHeights)
            if (kv.Value > 0 && kv.Key >= 1 && kv.Key <= CellAddress.MaxRows) xs.RowHeightsPx[kv.Key - 1] = kv.Value;

        foreach (var kv in sheet.Cells)
        {
            var cell = kv.Value;
            if (cell is null || !CellAddress.TryParse(kv.Key, out var row, out var col)) continue;

            var style = new XlsxStyle
            {
                Bold = cell.Bold,
                Italic = cell.Italic,
                Underline = cell.Underline,
                Align = cell.Alignment switch
                {
                    SheetCellAlignment.Left => XlsxHAlign.Left,
                    SheetCellAlignment.Center => XlsxHAlign.Center,
                    SheetCellAlignment.Right => XlsxHAlign.Right,
                    _ => XlsxHAlign.General,
                },
                Format = cell.Format switch
                {
                    SheetNumberFormat.Number => XlsxNumberFormat.Number,
                    SheetNumberFormat.Currency => XlsxNumberFormat.Currency,
                    SheetNumberFormat.Percent => XlsxNumberFormat.Percent,
                    _ => XlsxNumberFormat.General,
                },
                FontFamily = string.IsNullOrWhiteSpace(cell.FontFamily) ? null : cell.FontFamily,
                FontSize = cell.FontSize,
                FontColor = string.IsNullOrWhiteSpace(cell.Color) ? null : cell.Color,
                FillColor = string.IsNullOrWhiteSpace(cell.Background) ? null : cell.Background,
            };

            var raw = cell.Value;
            var isFormula = !string.IsNullOrEmpty(raw) && raw.Length > 1 && raw[0] == '=';
            var xc = new XlsxCell { Style = style, Value = ToXlsxValue(calc.GetValue(sheetIndex, row, col)) };
            if (isFormula) xc.Formula = RewriteFormula(raw!, names, indexByName)[1..];
            else if (xc.Value.Kind == XlsxValueKind.Blank && style == XlsxStyle.Default) continue;
            xs.Set(row, col, xc);
        }
        return xs;
    }

    private static string RewriteFormula(string formula, string[] names, Dictionary<string, int> indexByName) =>
        FormulaRewriter.Rewrite(formula, r =>
        {
            if (r.Sheet is null || !indexByName.TryGetValue(r.Sheet, out var i)) return null;
            if (string.Equals(r.Sheet, names[i], StringComparison.Ordinal)) return null;
            r.Sheet = names[i];
            return r.ToText();
        });

    private static XlsxValue ToXlsxValue(CellValue v) => v.Kind switch
    {
        ValueKind.Number => XlsxValue.FromNumber(v.Number),
        ValueKind.Text => XlsxValue.FromText(v.Text),
        ValueKind.Bool => XlsxValue.FromBool(v.Bool),
        ValueKind.Error => XlsxValue.FromError(SheetErrors.Code(v.Error)),
        _ => XlsxValue.Blank,
    };
}
