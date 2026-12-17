using System.Globalization;
using Lumeo.Tests.Helpers;
using Xunit;

namespace Lumeo.Tests.Components.SpreadsheetUi;

/// <summary>The pure helpers behind the component: sizes, colours, typed input, tab-separated text.</summary>
public class SpreadsheetAxisTests
{
    [Fact]
    public void Offsets_And_Totals_Without_Overrides()
    {
        var a = new SpreadsheetAxis(1000, 24);
        Assert.Equal(24_000, a.Total);
        Assert.Equal(0, a.Offset(0));
        Assert.Equal(240, a.Offset(10));
        Assert.Equal(24, a.Size(5));
    }

    [Fact]
    public void Overrides_Shift_Everything_After_Them()
    {
        var a = new SpreadsheetAxis(100, 24, new Dictionary<int, int> { [2] = 50, [5] = 10 });
        Assert.Equal(50, a.Size(2));
        Assert.Equal(10, a.Size(5));
        Assert.Equal(48, a.Offset(2));
        Assert.Equal(48 + 50, a.Offset(3));
        Assert.Equal(100 * 24 + 26 - 14, a.Total);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(23, 0)]
    [InlineData(24, 1)]
    [InlineData(47, 1)]
    [InlineData(48, 2)]
    [InlineData(97, 2)]     // inside the 50px row
    [InlineData(98, 3)]
    public void IndexAt_Finds_The_Item_At_A_Pixel(int px, int expected)
    {
        var a = new SpreadsheetAxis(100, 24, new Dictionary<int, int> { [2] = 50 });
        Assert.Equal(expected, a.IndexAt(px));
    }

    [Fact]
    public void IndexAt_Clamps_To_The_Ends()
    {
        var a = new SpreadsheetAxis(10, 24);
        Assert.Equal(0, a.IndexAt(-5));
        Assert.Equal(9, a.IndexAt(100_000));
    }

    [Fact]
    public void IndexAt_Is_The_Inverse_Of_Offset()
    {
        var a = new SpreadsheetAxis(500, 24, new Dictionary<int, int> { [3] = 60, [40] = 16, [41] = 200, [499] = 33 });
        for (var i = 0; i < 500; i += 7)
        {
            Assert.Equal(i, a.IndexAt(a.Offset(i)));
            Assert.Equal(i, a.IndexAt(a.Offset(i) + a.Size(i) - 1));
        }
    }

    [Fact]
    public void Overrides_Outside_The_Axis_Or_Equal_To_The_Default_Are_Ignored()
    {
        var a = new SpreadsheetAxis(10, 24, new Dictionary<int, int> { [-1] = 50, [10] = 50, [3] = 24, [4] = 0 });
        Assert.Equal(240, a.Total);
    }
}

public class SpreadsheetStylesTests
{
    [Theory]
    [InlineData("#FEF3C7", true)]
    [InlineData("#fff", true)]
    [InlineData("#12345", false)]
    [InlineData("red", false)]
    [InlineData("#FEF3C7;position:fixed", false)]
    [InlineData("url(javascript:alert(1))", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Hex_Validation(string? value, bool ok) => Assert.Equal(ok, SpreadsheetStyles.IsHex(value));

    [Theory]
    [InlineData("#000000", "#ffffff")]
    [InlineData("#1e3a8a", "#ffffff")]   // dark blue
    [InlineData("#ffffff", "#000000")]
    [InlineData("#FEF3C7", "#000000")]   // light amber
    [InlineData("#fde047", "#000000")]   // yellow
    [InlineData("#7f1d1d", "#ffffff")]   // dark red
    public void Text_On_A_Fill_Is_Black_Or_White_By_Contrast(string fill, string expected) =>
        Assert.Equal(expected, SpreadsheetStyles.ContrastText(fill));

    [Fact]
    public void The_Chosen_Text_Always_Meets_Aa_For_Large_Text_At_Least()
    {
        // every colour on a coarse grid: the better of black and white never drops below 4.5:1 for normal text
        // except in the mid-grey band, where the best available is still at least 4.58:1
        for (var r = 0; r <= 255; r += 51)
            for (var g = 0; g <= 255; g += 51)
                for (var b = 0; b <= 255; b += 51)
                {
                    var fill = $"#{r:x2}{g:x2}{b:x2}";
                    var text = SpreadsheetStyles.ContrastText(fill);
                    Assert.True(SpreadsheetStyles.Contrast(fill, text) >= 4.5, $"{fill} with {text}");
                }
    }

    [Fact]
    public void Cell_Style_Ignores_Invalid_Colours_And_Fonts()
    {
        var cell = new SheetCell { Color = "red;position:fixed", Background = "url(x)", FontFamily = "Arial; color:red", FontSize = 9999 };
        Assert.Equal("", SpreadsheetStyles.CellStyle(cell, false, false));
    }

    [Fact]
    public void Cell_Style_Applies_Formatting()
    {
        var cell = new SheetCell { Bold = true, Italic = true, Underline = true, FontFamily = "Times New Roman", FontSize = 14, Background = "#1e3a8a", Alignment = SheetCellAlignment.Center };
        var style = SpreadsheetStyles.CellStyle(cell, false, false);
        Assert.Contains("background-color:#1e3a8a", style);
        Assert.Contains("color:#ffffff", style);                 // no own colour: contrast text
        Assert.Contains("font-family:'Times New Roman'", style);
        Assert.Contains("font-size:14pt", style);
        Assert.Contains("font-weight:700", style);
        Assert.Contains("font-style:italic", style);
        Assert.Contains("text-decoration:underline", style);
        Assert.Contains("text-align:center", style);
    }

    [Fact]
    public void An_Own_Text_Colour_Wins_Over_The_Contrast_Text()
    {
        var style = SpreadsheetStyles.CellStyle(new SheetCell { Background = "#000000", Color = "#ff0000" }, false, false);
        Assert.Contains("color:#ff0000", style);
        Assert.DoesNotContain("color:#ffffff", style);
    }

    [Fact]
    public void General_Alignment_Puts_Numbers_At_The_End_And_Leaves_Text_At_The_Start()
    {
        Assert.Contains("text-align:end", SpreadsheetStyles.CellStyle(new SheetCell(), isNumber: true, isCentered: false));
        Assert.Equal("", SpreadsheetStyles.CellStyle(new SheetCell(), isNumber: false, isCentered: false));
        Assert.Contains("text-align:center", SpreadsheetStyles.CellStyle(new SheetCell(), isNumber: false, isCentered: true));
        Assert.Contains("text-align:left", SpreadsheetStyles.CellStyle(new SheetCell { Alignment = SheetCellAlignment.Left }, isNumber: true, isCentered: false));
    }
}

public class SpreadsheetInputTests
{
    private static string? Stored(string typed, string culture, out bool percent) =>
        SpreadsheetInput.ToStored(typed, CultureInfo.GetCultureInfo(culture), out percent);

    [Theory]
    [InlineData("1.5", "en-US", "1.5")]
    [InlineData("1,5", "de-DE", "1.5")]
    [InlineData("1.234,5", "de-DE", "1234.5")]
    [InlineData("1,234.5", "en-US", "1234.5")]
    [InlineData("-12", "en-US", "-12")]
    [InlineData("007", "en-US", "7")]
    [InlineData("1e3", "en-US", "1000")]
    public void Numbers_Are_Read_In_The_Culture_And_Stored_Invariant(string typed, string culture, string expected)
    {
        Assert.Equal(expected, Stored(typed, culture, out var percent));
        Assert.False(percent);
    }

    [Theory]
    [InlineData("12,34,5", "en-US")]
    [InlineData("hello", "en-US")]
    [InlineData("12abc", "en-US")]
    [InlineData("Infinity", "en-US")]
    [InlineData("NaN", "en-US")]
    [InlineData("1/2", "en-US")]
    public void Anything_That_Is_Not_A_Number_Stays_Text(string typed, string culture) =>
        Assert.Equal(typed, Stored(typed, culture, out _));

    [Theory]
    [InlineData("1.5", "de-DE")]       // would read as 15 without the group check, and as 1.5 once stored: neither is what Excel does (a date)
    [InlineData("3.14", "de-DE")]
    [InlineData("1.5", "fr-FR")]
    [InlineData("1,5", "en-US")]       // not a number in English either, and the engine would not read it as one: plain text
    public void Text_That_The_Engine_Would_Read_As_An_Invariant_Number_Is_Marked_As_Text(string typed, string culture)
    {
        var stored = Stored(typed, culture, out _);
        if (typed == "1,5") Assert.Equal(typed, stored);
        else Assert.Equal("'" + typed, stored);
    }

    [Fact]
    public void A_Formula_Is_Stored_As_Typed()
    {
        Assert.Equal("=SUM(A1:A3)*1,5", Stored("=SUM(A1:A3)*1,5", "de-DE", out _));
    }

    [Fact]
    public void A_Percent_Is_Stored_As_A_Fraction_And_Asks_For_The_Percent_Format()
    {
        Assert.Equal("0.25", Stored("25%", "en-US", out var percent));
        Assert.True(percent);
        Assert.Equal("0.125", Stored("12,5%", "de-DE", out percent));
        Assert.True(percent);
    }

    [Fact]
    public void Empty_Input_Clears_The_Cell()
    {
        Assert.Null(SpreadsheetInput.ToStored("", CultureInfo.InvariantCulture, out _));
        Assert.Null(SpreadsheetInput.ToStored(null, CultureInfo.InvariantCulture, out _));
    }
}

public class SpreadsheetTsvTests
{
    [Fact]
    public void Build_Joins_With_Tabs_And_Newlines_And_Quotes_What_Needs_It()
    {
        var tsv = SpreadsheetTsv.Build(new List<IReadOnlyList<string>> { new[] { "a", "b\tc" }, new[] { "say \"hi\"", "d\ne" } });
        Assert.Equal("a\t\"b\tc\"\n\"say \"\"hi\"\"\"\t\"d\ne\"", tsv);
    }

    [Fact]
    public void Parse_Reads_What_Build_Wrote()
    {
        var rows = new List<IReadOnlyList<string>> { new[] { "a", "b\tc", "" }, new[] { "say \"hi\"", "d\ne", "x" } };
        var parsed = SpreadsheetTsv.Parse(SpreadsheetTsv.Build(rows));
        Assert.Equal(2, parsed.Count);
        Assert.Equal(new[] { "a", "b\tc", "" }, parsed[0]);
        Assert.Equal(new[] { "say \"hi\"", "d\ne", "x" }, parsed[1]);
    }

    [Theory]
    [InlineData("a\tb\r\nc\td\r\n")]
    [InlineData("a\tb\nc\td\n")]
    [InlineData("a\tb\rc\td")]
    public void Parse_Accepts_Any_Line_Break_And_A_Trailing_One(string text)
    {
        var rows = SpreadsheetTsv.Parse(text);
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "a", "b" }, rows[0]);
        Assert.Equal(new[] { "c", "d" }, rows[1]);
    }

    [Fact]
    public void Parse_Keeps_Empty_Cells_In_The_Middle_And_At_The_End()
    {
        var rows = SpreadsheetTsv.Parse("a\t\tc\t");
        Assert.Single(rows);
        Assert.Equal(new[] { "a", "", "c", "" }, rows[0]);
    }

    [Fact]
    public void A_Stray_Quote_Is_Kept_As_Text()
    {
        var rows = SpreadsheetTsv.Parse("5\" nail\tb");
        Assert.Equal(new[] { "5\" nail", "b" }, rows[0]);
    }

    [Fact]
    public void Single_Value_Without_Tabs_Is_One_Cell() => Assert.Equal(new[] { "hello" }, SpreadsheetTsv.Parse("hello")[0]);
}
