using System.Globalization;
using Lumeo.SpreadsheetEngine;
using Xunit;
using static Lumeo.Tests.Components.SpreadsheetEngineTests.Ss;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests;

public class AddressingTests
{
    [Theory]
    [InlineData(0, "A")] [InlineData(25, "Z")] [InlineData(26, "AA")] [InlineData(51, "AZ")] [InlineData(52, "BA")]
    [InlineData(701, "ZZ")] [InlineData(702, "AAA")] [InlineData(16383, "XFD")]
    public void Column_letters_round_trip(int index, string letters)
    {
        Assert.Equal(letters, CellAddress.ColumnName(index));
        Assert.True(CellAddress.TryParseColumn(letters.ToLowerInvariant(), out var back));
        Assert.Equal(index, back);
    }

    [Fact]
    public void Columns_beyond_XFD_are_rejected()
    {
        Assert.False(CellAddress.TryParseColumn("XFE", out _));
        Assert.False(CellAddress.TryParseColumn("AAAA", out _));
    }

    [Theory]
    [InlineData("B3", 2, 1)] [InlineData("$B$3", 2, 1)] [InlineData("b3", 2, 1)] [InlineData("A1", 0, 0)] [InlineData("XFD1048576", 1048575, 16383)]
    public void Parses_cells(string text, int row, int col)
    {
        Assert.True(CellAddress.TryParse(text, out var r, out var c));
        Assert.Equal((row, col), (r, c));
    }

    [Theory]
    [InlineData("")] [InlineData("B")] [InlineData("3")] [InlineData("B0")] [InlineData("B3x")] [InlineData("XFE1")] [InlineData("A1048577")]
    public void Rejects_bad_cells(string text) => Assert.False(CellAddress.TryParse(text, out _, out _));

    [Fact]
    public void Parses_and_orders_ranges()
    {
        Assert.True(CellAddress.TryParseRange("D8:B3", out var r1, out var c1, out var r2, out var c2));
        Assert.Equal((2, 1, 7, 3), (r1, c1, r2, c2));
        Assert.Equal("B3:D8", CellAddress.FormatRange(r1, c1, r2, c2));
        Assert.Equal("B3", CellAddress.FormatRange(2, 1, 2, 1));
    }

    [Theory]
    [InlineData("Q1", "Q1")] [InlineData("Sheet_1", "Sheet_1")] [InlineData("Q1 sales", "'Q1 sales'")] [InlineData("It's", "'It''s'")] [InlineData("2024", "'2024'")]
    public void Quotes_sheet_names_when_needed(string name, string quoted) => Assert.Equal(quoted, CellAddress.QuoteSheetName(name));
}

public class ParserTests
{
    private static double Num(string f) => Eval(f).Number;

    [Theory]
    [InlineData("=1+2*3", 7)]
    [InlineData("=(1+2)*3", 9)]
    [InlineData("=2^3^2", 64)]          // left-associative as in Excel
    [InlineData("=-2^2", 4)]            // unary minus binds tighter than ^
    [InlineData("=2^-1", 0.5)]
    [InlineData("=50%", 0.5)]
    [InlineData("=200*50%", 100)]
    [InlineData("=10-4-3", 3)]
    [InlineData("=100/10/5", 2)]
    [InlineData("=--3", 3)]
    [InlineData("=+3", 3)]
    [InlineData("=1.5e1+.5", 15.5)]
    [InlineData("=2*3^2", 18)]
    [InlineData("=1+2&\"\"", 3)]
    public void Arithmetic_precedence(string formula, double expected)
    {
        var v = Eval(formula);
        Assert.Equal(expected, v.IsText ? double.Parse(v.Text, CultureInfo.InvariantCulture) : v.Number, 10);
    }

    [Fact]
    public void Concatenation_binds_looser_than_addition_and_tighter_than_comparison()
    {
        Assert.Equal(T("3x"), Eval("=1+2&\"x\""));
        Assert.Equal(B(true), Eval("=1&2=\"12\""));
        Assert.Equal(B(true), Eval("=1+1=2"));
    }

    [Theory]
    [InlineData("=1<2", true)] [InlineData("=2<=2", true)] [InlineData("=3>4", false)] [InlineData("=3>=4", false)]
    [InlineData("=1<>2", true)] [InlineData("=1=1", true)] [InlineData("=\"a\"=\"A\"", true)] [InlineData("=\"a\"<\"b\"", true)]
    [InlineData("=TRUE>1", true)] [InlineData("=\"a\">1", true)] [InlineData("=\"3\"=3", false)]
    public void Comparisons(string formula, bool expected) => Assert.Equal(B(expected), Eval(formula));

    [Fact]
    public void Strings_escape_quotes_and_literals_are_case_insensitive_for_booleans()
    {
        Assert.Equal(T("say \"hi\""), Eval("=\"say \"\"hi\"\"\""));
        Assert.Equal(B(true), Eval("=true"));
        Assert.Equal(B(false), Eval("=False"));
    }

    [Fact]
    public void Whitespace_is_ignored()
    {
        Assert.Equal(7, Num("= 1 +  2 * 3 "));
        Assert.Equal(6, Num("=SUM( 1 , 2 , 3 )"));
    }

    [Theory]
    [InlineData("=1+")] [InlineData("=(1")] [InlineData("=1)")] [InlineData("=\"abc")] [InlineData("=SUM(1,")] [InlineData("=1 2")] [InlineData("=@")] [InlineData("=A1:")]
    public void Syntax_errors_evaluate_to_name_error(string formula) =>
        Assert.Equal(E(SheetError.Name), Eval(formula));

    [Fact]
    public void Parses_references_with_sheets_dollars_and_quotes()
    {
        var node = (RefNode)FormulaParser.Parse("='Q1 ''x'' sales'!$B$3:D8");
        Assert.Equal("Q1 'x' sales", node.Ref.Sheet);
        Assert.True(node.Ref.IsRange);
        Assert.True(node.Ref.AbsRow1 && node.Ref.AbsCol1);
        Assert.False(node.Ref.AbsRow2 || node.Ref.AbsCol2);
        Assert.Equal((2, 1, 7, 3), (node.Ref.Row1, node.Ref.Col1, node.Ref.Row2, node.Ref.Col2));
        var plain = (RefNode)FormulaParser.Parse("=Q1!B5");
        Assert.Equal("Q1", plain.Ref.Sheet);
        Assert.Equal("'Q1 ''x'' sales'!$B$3:D8", node.Ref.ToText());
    }

    [Fact]
    public void Function_names_are_case_insensitive_and_nest()
    {
        Assert.Equal(N(6), Eval("=sum(1,Sum(2,3))"));
        Assert.Equal(N(10), Eval("=IF(AND(1<2,2<3),SUM(1,2,3,4),0)"));
    }

    [Fact]
    public void Error_literals_parse_and_propagate()
    {
        Assert.Equal(E(SheetError.Ref), Eval("=#REF!+1"));
        Assert.Equal(E(SheetError.NA), Eval("=#N/A"));
        Assert.Equal(N(0), Eval("=IFERROR(#DIV/0!,0)"));
    }

    [Fact]
    public void Absurd_nesting_is_rejected_not_a_stack_overflow()
    {
        var f = "=" + new string('(', 1000) + "1" + new string(')', 1000);
        Assert.Equal(E(SheetError.Name), Eval(f));
    }
}

public class EvaluationTests
{
    [Fact]
    public void Coercion_follows_excel()
    {
        Assert.Equal(N(4), Eval("=A1+1", ("A1", "3")));          // number stored as text input is still a number
        Assert.Equal(N(4), Eval("=\"3\"+1"));                    // text "3" + 1
        Assert.Equal(E(SheetError.Value), Eval("=\"abc\"+1"));
        Assert.Equal(N(2), Eval("=TRUE+1"));
        Assert.Equal(N(1), Eval("=A1+1"));                       // blank is 0
        Assert.Equal(T("x"), Eval("=A1&\"x\""));                 // blank is ""
        Assert.Equal(T("1.5x"), Eval("=1.5&\"x\""));
        Assert.Equal(T("TRUEx"), Eval("=TRUE&\"x\""));
        Assert.Equal(N(0), Eval("=A1"));                         // a reference to a blank shows 0
    }

    [Fact]
    public void Division_by_zero_and_numeric_errors()
    {
        Assert.Equal(E(SheetError.DivZero), Eval("=1/0"));
        Assert.Equal(E(SheetError.DivZero), Eval("=1/A1"));
        Assert.Equal(E(SheetError.Num), Eval("=0^0"));
        Assert.Equal(E(SheetError.Num), Eval("=(-8)^0.5"));
        Assert.Equal(E(SheetError.Num), Eval("=10^400"));
    }

    [Fact]
    public void Errors_propagate_through_operators_and_functions()
    {
        Assert.Equal(E(SheetError.DivZero), Eval("=A1+1", ("A1", "=1/0")));
        Assert.Equal(E(SheetError.DivZero), Eval("=SUM(A1:A3)", ("A1", "1"), ("A2", "=1/0"), ("A3", "5")));
        Assert.Equal(E(SheetError.DivZero), Eval("=A1&\"x\"", ("A1", "=1/0")));
        Assert.Equal(E(SheetError.DivZero), Eval("=A1=1", ("A1", "=1/0")));
        Assert.Equal(E(SheetError.Name), Eval("=NOSUCH(1)"));
        Assert.Equal(E(SheetError.Name), Eval("=foo+1"));
        Assert.Equal(E(SheetError.NA), Eval("=-#N/A"));
    }

    [Fact]
    public void Literal_cells_parse_numbers_booleans_and_text()
    {
        Assert.Equal(N(1.5), WorkbookCalculator.ParseLiteral("1.5"));
        Assert.Equal(N(-3), WorkbookCalculator.ParseLiteral(" -3 "));
        Assert.Equal(N(1000), WorkbookCalculator.ParseLiteral("1e3"));
        Assert.Equal(T("1,5"), WorkbookCalculator.ParseLiteral("1,5"));
        Assert.Equal(T("NaN"), WorkbookCalculator.ParseLiteral("NaN"));
        Assert.Equal(T("Infinity"), WorkbookCalculator.ParseLiteral("Infinity"));
        Assert.Equal(T("-Infinity"), WorkbookCalculator.ParseLiteral("-Infinity"));
        Assert.Equal(B(true), WorkbookCalculator.ParseLiteral("true"));
        Assert.Equal(T("hello"), WorkbookCalculator.ParseLiteral("hello"));
        Assert.Equal(T("="), WorkbookCalculator.ParseLiteral("="));
        Assert.True(WorkbookCalculator.ParseLiteral("").IsBlank);
        Assert.True(WorkbookCalculator.ParseLiteral(null).IsBlank);
    }

    [Fact]
    public void Cross_sheet_references()
    {
        var a = Ws("Budget", ("B4", "10"), ("B5", "32"));
        var b = Ws("Summary", ("A1", "=Budget!B4+Budget!B5"), ("A2", "=SUM(budget!B4:B5)"), ("A3", "='Budget'!B4"), ("A4", "=Missing!A1"), ("A5", "=Budget!B4:B5"));
        var c = Calc(a, b);
        Assert.Equal(N(42), c.GetValue(1, "A1"));
        Assert.Equal(N(42), c.GetValue(1, "A2"));
        Assert.Equal(N(10), c.GetValue(1, "A3"));
        Assert.Equal(E(SheetError.Ref), c.GetValue(1, "A4"));
        Assert.Equal(E(SheetError.Value), c.GetValue(1, "A5")); // a range where one value is expected
    }

    [Fact]
    public void Quoted_sheet_names_with_spaces_and_apostrophes()
    {
        var a = Ws("Q1 sales", ("B5", "7"));
        var o = Ws("It's", ("A1", "3"));
        var s = Ws("S", ("A1", "='Q1 sales'!B5*2"), ("A2", "='It''s'!A1+1"));
        var c = Calc(a, o, s);
        Assert.Equal(N(14), c.GetValue(2, "A1"));
        Assert.Equal(N(4), c.GetValue(2, "A2"));
    }

    [Fact]
    public void Cycles_become_circ_for_every_cell_in_the_cycle()
    {
        var c = Calc(Ws(("A1", "=B1+1"), ("B1", "=C1+1"), ("C1", "=A1+1"), ("D1", "=A1+1"), ("E1", "=5"), ("A2", "=A2"), ("A3", "=SUM(A3:A5)")));
        foreach (var addr in new[] { "A1", "B1", "C1", "A2", "A3" })
            Assert.Equal(E(SheetError.Circ), c.GetValue(0, addr));
        Assert.Equal(E(SheetError.Circ), c.GetValue(0, "D1")); // reads a circular cell
        Assert.Equal(N(5), c.GetValue(0, "E1"));
    }

    [Fact]
    public void Cycle_across_sheets_is_detected_and_breaking_it_heals_it()
    {
        var a = Ws("A", ("A1", "=B!A1+1"));
        var b = Ws("B", ("A1", "=A!A1+1"));
        var c = Calc(a, b);
        Assert.Equal(E(SheetError.Circ), c.GetValue(0, "A1"));
        Assert.Equal(E(SheetError.Circ), c.GetValue(1, "A1"));
        b.Cells["A1"].Value = "5";
        c.CellChanged(1, "A1");
        Assert.Equal(N(5), c.GetValue(1, "A1"));
        Assert.Equal(N(6), c.GetValue(0, "A1"));
    }

    [Fact]
    public void Editing_into_a_cycle_and_out_again_updates_dependents()
    {
        var s = Ws(("A1", "1"), ("B1", "=A1+1"), ("C1", "=B1*2"));
        var c = Calc(s);
        Assert.Equal(N(4), c.GetValue(0, "C1"));
        s.Cells["A1"].Value = "=C1";
        c.CellChanged(0, "A1");
        Assert.Equal(E(SheetError.Circ), c.GetValue(0, "C1"));
        s.Cells["A1"].Value = "10";
        c.CellChanged(0, "A1");
        Assert.Equal(N(22), c.GetValue(0, "C1"));
    }

    [Fact]
    public void Incremental_recalculation_matches_a_full_recalculation()
    {
        var s = Ws(("A1", "1"), ("A2", "=A1+1"), ("A3", "=A2+1"), ("B1", "=SUM(A1:A3)"), ("B2", "=B1*2"), ("C1", "=IF(B2>20,\"big\",\"small\")"));
        var c = Calc(s);
        Assert.Equal(T("small"), c.GetValue(0, "C1"));
        s.Cells["A1"].Value = "10";
        c.CellChanged(0, "A1");
        var changed = c.RecalculateDirty();
        Assert.Equal(T("big"), c.GetValue(0, "C1"));
        Assert.Equal(N(33), c.GetValue(0, "B1"));
        Assert.Contains((0, 1, 1), changed); // B2
        // add a new cell inside a watched range
        s.Cells["A4"] = new SheetCell { Value = "100" };
        c.CellChanged(0, "A4");
        Assert.Equal(N(33), c.GetValue(0, "B1")); // A1:A3 does not include A4
        s.Cells["A3"].Value = "1000";
        c.CellChanged(0, "A3");
        Assert.Equal(N(1021), c.GetValue(0, "B1"));
        s.Cells.Remove("A3");
        c.CellChanged(0, "A3");
        Assert.Equal(N(21), c.GetValue(0, "B1"));
        var fresh = Calc(s);
        foreach (var addr in new[] { "A2", "B1", "B2", "C1" })
            Assert.Equal(fresh.GetValue(0, addr), c.GetValue(0, addr));
    }

    [Fact]
    public void Long_dependency_chains_do_not_overflow_the_stack()
    {
        var s = new Worksheet();
        s.Cells["A1"] = new SheetCell { Value = "1" };
        for (var r = 2; r <= 20000; r++) s.Cells["A" + r] = new SheetCell { Value = $"=A{r - 1}+1" };
        var c = Calc(s);
        Assert.Equal(N(20000), c.GetValue(0, "A20000"));
        s.Cells["A1"].Value = "5";
        c.CellChanged(0, "A1");
        Assert.Equal(N(20004), c.GetValue(0, "A20000"));
    }

    [Fact]
    public void Formula_that_returns_blank_reference_shows_zero_but_empty_string_stays_text()
    {
        Assert.Equal(T(""), Eval("=\"\""));
        Assert.Equal(N(0), Eval("=IF(TRUE,A1)"));
    }
}

public class FunctionTests
{
    private static readonly (string, string?)[] Data =
    {
        ("A1", "10"), ("A2", "20"), ("A3", "30"), ("A4", "abc"), ("A5", null), ("A6", "TRUE"), ("A7", "=A1*2"),
        ("B1", "apple"), ("B2", "Banana"), ("B3", "apple"), ("B4", "cherry"),
        ("C1", "1"), ("C2", "2"), ("C3", "3"), ("C4", "4"),
    };

    private static CellValue F(string f) => Eval(f, Data);

    [Theory]
    [InlineData("=SUM(A1:A7)", 80)]                    // text, bool, blank ignored in ranges: 10+20+30+20
    [InlineData("=SUM(A1,A2,5)", 35)]
    [InlineData("=SUM(\"3\",TRUE)", 4)]                // direct args coerce
    [InlineData("=SUM(C1:C4,A1:A2)", 40)]
    [InlineData("=AVERAGE(C1:C4)", 2.5)]
    [InlineData("=COUNT(A1:A7)", 4)]
    [InlineData("=COUNT(1,\"2\",\"x\",TRUE)", 3)]
    [InlineData("=COUNTA(A1:A7)", 6)]
    [InlineData("=COUNTBLANK(A1:A7)", 1)]
    [InlineData("=MIN(A1:A3)", 10)]
    [InlineData("=MAX(A1:A3)", 30)]
    [InlineData("=MIN(B1:B4)", 0)]                     // no numbers
    [InlineData("=PRODUCT(C1:C4)", 24)]
    [InlineData("=PRODUCT(B1:B4)", 0)]
    [InlineData("=MEDIAN(C1:C4)", 2.5)]
    [InlineData("=MEDIAN(1,3,2)", 2)]
    public void Aggregates(string formula, double expected) => Assert.Equal(N(expected), F(formula));

    [Fact]
    public void Aggregate_errors()
    {
        Assert.Equal(E(SheetError.DivZero), F("=AVERAGE(B1:B4)"));
        Assert.Equal(E(SheetError.Num), F("=MEDIAN(B1:B4)"));
        Assert.Equal(E(SheetError.Value), F("=SUM(\"abc\")"));
        Assert.Equal(E(SheetError.Ref), F("=SUM(Nope!A1:A2)"));
    }

    [Theory]
    [InlineData("=ROUND(2.675,2)", 2.68)]
    [InlineData("=ROUND(-2.5,0)", -3)]
    [InlineData("=ROUND(1234.567,-2)", 1200)]
    [InlineData("=ROUND(0.5,0)", 1)]
    [InlineData("=ROUNDUP(2.1,0)", 3)]
    [InlineData("=ROUNDUP(-2.1,0)", -3)]
    [InlineData("=ROUNDUP(3.14159,3)", 3.142)]
    [InlineData("=ROUNDDOWN(2.9,0)", 2)]
    [InlineData("=ROUNDDOWN(-2.9,0)", -2)]
    [InlineData("=ROUNDDOWN(3.14159,2)", 3.14)]
    [InlineData("=INT(2.9)", 2)]
    [InlineData("=INT(-2.1)", -3)]
    [InlineData("=ABS(-4)", 4)]
    [InlineData("=SQRT(16)", 4)]
    [InlineData("=POWER(2,10)", 1024)]
    [InlineData("=MOD(10,3)", 1)]
    [InlineData("=MOD(-10,3)", 2)]
    [InlineData("=MOD(10,-3)", -2)]
    [InlineData("=PI()", Math.PI)]
    public void Math_functions(string formula, double expected) => Assert.Equal(expected, F(formula).Number, 10);

    [Fact]
    public void Math_errors()
    {
        Assert.Equal(E(SheetError.Num), F("=SQRT(-1)"));
        Assert.Equal(E(SheetError.DivZero), F("=MOD(1,0)"));
        Assert.Equal(E(SheetError.Value), F("=ROUND(\"x\",1)"));
        Assert.Equal(E(SheetError.Value), F("=ROUND(1)"));
        Assert.Equal(E(SheetError.DivZero), F("=POWER(0,-1)"));
    }

    [Fact]
    public void Logic()
    {
        Assert.Equal(T("y"), F("=IF(A1>5,\"y\",\"n\")"));
        Assert.Equal(T("n"), F("=IF(A1>50,\"y\",\"n\")"));
        Assert.Equal(B(false), F("=IF(A1>50,\"y\")"));
        Assert.Equal(N(0), F("=IF(A1>5,,1)"));
        Assert.Equal(N(1), F("=IF(0,5,1)"));
        Assert.Equal(E(SheetError.Value), F("=IF(\"x\",1,2)"));
        Assert.Equal(N(1), F("=IF(TRUE,1,1/0)"));                // the unused branch is not evaluated
        Assert.Equal(N(5), F("=IFERROR(1/0,5)"));
        Assert.Equal(N(2), F("=IFERROR(2,5)"));
        Assert.Equal(E(SheetError.DivZero), F("=IFERROR(1/0,1/0)"));
        Assert.Equal(B(true), F("=AND(1,TRUE,A1>5)"));
        Assert.Equal(B(false), F("=AND(1,0)"));
        Assert.Equal(B(true), F("=OR(0,A1>5)"));
        Assert.Equal(B(false), F("=OR(0,FALSE)"));
        Assert.Equal(B(true), F("=AND(A1:A3)"));                 // numbers in a range count; text/blank ignored
        Assert.Equal(E(SheetError.Value), F("=AND(B1:B2)"));     // no logical values
        Assert.Equal(B(false), F("=NOT(TRUE)"));
        Assert.Equal(B(true), F("=NOT(0)"));
        Assert.Equal(B(true), F("=TRUE()"));
        Assert.Equal(B(false), F("=FALSE()"));
        Assert.Equal(E(SheetError.DivZero), F("=OR(1/0)"));
    }

    [Fact]
    public void Conditional_aggregates()
    {
        Assert.Equal(N(2), F("=COUNTIF(B1:B4,\"apple\")"));
        Assert.Equal(N(2), F("=COUNTIF(B1:B4,\"APPLE\")"));
        Assert.Equal(N(1), F("=COUNTIF(B1:B4,\"b*\")"));
        Assert.Equal(N(1), F("=COUNTIF(B1:B4,\"ch?rry\")"));
        Assert.Equal(N(2), F("=COUNTIF(B1:B4,\"<>apple\")"));
        Assert.Equal(N(2), F("=COUNTIF(C1:C4,\">2\")"));
        Assert.Equal(N(3), F("=COUNTIF(C1:C4,\">=2\")"));
        Assert.Equal(N(1), F("=COUNTIF(C1:C4,\"<2\")"));
        Assert.Equal(N(2), F("=COUNTIF(C1:C4,\"<=2\")"));
        Assert.Equal(N(1), F("=COUNTIF(C1:C4,3)"));
        Assert.Equal(N(1), F("=COUNTIF(C1:C4,\"=3\")"));
        Assert.Equal(N(3), F("=COUNTIF(C1:C4,\"<>3\")"));
        Assert.Equal(N(1), F("=COUNTIF(A1:A7,\"\")"));           // the blank cell
        Assert.Equal(N(50), F("=SUMIF(A1:A3,\">10\")"));
    }

    [Fact]
    public void Sumif_and_averageif_use_the_parallel_range()
    {
        Assert.Equal(N(4), F("=SUMIF(B1:B4,\"apple\",C1:C4)"));           // C1 + C3
        Assert.Equal(N(2), F("=AVERAGEIF(B1:B4,\"apple\",C1:C4)"));
        Assert.Equal(N(3.5), F("=AVERAGEIF(C1:C4,\">2\")"));
        Assert.Equal(E(SheetError.DivZero), F("=AVERAGEIF(C1:C4,\">99\")"));
        Assert.Equal(N(0), F("=SUMIF(C1:C4,\">99\")"));
    }

    [Fact]
    public void Text_functions()
    {
        Assert.Equal(N(5), F("=LEN(\"hello\")"));
        Assert.Equal(N(2), F("=LEN(12)"));
        Assert.Equal(T("HELLO"), F("=UPPER(\"hello\")"));
        Assert.Equal(T("hello"), F("=LOWER(\"HeLLo\")"));
        Assert.Equal(T("a b c"), F("=TRIM(\"  a   b  c \")"));
        Assert.Equal(T("he"), F("=LEFT(\"hello\",2)"));
        Assert.Equal(T("h"), F("=LEFT(\"hello\")"));
        Assert.Equal(T("hello"), F("=LEFT(\"hello\",99)"));
        Assert.Equal(T("lo"), F("=RIGHT(\"hello\",2)"));
        Assert.Equal(T("o"), F("=RIGHT(\"hello\")"));
        Assert.Equal(T("ell"), F("=MID(\"hello\",2,3)"));
        Assert.Equal(T("llo"), F("=MID(\"hello\",3,99)"));
        Assert.Equal(T(""), F("=MID(\"hello\",9,2)"));
        Assert.Equal(E(SheetError.Value), F("=MID(\"hello\",0,2)"));
        Assert.Equal(E(SheetError.Value), F("=LEFT(\"hello\",-1)"));
        Assert.Equal(T("applecherry3"), F("=CONCAT(B1,B4,C3)"));
        Assert.Equal(T("1234"), F("=CONCAT(C1:C4)"));
        Assert.Equal(T("ab"), F("=CONCATENATE(\"a\",\"b\")"));
        Assert.Equal(T("apple, Banana, apple, cherry"), F("=TEXTJOIN(\", \",TRUE,B1:B4)"));
        Assert.Equal(T("10-20-30"), F("=TEXTJOIN(\"-\",TRUE,A1:A3,A5)"));
        Assert.Equal(T("10-20-30--"), F("=TEXTJOIN(\"-\",FALSE,A1:A3,A5,\"\")"));
        Assert.Equal(E(SheetError.DivZero), F("=CONCAT(\"a\",1/0)"));
    }

    [Fact]
    public void Date_functions_use_excel_serials()
    {
        // 2024-03-15 12:00 -> serial 45366.5
        Assert.Equal(N(45366), F("=TODAY()"));
        Assert.Equal(45366.5, F("=NOW()").Number, 10);
        Assert.Equal(N(45367), F("=TODAY()+1"));
    }

    [Fact]
    public void Lookup_functions()
    {
        var table = new (string, string?)[]
        {
            ("A1", "1"), ("B1", "one"), ("C1", "10"),
            ("A2", "3"), ("B2", "three"), ("C2", "30"),
            ("A3", "5"), ("B3", "five"), ("C3", "50"),
            ("E1", "x"), ("F1", "y"), ("G1", "z"), ("E2", "1"), ("F2", "2"), ("G2", "3"),
        };
        CellValue L(string f) => Eval(f, table);
        Assert.Equal(T("three"), L("=VLOOKUP(3,A1:C3,2,FALSE)"));
        Assert.Equal(N(50), L("=VLOOKUP(5,A1:C3,3,FALSE)"));
        Assert.Equal(E(SheetError.NA), L("=VLOOKUP(4,A1:C3,2,FALSE)"));
        Assert.Equal(T("three"), L("=VLOOKUP(4,A1:C3,2)"));        // approximate: largest <= 4
        Assert.Equal(T("three"), L("=VLOOKUP(4,A1:C3,2,TRUE)"));
        Assert.Equal(E(SheetError.NA), L("=VLOOKUP(0,A1:C3,2)"));
        Assert.Equal(E(SheetError.Ref), L("=VLOOKUP(1,A1:C3,4,FALSE)"));
        Assert.Equal(E(SheetError.Value), L("=VLOOKUP(1,A1:C3,0,FALSE)"));
        Assert.Equal(E(SheetError.NA), L("=VLOOKUP(\"1\",A1:C3,3,FALSE)")); // text "1" is not number 1
        Assert.Equal(N(3), L("=HLOOKUP(\"z\",E1:G2,2,FALSE)"));
        Assert.Equal(N(2), L("=HLOOKUP(\"Y\",E1:G2,2,FALSE)"));
        Assert.Equal(T("five"), L("=INDEX(B1:B3,3)"));
        Assert.Equal(T("five"), L("=INDEX(A1:C3,3,2)"));
        Assert.Equal(T("y"), L("=INDEX(E1:G1,2)"));
        Assert.Equal(E(SheetError.Ref), L("=INDEX(A1:C3,4,1)"));
        Assert.Equal(N(2), L("=MATCH(3,A1:A3,0)"));
        Assert.Equal(N(2), L("=MATCH(4,A1:A3,1)"));
        Assert.Equal(N(2), L("=MATCH(4,A1:A3)"));
        Assert.Equal(E(SheetError.NA), L("=MATCH(4,A1:A3,0)"));
        Assert.Equal(N(3), L("=MATCH(\"five\",B1:B3,0)"));
        Assert.Equal(N(2), L("=MATCH(\"t*\",B1:B3,0)"));
        Assert.Equal(N(2), L("=MATCH(INDEX(A1:A3,2),A1:A3,0)"));
        Assert.Equal(E(SheetError.NA), L("=MATCH(1,A1:C3,0)"));  // not a vector
    }

    [Fact]
    public void Functions_can_be_registered_by_later_waves()
    {
        FunctionTable.Register("TESTDOUBLE", (c, a) => c.Num(a[0], out var d, out var err) ? CellValue.Of(d * 2) : err);
        Assert.Equal(N(8), Eval("=testdouble(4)"));
    }
}

public class DisplayTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static WorkbookCalculator Calc1(string value, SheetNumberFormat fmt = SheetNumberFormat.General)
    {
        var s = new Worksheet();
        s.Cells["A1"] = new SheetCell { Value = value, Format = fmt };
        return Calc(s);
    }

    [Theory]
    [InlineData("1.5", "1.5", "1,5")]
    [InlineData("1234567", "1234567", "1234567")]
    [InlineData("0.1", "0.1", "0,1")]
    [InlineData("100", "100", "100")]
    [InlineData("=0.1+0.2", "0.3", "0,3")]
    [InlineData("=1/3", "0.3333333333", "0,3333333333")]
    public void General_format_uses_ten_significant_digits_and_the_culture(string raw, string en, string de)
    {
        var c = Calc1(raw);
        Assert.Equal(en, c.GetDisplayText(0, "A1", En));
        Assert.Equal(de, c.GetDisplayText(0, "A1", De));
    }

    [Fact]
    public void Number_format_is_two_decimals_with_grouping()
    {
        var c = Calc1("1234.5", SheetNumberFormat.Number);
        Assert.Equal("1,234.50", c.GetDisplayText(0, "A1", En));
        Assert.Equal("1.234,50", c.GetDisplayText(0, "A1", De));
    }

    [Fact]
    public void Currency_format_follows_the_culture()
    {
        var c = Calc1("1234.5", SheetNumberFormat.Currency);
        Assert.Equal(1234.5m.ToString("C2", En), c.GetDisplayText(0, "A1", En));
        Assert.Equal(1234.5m.ToString("C2", De), c.GetDisplayText(0, "A1", De));
        Assert.Contains("$", c.GetDisplayText(0, "A1", En));
        Assert.Contains("€", c.GetDisplayText(0, "A1", De));
    }

    [Fact]
    public void Percent_format_multiplies_by_100_with_two_decimals()
    {
        var c = Calc1("0.25", SheetNumberFormat.Percent);
        Assert.Equal(0.25.ToString("P2", En), c.GetDisplayText(0, "A1", En));
        Assert.StartsWith("25.00", c.GetDisplayText(0, "A1", En));
        Assert.StartsWith("25,00", c.GetDisplayText(0, "A1", De));
    }

    [Fact]
    public void Text_booleans_errors_and_blanks()
    {
        var s = Ss.Ws(("A1", "hello"), ("A2", "TRUE"), ("A3", "=1/0"), ("A4", "=A1&\"!\""), ("A5", ""), ("A6", "=B1=0"));
        var c = Calc(s);
        Assert.Equal("hello", c.GetDisplayText(0, "A1", En));
        Assert.Equal("TRUE", c.GetDisplayText(0, "A2", De));
        Assert.Equal("#DIV/0!", c.GetDisplayText(0, "A3", De));
        Assert.Equal("hello!", c.GetDisplayText(0, "A4", En));
        Assert.Equal("", c.GetDisplayText(0, "A5", En));
        Assert.Equal("", c.GetDisplayText(0, "Z9", En));
        Assert.Equal("", c.GetDisplayText(0, "not an address", En));
        Assert.Equal("TRUE", c.GetDisplayText(0, "A6", En));
    }

    [Fact]
    public void Number_formats_do_not_touch_text()
    {
        var c = Calc1("abc", SheetNumberFormat.Currency);
        Assert.Equal("abc", c.GetDisplayText(0, "A1", En));
    }

    [Fact]
    public void Formula_results_use_the_cells_format()
    {
        var s = new Worksheet();
        s.Cells["A1"] = new SheetCell { Value = "2" };
        s.Cells["B1"] = new SheetCell { Value = "=A1/8", Format = SheetNumberFormat.Percent };
        var c = Calc(s);
        Assert.Equal(0.25.ToString("P2", De), c.GetDisplayText(0, "B1", De));
    }
}
