using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ClosedXML.Excel;
using Lumeo.Xlsx;
using Xunit;

namespace Lumeo.Tests.Components.Spreadsheet.Xlsx;

/// <summary>
/// Round-trips the internal OOXML writer through ClosedXML (test-only dependency) and inspects the raw package.
/// </summary>
public class XlsxWriterTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static XlsxCell Num(double n, XlsxStyle? style = null) =>
        new() { Value = XlsxValue.FromNumber(n), Style = style ?? XlsxStyle.Default };

    private static XlsxCell Text(string s, XlsxStyle? style = null) =>
        new() { Value = XlsxValue.FromText(s), Style = style ?? XlsxStyle.Default };

    private static XLWorkbook Read(byte[] bytes) => new(new MemoryStream(bytes));

    private static byte[] Single(Action<XlsxSheet> fill, CultureInfo? culture = null)
    {
        var wb = new XlsxWorkbook();
        var sheet = new XlsxSheet("Sheet1");
        fill(sheet);
        wb.Sheets.Add(sheet);
        return XlsxWriter.Write(wb, culture ?? Us);
    }

    [Fact]
    public void Empty_workbook_still_has_one_sheet()
    {
        using var wb = Read(XlsxWriter.Write(new XlsxWorkbook(), Us));
        Assert.Single(wb.Worksheets);
        Assert.Equal("Sheet1", wb.Worksheet(1).Name);
    }

    [Fact]
    public void Sheet_names_and_order_are_preserved()
    {
        var w = new XlsxWorkbook();
        foreach (var n in new[] { "Budget", "Q1 Sales", "Zebra" }) w.Sheets.Add(new XlsxSheet(n));
        using var wb = Read(XlsxWriter.Write(w, Us));
        Assert.Equal(new[] { "Budget", "Q1 Sales", "Zebra" }, wb.Worksheets.Select(s => s.Name).ToArray());
    }

    [Fact]
    public void Many_sheets()
    {
        var w = new XlsxWorkbook();
        for (var i = 0; i < 60; i++)
        {
            var s = new XlsxSheet("S" + i);
            s.Set(0, 0, Num(i));
            w.Sheets.Add(s);
        }
        using var wb = Read(XlsxWriter.Write(w, Us));
        Assert.Equal(60, wb.Worksheets.Count);
        Assert.Equal(59, wb.Worksheet(60).Cell("A1").GetDouble());
    }

    [Fact]
    public void Sheet_names_are_sanitised_per_excel_rules()
    {
        var names = XlsxNames.Sanitize(new string?[]
        {
            "a[b]c:d*e?f/g\\h", "", "   ", "'quoted'", new string('x', 40), "Dup", "dup", "DUP",
            new string('y', 31), new string('y', 31), "History",
        });
        Assert.Equal("a_b_c_d_e_f_g_h", names[0]);
        Assert.Equal("Sheet2", names[1]);
        Assert.Equal("Sheet3", names[2]);
        Assert.Equal("quoted", names[3]);
        Assert.Equal(31, names[4].Length);
        Assert.Equal("Dup", names[5]);
        Assert.Equal("dup (2)", names[6]);
        Assert.Equal("DUP (3)", names[7]);
        Assert.Equal(new string('y', 31), names[8]);
        Assert.Equal(31, names[9].Length);
        Assert.EndsWith(" (2)", names[9]);
        Assert.Equal("History_", names[10]);
        Assert.Equal(names.Length, names.Select(n => n.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void Written_sheet_names_are_the_sanitised_ones()
    {
        var w = new XlsxWorkbook();
        w.Sheets.Add(new XlsxSheet("A/B"));
        w.Sheets.Add(new XlsxSheet("a/b"));
        using var wb = Read(XlsxWriter.Write(w, Us));
        Assert.Equal(new[] { "A_B", "a_b (2)" }, wb.Worksheets.Select(s => s.Name).ToArray());
    }

    [Theory]
    [InlineData("Budget", "Budget")]
    [InlineData("My Sheet", "'My Sheet'")]
    [InlineData("It's", "'It''s'")]
    [InlineData("A1", "'A1'")]
    [InlineData("2024", "'2024'")]
    [InlineData("R1C1", "'R1C1'")]
    [InlineData("Q1-Sales", "'Q1-Sales'")]
    [InlineData("Sheet_1", "Sheet_1")]
    [InlineData("Über", "Über")]
    public void QuoteSheetName_matches_excel(string name, string expected) =>
        Assert.Equal(expected, XlsxNames.QuoteSheetName(name));

    [Fact]
    public void Numbers_text_booleans_and_errors_round_trip()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Num(1.5));
            s.Set(0, 1, Text("hello"));
            s.Set(0, 2, new XlsxCell { Value = XlsxValue.FromBool(true) });
            s.Set(0, 3, new XlsxCell { Value = XlsxValue.FromBool(false) });
            s.Set(0, 4, new XlsxCell { Value = XlsxValue.FromError("#DIV/0!") });
            s.Set(0, 5, Num(-0.000012345));
            s.Set(0, 6, Num(1e300));
            s.Set(0, 7, new XlsxCell { Value = XlsxValue.Blank, Style = new XlsxStyle { Bold = true } });
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.Equal(1.5, ws.Cell("A1").GetDouble());
        Assert.Equal("hello", ws.Cell("B1").GetText());
        Assert.True(ws.Cell("C1").Value.IsBoolean && ws.Cell("C1").GetBoolean());
        Assert.True(ws.Cell("D1").Value.IsBoolean && !ws.Cell("D1").GetBoolean());
        Assert.True(ws.Cell("E1").Value.IsError);
        Assert.Equal(XLError.DivisionByZero, ws.Cell("E1").Value.GetError());
        Assert.Equal(-0.000012345, ws.Cell("F1").GetDouble());
        Assert.Equal(1e300, ws.Cell("G1").GetDouble());
        Assert.True(ws.Cell("H1").IsEmpty(XLCellsUsedOptions.Contents));
        Assert.True(ws.Cell("H1").Style.Font.Bold);
    }

    [Fact]
    public void Nan_and_infinity_become_num_errors()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Num(double.NaN));
            s.Set(0, 1, Num(double.PositiveInfinity));
        });
        using var wb = Read(bytes);
        Assert.Equal(XLError.NumberInvalid, wb.Worksheet(1).Cell("A1").Value.GetError());
        Assert.Equal(XLError.NumberInvalid, wb.Worksheet(1).Cell("B1").Value.GetError());
    }

    [Fact]
    public void Formulas_keep_text_and_cached_values()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Num(2));
            s.Set(1, 0, Num(3));
            s.Set(2, 0, new XlsxCell { Formula = "SUM(A1:A2)", Value = XlsxValue.FromNumber(5) });
            s.Set(2, 1, new XlsxCell { Formula = "=A3&\"x\"", Value = XlsxValue.FromText("5x") }); // leading = tolerated
            s.Set(2, 2, new XlsxCell { Formula = "A3>1", Value = XlsxValue.FromBool(true) });
            s.Set(2, 3, new XlsxCell { Formula = "1/0", Value = XlsxValue.FromError("#DIV/0!") });
            s.Set(2, 4, new XlsxCell { Formula = "IF(A1>1,\"a<b & c\",\"\")", Value = XlsxValue.FromText("a<b & c") });
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.Equal("SUM(A1:A2)", ws.Cell("A3").FormulaA1);
        Assert.Equal(5, ws.Cell("A3").CachedValue.GetNumber());
        Assert.Equal("A3&\"x\"", ws.Cell("B3").FormulaA1);
        Assert.Equal("5x", ws.Cell("B3").CachedValue.GetText());
        Assert.True(ws.Cell("C3").CachedValue.GetBoolean());
        Assert.Equal(XLError.DivisionByZero, ws.Cell("D3").CachedValue.GetError());
        Assert.Equal("IF(A1>1,\"a<b & c\",\"\")", ws.Cell("E3").FormulaA1);
        Assert.Equal("a<b & c", ws.Cell("E3").CachedValue.GetText());
    }

    [Fact]
    public void Circular_and_unknown_errors_are_written_as_value_error_with_formula()
    {
        // Excel has no #CIRC!. The formula stays, the cached result is #VALUE!.
        var bytes = Single(s => s.Set(0, 0, new XlsxCell { Formula = "A1+1", Value = XlsxValue.FromError("#CIRC!") }));
        using var wb = Read(bytes);
        Assert.Equal("A1+1", wb.Worksheet(1).Cell("A1").FormulaA1);
        Assert.Equal(XLError.IncompatibleValue, wb.Worksheet(1).Cell("A1").CachedValue.GetError());
    }

    [Fact]
    public void Cross_sheet_references_survive()
    {
        var w = new XlsxWorkbook();
        var a = new XlsxSheet("Budget");
        a.Set(3, 1, Num(42));
        var b = new XlsxSheet("My Sheet");
        b.Set(0, 0, new XlsxCell
        {
            Formula = XlsxNames.QuoteSheetName("Budget") + "!B4+" + XlsxNames.QuoteSheetName("My Sheet") + "!B1",
            Value = XlsxValue.FromNumber(42),
        });
        w.Sheets.Add(a);
        w.Sheets.Add(b);
        using var wb = Read(XlsxWriter.Write(w, Us));
        Assert.Equal("Budget!B4+'My Sheet'!B1", wb.Worksheet("My Sheet").Cell("A1").FormulaA1);
    }

    [Fact]
    public void Post_2007_functions_get_the_xlfn_prefix_outside_strings_only()
    {
        Assert.Equal("_xlfn.CONCAT(A1,\"CONCAT(\")", XlsxNames.PrefixFutureFunctions("concat(A1,\"CONCAT(\")"));
        Assert.Equal("_xlfn.STDEV.S(A1:A9)+SUM(A1)", XlsxNames.PrefixFutureFunctions("STDEV.S(A1:A9)+SUM(A1)"));
        Assert.Equal("MYCONCAT(A1)", XlsxNames.PrefixFutureFunctions("MYCONCAT(A1)"));
        Assert.Equal("_xlfn.IFS(A1,1,TRUE,2)", XlsxNames.PrefixFutureFunctions("IFS(A1,1,TRUE,2)"));
        Assert.Equal("\"a\"\"IFS(\"", XlsxNames.PrefixFutureFunctions("\"a\"\"IFS(\""));
    }

    [Fact]
    public void Character_formatting_round_trips()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Text("b", new XlsxStyle { Bold = true }));
            s.Set(0, 1, Text("i", new XlsxStyle { Italic = true }));
            s.Set(0, 2, Text("u", new XlsxStyle { Underline = true }));
            s.Set(0, 3, Text("all", new XlsxStyle { Bold = true, Italic = true, Underline = true }));
            s.Set(0, 4, Text("plain"));
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.True(ws.Cell("A1").Style.Font.Bold);
        Assert.False(ws.Cell("A1").Style.Font.Italic);
        Assert.True(ws.Cell("B1").Style.Font.Italic);
        Assert.Equal(XLFontUnderlineValues.Single, ws.Cell("C1").Style.Font.Underline);
        Assert.True(ws.Cell("D1").Style.Font.Bold && ws.Cell("D1").Style.Font.Italic);
        Assert.Equal(XLFontUnderlineValues.None, ws.Cell("E1").Style.Font.Underline);
        Assert.False(ws.Cell("E1").Style.Font.Bold);
    }

    [Theory]
    [InlineData("General", XLAlignmentHorizontalValues.General)]
    [InlineData("Left", XLAlignmentHorizontalValues.Left)]
    [InlineData("Center", XLAlignmentHorizontalValues.Center)]
    [InlineData("Right", XLAlignmentHorizontalValues.Right)]
    public void Alignment_round_trips(string oursName, XLAlignmentHorizontalValues theirs)
    {
        using var wb = Read(Single(s => s.Set(0, 0, Text("x", new XlsxStyle { Align = Enum.Parse<XlsxHAlign>(oursName) }))));
        Assert.Equal(theirs, wb.Worksheet(1).Cell("A1").Style.Alignment.Horizontal);
    }

    [Fact]
    public void Number_formats_round_trip()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Num(1234.5, new XlsxStyle { Format = XlsxNumberFormat.General }));
            s.Set(0, 1, Num(1234.5, new XlsxStyle { Format = XlsxNumberFormat.Number }));
            s.Set(0, 2, Num(1234.5, new XlsxStyle { Format = XlsxNumberFormat.Currency }));
            s.Set(0, 3, Num(0.25, new XlsxStyle { Format = XlsxNumberFormat.Percent }));
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.Equal(0, ws.Cell("A1").Style.NumberFormat.NumberFormatId);
        Assert.Equal(4, ws.Cell("B1").Style.NumberFormat.NumberFormatId); // built-in #,##0.00
        Assert.Equal("\"$\"#,##0.00", ws.Cell("C1").Style.NumberFormat.Format);
        Assert.Equal(10, ws.Cell("D1").Style.NumberFormat.NumberFormatId); // built-in 0.00%
        Assert.Equal("1,234.50", ws.Cell("B1").GetFormattedString());
        Assert.Equal("25.00%", ws.Cell("D1").GetFormattedString());
    }

    [Fact]
    public void Currency_code_follows_the_culture()
    {
        Assert.Equal("\"$\"#,##0.00", XlsxWriter.CurrencyCode(Us));
        Assert.Equal("#,##0.00\" €\"", XlsxWriter.CurrencyCode(De));
        Assert.Equal("\"£\"#,##0.00", XlsxWriter.CurrencyCode(CultureInfo.GetCultureInfo("en-GB")));
        Assert.Equal("\"$\"#,##0.00", XlsxWriter.CurrencyCode(CultureInfo.InvariantCulture));

        var bytes = Single(s => s.Set(0, 0, Num(5, new XlsxStyle { Format = XlsxNumberFormat.Currency })), De);
        using var wb = Read(bytes);
        Assert.Equal("#,##0.00\" €\"", wb.Worksheet(1).Cell("A1").Style.NumberFormat.Format);
    }

    [Fact]
    public void Fonts_colours_and_fills_round_trip()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Text("x", new XlsxStyle
            {
                FontFamily = "Arial", FontSize = 14, FontColor = "#FF0000", FillColor = "#FEF3C7",
            }));
            s.Set(0, 1, Text("short", new XlsxStyle { FontColor = "#0f0", FillColor = "#112233AA" }));
            s.Set(0, 2, Text("bad", new XlsxStyle { FontColor = "red", FillColor = "nope" }));
            s.Set(0, 3, Text("def"));
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        var a = ws.Cell("A1").Style;
        Assert.Equal("Arial", a.Font.FontName);
        Assert.Equal(14, a.Font.FontSize);
        Assert.Equal("FFFF0000", a.Font.FontColor.Color.ToArgb().ToString("X8"));
        Assert.Equal(XLFillPatternValues.Solid, a.Fill.PatternType);
        Assert.Equal("FFFEF3C7", a.Fill.BackgroundColor.Color.ToArgb().ToString("X8"));

        var b = ws.Cell("B1").Style;
        Assert.Equal("FF00FF00", b.Font.FontColor.Color.ToArgb().ToString("X8"));
        Assert.Equal("FF112233", b.Fill.BackgroundColor.Color.ToArgb().ToString("X8"));

        Assert.Equal(XLFillPatternValues.None, ws.Cell("C1").Style.Fill.PatternType);
        Assert.Equal("Calibri", ws.Cell("D1").Style.Font.FontName);
        Assert.Equal(11, ws.Cell("D1").Style.Font.FontSize);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(0, 3)]
    [InlineData(2, 3)]
    public void Frozen_panes_round_trip(int rows, int cols)
    {
        var bytes = Single(s =>
        {
            s.FrozenRows = rows;
            s.FrozenColumns = cols;
            s.Set(0, 0, Num(1));
        });
        using var wb = Read(bytes);
        Assert.Equal(rows, wb.Worksheet(1).SheetView.SplitRow);
        Assert.Equal(cols, wb.Worksheet(1).SheetView.SplitColumn);
    }

    [Fact]
    public void Column_widths_and_row_heights_round_trip_within_rounding()
    {
        var bytes = Single(s =>
        {
            s.ColumnWidthsPx[0] = 64;   // Excel default
            s.ColumnWidthsPx[1] = 120;
            s.ColumnWidthsPx[2] = 120;  // merged with B in <cols>
            s.ColumnWidthsPx[5] = 300;
            s.RowHeightsPx[0] = 20;
            s.RowHeightsPx[4] = 48;     // row with no cells still gets its height
            s.Set(0, 0, Num(1));
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        // ClosedXML reports the displayed width (stored width minus the 5 px padding): (px - 5) / 7.
        Assert.Equal(8.43, ws.Column(1).Width, 1);
        Assert.Equal((120 - 5) / 7.0, ws.Column(2).Width, 1);
        Assert.Equal((120 - 5) / 7.0, ws.Column(3).Width, 1);
        Assert.Equal((300 - 5) / 7.0, ws.Column(6).Width, 1);
        var cols = Entry(bytes, "xl/worksheets/sheet1.xml").Descendants().Where(e => e.Name.LocalName == "col").ToList();
        Assert.Equal(3, cols.Count); // B and C merged
        Assert.Equal("9.140625", cols[0].Attribute("width")!.Value);
        Assert.Equal(15, ws.Row(1).Height, 2);
        Assert.Equal(36, ws.Row(5).Height, 2);
    }

    [Fact]
    public void Unit_formulas()
    {
        Assert.Equal(9.140625, XlsxWriter.PxToColumnWidth(64));
        Assert.Equal(0, XlsxWriter.PxToColumnWidth(0));
        Assert.Equal(15, XlsxWriter.PxToPoints(20));
    }

    [Fact]
    public void Default_column_width_and_row_height_are_written()
    {
        var bytes = Single(s =>
        {
            s.DefaultColumnWidthPx = 100;
            s.DefaultRowHeightPx = 24;
            s.Set(0, 0, Num(1));
        });
        var xml = Entry(bytes, "xl/worksheets/sheet1.xml");
        var fmt = xml.Descendants().First(e => e.Name.LocalName == "sheetFormatPr");
        Assert.Equal("18", fmt.Attribute("defaultRowHeight")!.Value);
        Assert.Equal(XlsxWriter.PxToColumnWidth(100).ToString("R", CultureInfo.InvariantCulture), fmt.Attribute("defaultColWidth")!.Value);
    }

    [Fact]
    public void Extreme_addresses_use_xfd_and_row_1048576()
    {
        Assert.Equal("A", XlsxWriter.ColumnLetters(0));
        Assert.Equal("Z", XlsxWriter.ColumnLetters(25));
        Assert.Equal("AA", XlsxWriter.ColumnLetters(26));
        Assert.Equal("AZ", XlsxWriter.ColumnLetters(51));
        Assert.Equal("BA", XlsxWriter.ColumnLetters(52));
        Assert.Equal("ZZ", XlsxWriter.ColumnLetters(701));
        Assert.Equal("AAA", XlsxWriter.ColumnLetters(702));
        Assert.Equal("XFD", XlsxWriter.ColumnLetters(16383));

        var bytes = Single(s =>
        {
            s.Set(1_048_575, 16_383, Text("corner"));
            s.Set(0, 0, Num(1));
        });
        using var wb = Read(bytes);
        Assert.Equal("corner", wb.Worksheet(1).Cell("XFD1048576").GetText());
        Assert.Equal(1, wb.Worksheet(1).Cell("A1").GetDouble());
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(1_048_576, 0)]
    [InlineData(0, 16_384)]
    public void Out_of_range_addresses_throw(int row, int col) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new XlsxSheet("s").Set(row, col, Num(1)));

    [Fact]
    public void Xml_special_characters_unicode_and_whitespace_survive()
    {
        const string tricky = "<&>\"' emoji \U0001F600 äöü 中文 مرحبا";
        var bytes = Single(s =>
        {
            s.Set(0, 0, Text(tricky));
            s.Set(1, 0, Text("  padded  "));
            s.Set(2, 0, Text("line1\nline2"));
            s.Set(3, 0, Text("=not a formula"));
            s.Set(4, 0, Text("</t></si><x>"));
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.Equal(tricky, ws.Cell("A1").GetText());
        Assert.Equal("  padded  ", ws.Cell("A2").GetText());
        Assert.Equal("line1\nline2", ws.Cell("A3").GetText().Replace("\r\n", "\n"));
        Assert.Equal("=not a formula", ws.Cell("A4").GetText());
        Assert.False(ws.Cell("A4").HasFormula);
        Assert.Equal("</t></si><x>", ws.Cell("A5").GetText());
    }

    [Fact]
    public void Characters_illegal_in_xml_are_stripped_instead_of_corrupting_the_file()
    {
        var bytes = Single(s =>
        {
            s.Set(0, 0, Text("a\u0000b\u0001c\u000Bd￾e\uD800f"));
            s.Set(0, 1, new XlsxCell { Formula = "A1&\"\u0002\"", Value = XlsxValue.FromText("x\u0003") });
        });
        using var wb = Read(bytes);
        Assert.Equal("abcdef", wb.Worksheet(1).Cell("A1").GetText());
        Assert.Equal("A1&\"\"", wb.Worksheet(1).Cell("B1").FormulaA1);
        // The XML itself must parse (XDocument would throw otherwise).
        Entry(bytes, "xl/sharedStrings.xml");
        Entry(bytes, "xl/worksheets/sheet1.xml");
    }

    [Fact]
    public void Sheet_name_with_illegal_xml_char_does_not_break_workbook()
    {
        var w = new XlsxWorkbook();
        w.Sheets.Add(new XlsxSheet("a\u0001b"));
        using var wb = Read(XlsxWriter.Write(w, Us));
        Assert.Equal("ab", wb.Worksheet(1).Name);
    }

    [Fact]
    public void Very_long_text_is_cut_at_the_excel_limit()
    {
        using var wb = Read(Single(s => s.Set(0, 0, Text(new string('z', 40_000)))));
        Assert.Equal(32_767, wb.Worksheet(1).Cell("A1").GetText().Length);
    }

    [Fact]
    public void Repeated_strings_are_shared()
    {
        var bytes = Single(s =>
        {
            for (var i = 0; i < 50; i++) s.Set(i, 0, Text("same"));
        });
        var sst = Entry(bytes, "xl/sharedStrings.xml").Root!;
        Assert.Equal("1", sst.Attribute("uniqueCount")!.Value);
        Assert.Equal("50", sst.Attribute("count")!.Value);
    }

    [Fact]
    public void Identical_styles_share_one_xf()
    {
        var st = new XlsxStyle { Bold = true, FillColor = "#FF0000" };
        var bytes = Single(s =>
        {
            for (var i = 0; i < 10; i++) s.Set(i, 0, Text("x", st with { }));
        });
        var xfs = Entry(bytes, "xl/styles.xml").Descendants().First(e => e.Name.LocalName == "cellXfs");
        Assert.Equal(2, xfs.Elements().Count()); // default + the one bold/red style
    }

    [Fact]
    public void Package_content_types_list_every_part_and_styles_have_mandatory_defaults()
    {
        var w = new XlsxWorkbook();
        for (var i = 0; i < 3; i++) w.Sheets.Add(new XlsxSheet("S" + i));
        var bytes = XlsxWriter.Write(w, Us);

        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var parts = zip.Entries.Select(e => "/" + e.FullName).ToList();
        Assert.Equal("[Content_Types].xml", zip.Entries[0].FullName);

        var ct = Entry(bytes, "[Content_Types].xml").Root!;
        var overrides = ct.Elements().Where(e => e.Name.LocalName == "Override")
            .Select(e => e.Attribute("PartName")!.Value).ToHashSet();
        var defaults = ct.Elements().Where(e => e.Name.LocalName == "Default")
            .Select(e => e.Attribute("Extension")!.Value).ToHashSet();
        foreach (var part in parts)
        {
            if (part == "/[Content_Types].xml") continue;
            var ext = part[(part.LastIndexOf('.') + 1)..];
            Assert.True(overrides.Contains(part) || defaults.Contains(ext), $"{part} is not covered by [Content_Types].xml");
        }
        foreach (var o in overrides) Assert.Contains(o, parts); // and nothing dangling
        Assert.Contains("/xl/worksheets/sheet3.xml", overrides);

        // Every relationship target exists.
        foreach (var relPart in parts.Where(p => p.EndsWith(".rels")))
        {
            var baseDir = relPart.Contains("/_rels/") ? relPart[..relPart.IndexOf("/_rels/", StringComparison.Ordinal)] : "";
            foreach (var r in Entry(bytes, relPart[1..]).Root!.Elements())
            {
                var target = r.Attribute("Target")!.Value;
                var full = target.StartsWith('/') ? target : (baseDir + "/" + target).Replace("//", "/");
                Assert.Contains(full, parts);
            }
        }

        // Excel refuses a styles part without the two default fills.
        var fills = Entry(bytes, "xl/styles.xml").Descendants().First(e => e.Name.LocalName == "fills");
        var pats = fills.Elements().Select(f => f.Elements().First().Attribute("patternType")!.Value).ToList();
        Assert.Equal("none", pats[0]);
        Assert.Equal("gray125", pats[1]);
    }

    [Fact]
    public void Output_is_deterministic()
    {
        byte[] Make()
        {
            var w = new XlsxWorkbook();
            var a = new XlsxSheet("A") { FrozenRows = 1, FrozenColumns = 1 };
            a.ColumnWidthsPx[0] = 100;
            a.Set(0, 0, Text("h", new XlsxStyle { Bold = true, FillColor = "#eee", Format = XlsxNumberFormat.Currency }));
            a.Set(1, 1, new XlsxCell { Formula = "A1&\"x\"", Value = XlsxValue.FromText("hx") });
            w.Sheets.Add(a);
            w.Sheets.Add(new XlsxSheet("B"));
            return XlsxWriter.Write(w, Us);
        }
        var first = Make();
        Thread.Sleep(1100); // would expose a clock-based timestamp
        Assert.Equal(first, Make());

        using var zip = new ZipArchive(new MemoryStream(first), ZipArchiveMode.Read);
        Assert.All(zip.Entries, e => Assert.Equal(new DateTime(1980, 1, 1, 0, 0, 0), e.LastWriteTime.DateTime));
    }

    [Fact]
    public void Cell_insertion_order_does_not_change_output()
    {
        byte[] Make(bool reverse)
        {
            var s = new XlsxSheet("S");
            var cells = Enumerable.Range(0, 20).Select(i => (Row: i % 5, Col: i / 5, V: i)).ToList();
            if (reverse) cells.Reverse();
            foreach (var c in cells) s.Set(c.Row, c.Col, Num(c.V));
            var w = new XlsxWorkbook();
            w.Sheets.Add(s);
            return XlsxWriter.Write(w, Us);
        }
        Assert.Equal(Make(false), Make(true));
    }

    [Fact]
    public void Large_sheet_round_trips()
    {
        var bytes = Single(s =>
        {
            for (var r = 0; r < 2000; r++)
                for (var c = 0; c < 20; c++)
                    s.Set(r, c, c % 2 == 0 ? Num(r * 100 + c) : Text("r" + r + "c" + c));
        });
        using var wb = Read(bytes);
        var ws = wb.Worksheet(1);
        Assert.Equal(1999 * 100 + 18, ws.Cell(2000, 19).GetDouble());
        Assert.Equal("r1999c19", ws.Cell(2000, 20).GetText());
    }

    private static XDocument Entry(byte[] bytes, string path)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var e = zip.GetEntry(path) ?? throw new InvalidOperationException("missing part " + path);
        using var s = e.Open();
        return XDocument.Load(s);
    }
}
