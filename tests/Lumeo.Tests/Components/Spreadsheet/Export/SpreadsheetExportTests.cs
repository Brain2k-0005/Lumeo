using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ClosedXML.Excel;
using Lumeo.Xlsx;
using Xunit;

namespace Lumeo.Tests.Components.Spreadsheet.Export;

public class SpreadsheetExportTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static Worksheet Ws(string name, params (string Addr, string? Val)[] cells)
    {
        var s = new Worksheet { Name = name };
        foreach (var (a, v) in cells) s.Cells[a] = new SheetCell { Value = v };
        return s;
    }

    private static XLWorkbook Read(byte[] bytes) => new(new MemoryStream(bytes));

    private static string Csv(byte[] bytes)
    {
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "missing UTF-8 BOM");
        return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
    }

    private static XDocument Entry(byte[] bytes, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var s = zip.GetEntry(path)!.Open();
        return XDocument.Load(s);
    }

    // ------------------------------------------------------------------ xlsx

    [Fact]
    public void Excel_round_trips_values_formulas_and_cached_results()
    {
        var s = Ws("Data", ("A1", "2"), ("A2", "3"), ("A3", "=SUM(A1:A2)"), ("B1", "hello"), ("B2", "=B1&\"!\""),
            ("C1", "=A1>1"), ("C2", "=1/0"), ("D1", "TRUE"));
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { s }, Us));
        var ws = wb.Worksheet(1);
        Assert.Equal(2, ws.Cell("A1").GetDouble());
        Assert.Equal("hello", ws.Cell("B1").GetText());
        Assert.Equal("SUM(A1:A2)", ws.Cell("A3").FormulaA1);
        Assert.Equal(5, ws.Cell("A3").CachedValue.GetNumber());
        Assert.Equal("B1&\"!\"", ws.Cell("B2").FormulaA1);
        Assert.Equal("hello!", ws.Cell("B2").CachedValue.GetText());
        Assert.True(ws.Cell("C1").CachedValue.GetBoolean());
        Assert.Equal(XLError.DivisionByZero, ws.Cell("C2").CachedValue.GetError());
        Assert.True(ws.Cell("D1").Value.IsBoolean);
    }

    [Fact]
    public void Excel_writes_every_sheet_and_cross_sheet_results()
    {
        var a = Ws("Budget", ("A1", "10"));
        var b = Ws("Summary", ("A1", "=Budget!A1*2"));
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { a, b }, Us));
        Assert.Equal(new[] { "Budget", "Summary" }, wb.Worksheets.Select(w => w.Name).ToArray());
        Assert.Equal("Budget!A1*2", wb.Worksheet(2).Cell("A1").FormulaA1);
        Assert.Equal(20, wb.Worksheet(2).Cell("A1").CachedValue.GetNumber());
    }

    [Fact]
    public void Excel_circular_reference_is_exported_as_an_error_value()
    {
        var s = Ws("S", ("A1", "=B1"), ("B1", "=A1"));
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { s }, Us));
        Assert.True(wb.Worksheet(1).Cell("A1").CachedValue.IsError);
    }

    [Fact]
    public void Excel_maps_formatting()
    {
        var s = new Worksheet { Name = "F" };
        s.Cells["A1"] = new SheetCell
        {
            Value = "0.25", Bold = true, Italic = true, Underline = true, Alignment = SheetCellAlignment.Center,
            Format = SheetNumberFormat.Percent, FontFamily = "Arial", FontSize = 14, Color = "#FF0000", Background = "#FEF3C7",
        };
        s.Cells["B1"] = new SheetCell { Value = "1234.5", Format = SheetNumberFormat.Number, Alignment = SheetCellAlignment.Right };
        s.Cells["C1"] = new SheetCell { Value = "x", Alignment = SheetCellAlignment.Left };
        s.Cells["D1"] = new SheetCell { Background = "#112233" }; // formatting only

        using var wb = Read(SpreadsheetExport.ToExcel(new[] { s }, Us));
        var ws = wb.Worksheet(1);
        var a = ws.Cell("A1").Style;
        Assert.True(a.Font.Bold);
        Assert.True(a.Font.Italic);
        Assert.Equal(XLFontUnderlineValues.Single, a.Font.Underline);
        Assert.Equal(XLAlignmentHorizontalValues.Center, a.Alignment.Horizontal);
        Assert.Equal(10, a.NumberFormat.NumberFormatId);
        Assert.Equal("Arial", a.Font.FontName);
        Assert.Equal(14, a.Font.FontSize);
        Assert.Equal("FFFF0000", a.Font.FontColor.Color.ToArgb().ToString("X8"));
        Assert.Equal("FFFEF3C7", a.Fill.BackgroundColor.Color.ToArgb().ToString("X8"));
        Assert.Equal(XLAlignmentHorizontalValues.Right, ws.Cell("B1").Style.Alignment.Horizontal);
        Assert.Equal(4, ws.Cell("B1").Style.NumberFormat.NumberFormatId);
        Assert.Equal(XLAlignmentHorizontalValues.Left, ws.Cell("C1").Style.Alignment.Horizontal);
        Assert.Equal("FF112233", ws.Cell("D1").Style.Fill.BackgroundColor.Color.ToArgb().ToString("X8"));
    }

    [Fact]
    public void Excel_currency_follows_the_culture()
    {
        var s = Ws("S", ("A1", "5"));
        s.Cells["A1"].Format = SheetNumberFormat.Currency;
        using var us = Read(SpreadsheetExport.ToExcel(new[] { s }, Us));
        using var de = Read(SpreadsheetExport.ToExcel(new[] { s }, De));
        Assert.Contains("$", us.Worksheet(1).Cell("A1").Style.NumberFormat.Format);
        Assert.Contains("€", de.Worksheet(1).Cell("A1").Style.NumberFormat.Format);
    }

    [Fact]
    public void Excel_carries_frozen_panes_widths_and_heights()
    {
        var s = Ws("S", ("A1", "1"), ("C3", "2"));
        s.FrozenRows = 2;
        s.FrozenColumns = 1;
        s.ColumnWidths["B"] = 200;
        s.ColumnWidths["c"] = 150;
        s.RowHeights[2] = 48;
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { s }, Us));
        var ws = wb.Worksheet(1);
        Assert.Equal(2, ws.SheetView.SplitRow);
        Assert.Equal(1, ws.SheetView.SplitColumn);
        Assert.Equal((200 - 5) / 7.0, ws.Column(2).Width, 1);
        Assert.Equal((150 - 5) / 7.0, ws.Column(3).Width, 1);
        Assert.Equal(36, ws.Row(2).Height, 2);
    }

    [Fact]
    public void Excel_default_column_width_is_104_and_can_be_changed()
    {
        var s = Ws("S", ("A1", "1"));
        string Width(byte[] b) => Entry(b, "xl/worksheets/sheet1.xml").Descendants()
            .First(e => e.Name.LocalName == "sheetFormatPr").Attribute("defaultColWidth")!.Value;
        Assert.Equal(XlsxWriter.PxToColumnWidth(104).ToString("R", CultureInfo.InvariantCulture), Width(SpreadsheetExport.ToExcel(new[] { s }, Us)));
        Assert.Equal(XlsxWriter.PxToColumnWidth(150).ToString("R", CultureInfo.InvariantCulture), Width(SpreadsheetExport.ToExcel(new[] { s }, Us, 150)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpreadsheetExport.ToExcel(new[] { s }, Us, 0));
    }

    [Fact]
    public void Excel_asks_for_full_recalculation_on_open()
    {
        var bytes = SpreadsheetExport.ToExcel(new[] { Ws("S", ("A1", "=1+1")) }, Us);
        var calc = Entry(bytes, "xl/workbook.xml").Descendants().First(e => e.Name.LocalName == "calcPr");
        Assert.Equal("1", calc.Attribute("fullCalcOnLoad")!.Value);
    }

    [Fact]
    public void Writer_leaves_fullCalcOnLoad_off_by_default_and_writes_it_when_asked()
    {
        XDocument Wb(bool on)
        {
            var w = new XlsxWorkbook { FullCalcOnLoad = on };
            w.Sheets.Add(new XlsxSheet("S"));
            return Entry(XlsxWriter.Write(w, Us), "xl/workbook.xml");
        }
        Assert.False(new XlsxWorkbook().FullCalcOnLoad);
        Assert.Null(Wb(false).Descendants().First(e => e.Name.LocalName == "calcPr").Attribute("fullCalcOnLoad"));
        Assert.Equal("1", Wb(true).Descendants().First(e => e.Name.LocalName == "calcPr").Attribute("fullCalcOnLoad")!.Value);
    }

    [Fact]
    public void Excel_renames_sheets_and_rewrites_formula_references()
    {
        var q = Ws("Q1 sales", ("A1", "5"));
        var bad = Ws("a/b", ("A1", "7"));
        var sum = Ws("Sum", ("A1", "='Q1 sales'!A1+'a/b'!A1"), ("A2", "=SUM('q1 SALES'!A1:A3)"), ("A3", "=Sum!A1"));
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { q, bad, sum }, Us));
        Assert.Equal(new[] { "Q1 sales", "a_b", "Sum" }, wb.Worksheets.Select(w => w.Name).ToArray());
        var ws = wb.Worksheet("Sum");
        Assert.Equal("'Q1 sales'!A1+a_b!A1", ws.Cell("A1").FormulaA1);
        Assert.Equal(12, ws.Cell("A1").CachedValue.GetNumber());
        Assert.Equal(5, ws.Cell("A2").CachedValue.GetNumber());
        Assert.Equal("Sum!A1", ws.Cell("A3").FormulaA1);
    }

    [Fact]
    public void Excel_rewrites_references_to_a_sheet_whose_name_changes()
    {
        var a = Ws("Data/2024", ("A1", "4"));
        var b = Ws("Data:2024", ("A1", "9")); // sanitises to the same name -> "Data_2024 (2)"
        var c = Ws("C", ("A1", "='Data/2024'!A1"), ("A2", "='Data:2024'!A1"));
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { a, b, c }, Us));
        Assert.Equal(new[] { "Data_2024", "Data_2024 (2)", "C" }, wb.Worksheets.Select(w => w.Name).ToArray());
        Assert.Equal("Data_2024!A1", wb.Worksheet("C").Cell("A1").FormulaA1);
        Assert.Equal("'Data_2024 (2)'!A1", wb.Worksheet("C").Cell("A2").FormulaA1);
        Assert.Equal(9, wb.Worksheet("C").Cell("A2").CachedValue.GetNumber());
    }

    [Fact]
    public void Excel_does_not_change_the_given_sheets()
    {
        var a = Ws("a/b", ("A1", "1"));
        var c = Ws("C", ("A1", "='a/b'!A1"));
        SpreadsheetExport.ToExcel(new[] { a, c }, Us);
        Assert.Equal("a/b", a.Name);
        Assert.Equal("='a/b'!A1", c.Cells["A1"].Value);
    }

    [Fact]
    public void Excel_saves_a_table_as_its_cells()
    {
        var s = Ws("T", ("A1", "Name"), ("B1", "Qty"), ("A2", "x"), ("B2", "3"));
        s.Tables.Add(new SheetTable { Range = "A1:B2" });
        var bytes = SpreadsheetExport.ToExcel(new[] { s }, Us);
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.Equal("Name", ws.Cell("A1").GetText());
        Assert.Equal(3, ws.Cell("B2").GetDouble());
        Assert.Empty(ws.Tables);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("table", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Excel_writes_an_unparsable_formula_as_its_error_value_only()
    {
        var s = Ws("S", ("A1", "5"), ("B1", "=SUM(A1"), ("C1", "=A1+*2"), ("D1", "=A1*2"));
        var bytes = SpreadsheetExport.ToExcel(new[] { s }, Us);
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        foreach (var a in new[] { "B1", "C1" })
        {
            Assert.False(ws.Cell(a).HasFormula);
            Assert.True(ws.Cell(a).Value.IsError);
            Assert.Equal(XLError.NameNotRecognized, ws.Cell(a).Value.GetError());
        }
        var sheet = Entry(bytes, "xl/worksheets/sheet1.xml");
        Assert.Equal(1, sheet.Descendants().Count(e => e.Name.LocalName == "f"));
        Assert.Equal(5, ws.Cell("A1").GetDouble());
        Assert.Equal("A1*2", ws.Cell("D1").FormulaA1);
        Assert.Equal(10, ws.Cell("D1").CachedValue.GetNumber());
    }

    [Fact]
    public void Excel_with_no_sheets_still_opens()
    {
        using var wb = Read(SpreadsheetExport.ToExcel(Array.Empty<Worksheet>(), Us));
        Assert.Single(wb.Worksheets);
    }

    [Fact]
    public void Excel_ignores_unparsable_addresses_and_keys()
    {
        var s = Ws("S", ("A1", "1"), ("nonsense", "2"), ("ZZZZ9", "3"));
        s.ColumnWidths["!!"] = 100;
        s.RowHeights[0] = 30;
        using var wb = Read(SpreadsheetExport.ToExcel(new[] { s }, Us));
        Assert.Equal(1, wb.Worksheet(1).Cell("A1").GetDouble());
    }

    [Fact]
    public void Null_arguments_throw()
    {
        Assert.Throws<ArgumentNullException>(() => SpreadsheetExport.ToExcel(null!));
        Assert.Throws<ArgumentNullException>(() => SpreadsheetExport.ToCsv((Worksheet)null!));
        Assert.Throws<ArgumentNullException>(() => SpreadsheetExport.ToCsv((IReadOnlyList<Worksheet>)null!, 0));
        Assert.Throws<ArgumentNullException>(() => SpreadsheetExport.Export(null!, SpreadsheetExportFormat.Excel));
    }

    // ------------------------------------------------------------------ csv

    [Fact]
    public void Csv_has_bom_crlf_and_comma_separators()
    {
        var s = Ws("S", ("A1", "a"), ("B1", "b"), ("A2", "c"), ("B2", "d"));
        var bytes = SpreadsheetExport.ToCsv(s, Us);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal("a,b\r\nc,d\r\n", Csv(bytes));
    }

    [Fact]
    public void Csv_quotes_fields_per_rfc_4180()
    {
        var s = Ws("S", ("A1", "x,y"), ("B1", "say \"hi\""), ("C1", "line1\nline2"), ("D1", "cr\rx"), ("E1", "plain"));
        Assert.Equal("\"x,y\",\"say \"\"hi\"\"\",\"line1\nline2\",\"cr\rx\",plain\r\n", Csv(SpreadsheetExport.ToCsv(s, Us)));
    }

    [Fact]
    public void Csv_keeps_umlauts_as_utf8()
    {
        var bytes = SpreadsheetExport.ToCsv(Ws("S", ("A1", "Größe")), Us);
        Assert.Equal("Größe\r\n", Csv(bytes));
        Assert.Contains((byte)0xC3, bytes);
    }

    [Fact]
    public void Csv_shows_what_cells_show_in_the_given_culture()
    {
        var s = Ws("S", ("A1", "1234.5"), ("A2", "0.25"), ("A3", "=A1/3"));
        s.Cells["A1"].Format = SheetNumberFormat.Number;
        s.Cells["A2"].Format = SheetNumberFormat.Percent;
        var us = Csv(SpreadsheetExport.ToCsv(s, Us)).Split("\r\n");
        var de = Csv(SpreadsheetExport.ToCsv(s, De)).Split("\r\n");
        Assert.Equal("\"1,234.50\"", us[0]);
        Assert.Equal("411.5", us[2]);
        Assert.Contains("25", us[1]);
        Assert.Equal("\"1.234,50\"", de[0]);
        Assert.Equal("\"411,5\"", de[2]);
        Assert.Contains("25", de[1]);
    }

    [Fact]
    public void Csv_uses_the_current_culture_when_none_is_given()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = De;
            Assert.Equal("1,5\r\n".Replace("1,5", "\"1,5\""), Csv(SpreadsheetExport.ToCsv(Ws("S", ("A1", "1.5")))));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Theory]
    [InlineData("+cmd")]
    [InlineData("-cmd")]
    [InlineData("@SUM")]
    [InlineData("\tx")]
    [InlineData("\rx")]
    public void Csv_prefixes_text_that_could_run_as_a_formula(string text)
    {
        var s = Ws("S", ("A1", text));
        var csv = Csv(SpreadsheetExport.ToCsv(s, Us));
        Assert.StartsWith("'" + text.Replace("\r", "\r"), csv.TrimStart('"'));
    }

    [Fact]
    public void Csv_prefixes_formula_results_that_are_text_but_not_numbers()
    {
        var s = Ws("S", ("A1", "=\"=evil\""), ("A2", "-5"), ("A3", "=-A2"), ("A4", "=0-5"), ("A5", "=\"-x\""));
        var csv = Csv(SpreadsheetExport.ToCsv(s, Us)).Split("\r\n");
        Assert.Equal("'=evil", csv[0]);
        Assert.Equal("-5", csv[1]);
        Assert.Equal("5", csv[2]);
        Assert.Equal("-5", csv[3]);
        Assert.Equal("'-x", csv[4]);
    }

    [Fact]
    public void Csv_does_not_prefix_negative_formatted_numbers_or_errors()
    {
        var s = Ws("S", ("A1", "-1234.5"), ("A2", "=1/0"));
        s.Cells["A1"].Format = SheetNumberFormat.Number;
        var csv = Csv(SpreadsheetExport.ToCsv(s, Us)).Split("\r\n");
        Assert.Equal("-1,234.50", csv[0].Trim('"'));
        Assert.Equal("#DIV/0!", csv[1]);
    }

    [Fact]
    public void Csv_covers_the_used_range_from_a1()
    {
        var s = Ws("S", ("B2", "x"), ("D3", "y"));
        s.Cells["Z50"] = new SheetCell { Bold = true, Background = "#FF0000" }; // formatting only, not used range
        Assert.Equal(",,,\r\n,x,,\r\n,,,y\r\n", Csv(SpreadsheetExport.ToCsv(s, Us)));
    }

    [Fact]
    public void Csv_of_an_empty_sheet_is_just_the_bom()
    {
        var bytes = SpreadsheetExport.ToCsv(new Worksheet(), Us);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes);
    }

    [Fact]
    public void Csv_single_sheet_overload_cannot_resolve_other_sheets()
    {
        var b = Ws("Summary", ("A1", "=Budget!A1*2"), ("B1", "=Summary!C1"), ("C1", "7"));
        Assert.Equal("#REF!,7,7\r\n", Csv(SpreadsheetExport.ToCsv(b, Us)));
    }

    [Fact]
    public void Csv_workbook_overload_computes_cross_sheet_values()
    {
        var a = Ws("Budget", ("A1", "10"));
        var b = Ws("Summary", ("A1", "=Budget!A1*2"));
        var sheets = new[] { a, b };
        Assert.Equal("20\r\n", Csv(SpreadsheetExport.ToCsv(sheets, 1, Us)));
        Assert.Equal("10\r\n", Csv(SpreadsheetExport.ToCsv(sheets, 0, Us)));
    }

    [Fact]
    public void Csv_refuses_a_huge_used_range_fast_and_without_allocating_much()
    {
        var s = Ws("S", ("A1", "x"), ("XFD1048576", "y"));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var ex = Assert.Throws<InvalidOperationException>(() => SpreadsheetExport.ToCsv(s, Us));
        sw.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Contains("too large for CSV", ex.Message);
        Assert.True(sw.ElapsedMilliseconds < 100, $"took {sw.ElapsedMilliseconds} ms");
        Assert.True(allocated < 5_000_000, $"allocated {allocated} bytes");
        Assert.Throws<InvalidOperationException>(() =>
            SpreadsheetExport.Export(new[] { s }, SpreadsheetExportFormat.Csv, null, 0, Us));
    }

    [Fact]
    public void Csv_limit_is_ten_million_cells()
    {
        // 10,000 rows x 1,000 columns = exactly 10,000,000 is allowed; one more row is not.
        var ok = Ws("S", ("A1", "x"), ("ALL10000", "y"));
        Assert.True(SpreadsheetExport.ToCsv(ok, Us).Length > 10_000_000);
        var tooMany = Ws("S", ("A1", "x"), ("ALL10001", "y"));
        Assert.Throws<InvalidOperationException>(() => SpreadsheetExport.ToCsv(tooMany, Us));
    }

    [Fact]
    public void Csv_sparse_sheet_with_empty_rows_and_gaps_keeps_every_separator()
    {
        var s = Ws("S", ("C1", "a"), ("A4", "b"), ("E4", "c"), ("$B$4", "d"));
        Assert.Equal(",,a,,\r\n,,,,\r\n,,,,\r\nb,d,,,c\r\n", Csv(SpreadsheetExport.ToCsv(s, Us)));
    }

    [Fact]
    public void Excel_with_a_far_away_cell_does_not_walk_the_dense_range()
    {
        var s = Ws("S", ("A1", "x"), ("XFD1048576", "y"));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bytes = SpreadsheetExport.ToExcel(new[] { s }, Us);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 1000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.True(bytes.Length < 20_000);
        using var wb = Read(bytes);
        Assert.Equal("y", wb.Worksheet(1).Cell("XFD1048576").GetText());
    }

    [Fact]
    public void Csv_rejects_a_bad_sheet_index()
    {
        var sheets = new[] { Ws("A") };
        Assert.Throws<ArgumentOutOfRangeException>(() => SpreadsheetExport.ToCsv(sheets, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpreadsheetExport.ToCsv(sheets, -1));
    }

    // ------------------------------------------------------------------ export

    [Fact]
    public void Export_excel_has_name_extension_and_media_type()
    {
        var f = SpreadsheetExport.Export(new[] { Ws("S", ("A1", "1")) }, SpreadsheetExportFormat.Excel, "report", culture: Us);
        Assert.Equal("report.xlsx", f.FileName);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", f.ContentType);
        using var wb = Read(f.Content);
        Assert.Equal(1, wb.Worksheet(1).Cell("A1").GetDouble());
    }

    [Fact]
    public void Export_csv_has_name_extension_media_type_and_the_chosen_sheet()
    {
        var sheets = new[] { Ws("A", ("A1", "first")), Ws("B", ("A1", "second")) };
        var f = SpreadsheetExport.Export(sheets, SpreadsheetExportFormat.Csv, "data", 1, Us);
        Assert.Equal("data.csv", f.FileName);
        Assert.Equal("text/csv", f.ContentType);
        Assert.Equal("second\r\n", Csv(f.Content));
    }

    [Fact]
    public void Export_defaults_the_file_name_to_workbook()
    {
        var sheets = new[] { Ws("A", ("A1", "1")) };
        Assert.Equal("workbook.xlsx", SpreadsheetExport.Export(sheets, SpreadsheetExportFormat.Excel).FileName);
        Assert.Equal("workbook.csv", SpreadsheetExport.Export(sheets, SpreadsheetExportFormat.Csv, "  ").FileName);
    }

    [Theory]
    [InlineData("../../etc/passwd", ".._.._etc_passwd")]
    [InlineData("a\\b", "a_b")]
    [InlineData("a:b*c?d\"e<f>g|h", "a_b_c_d_e_f_g_h")]
    [InlineData("name.", "name")]
    [InlineData("  spaced name  ", "spaced name")]
    [InlineData("...", "workbook")]
    [InlineData("Quartalsübersicht", "Quartalsübersicht")]
    [InlineData("a\tb\nc", "a_b_c")]
    public void Export_sanitises_the_file_name(string input, string expected)
    {
        var f = SpreadsheetExport.Export(new[] { Ws("A") }, SpreadsheetExportFormat.Csv, input);
        Assert.Equal(expected + ".csv", f.FileName);
        Assert.DoesNotContain('/', f.FileName);
        Assert.DoesNotContain('\\', f.FileName);
    }

    [Fact]
    public void Export_rejects_an_unknown_format()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SpreadsheetExport.Export(new[] { Ws("A") }, (SpreadsheetExportFormat)99));
    }
}
