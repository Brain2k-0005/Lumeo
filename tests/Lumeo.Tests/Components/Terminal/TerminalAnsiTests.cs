using Xunit;

namespace Lumeo.Tests.Components.TerminalTests;

public class TerminalAnsiTests
{
    private const string E = "\u001b";

    private static IReadOnlyList<TerminalAnsi.AnsiSegment> P(string s) => TerminalAnsi.Parse(s);

    [Fact]
    public void Plain_Text_Is_One_Plain_Segment()
    {
        var r = P("hello world");
        var seg = Assert.Single(r);
        Assert.Equal("hello world", seg.Text);
        Assert.True(seg.Style.IsPlain);
    }

    [Fact]
    public void Empty_And_Null_Yield_Nothing()
    {
        Assert.Empty(P(""));
        Assert.Empty(TerminalAnsi.Parse(null));
        Assert.Equal("", TerminalAnsi.Strip(null));
    }

    [Theory]
    [InlineData(30, 0)] [InlineData(31, 1)] [InlineData(37, 7)]
    [InlineData(90, 8)] [InlineData(91, 9)] [InlineData(97, 15)]
    public void Foreground_Palette_Codes(int code, int slot)
    {
        var r = P($"{E}[{code}mx{E}[0m");
        var seg = Assert.Single(r);
        Assert.Equal("x", seg.Text);
        Assert.True(seg.Style.Fg.IsPalette);
        Assert.Equal(slot, seg.Style.Fg.Palette);
    }

    [Theory]
    [InlineData(40, 0)] [InlineData(44, 4)] [InlineData(47, 7)]
    [InlineData(100, 8)] [InlineData(104, 12)] [InlineData(107, 15)]
    public void Background_Palette_Codes(int code, int slot)
    {
        var seg = Assert.Single(P($"{E}[{code}mx"));
        Assert.True(seg.Style.Bg.IsPalette);
        Assert.Equal(slot, seg.Style.Bg.Palette);
    }

    [Fact]
    public void Attributes_Bold_Dim_Italic_Underline()
    {
        var seg = Assert.Single(P($"{E}[1;2;3;4mx"));
        Assert.True(seg.Style.Bold);
        Assert.True(seg.Style.Dim);
        Assert.True(seg.Style.Italic);
        Assert.True(seg.Style.Underline);
    }

    [Fact]
    public void Resets_Clear_Their_Attribute_Only()
    {
        var r = P($"{E}[1;3;4;31;42mA{E}[22mB{E}[23mC{E}[24mD{E}[39mE{E}[49mF");
        Assert.Equal(new[] { "A", "B", "C", "D", "E", "F" }, r.Select(s => s.Text).Where(t => t.Length > 0));
        Assert.True(r[0].Style.Bold);
        Assert.False(r[1].Style.Bold);          // 22
        Assert.True(r[1].Style.Italic);
        Assert.False(r[2].Style.Italic);        // 23
        Assert.True(r[2].Style.Underline);
        Assert.False(r[3].Style.Underline);     // 24
        Assert.True(r[3].Style.Fg.IsPalette);
        Assert.True(r[4].Style.Fg.IsDefault);   // 39
        Assert.True(r[4].Style.Bg.IsPalette);
        Assert.True(r[5].Style.Bg.IsDefault);   // 49
        Assert.True(r[5].Style.IsPlain);
    }

    [Fact]
    public void Reset_0_And_Empty_Param_Clear_Everything()
    {
        var a = P($"{E}[1;31mA{E}[0mB");
        Assert.True(a[1].Style.IsPlain);
        var b = P($"{E}[1;31mA{E}[mB");
        Assert.True(b[1].Style.IsPlain);
    }

    [Fact]
    public void Style_Persists_Until_Reset_Across_Text()
    {
        var r = P($"{E}[32mgreen {E}[1mbold green{E}[0m plain");
        Assert.Equal(3, r.Count);
        Assert.Equal(2, r[0].Style.Fg.Palette);
        Assert.Equal(2, r[1].Style.Fg.Palette);
        Assert.True(r[1].Style.Bold);
        Assert.True(r[2].Style.IsPlain);
    }

    [Fact]
    public void Palette_256_Low_Indices_Map_To_Theme_Slots()
    {
        var seg = Assert.Single(P($"{E}[38;5;9mx"));
        Assert.True(seg.Style.Fg.IsPalette);
        Assert.Equal(9, seg.Style.Fg.Palette);
    }

    [Fact]
    public void Palette_256_Cube_And_Grey_Become_Rgb()
    {
        var cube = Assert.Single(P($"{E}[38;5;196mx")).Style.Fg;   // 196 = 5,0,0
        Assert.True(cube.IsRgb);
        Assert.Equal("rgb(255,0,0)", cube.CssRgb);
        var grey = Assert.Single(P($"{E}[48;5;232mx")).Style.Bg;
        Assert.Equal("rgb(8,8,8)", grey.CssRgb);
    }

    [Fact]
    public void TrueColour_Fg_And_Bg()
    {
        var seg = Assert.Single(P($"{E}[38;2;12;34;56;48;2;200;100;0mx"));
        Assert.Equal("rgb(12,34,56)", seg.Style.Fg.CssRgb);
        Assert.Equal("rgb(200,100,0)", seg.Style.Bg.CssRgb);
    }

    [Theory]
    [InlineData("38;5;256")]
    [InlineData("38;5;-1")]
    [InlineData("38;2;256;0;0")]
    [InlineData("38;2;1;2")]
    [InlineData("38;5")]
    [InlineData("38;9;1")]
    [InlineData("38;2;99999999999;0;0")]
    public void Invalid_Extended_Colours_Never_Apply_A_Colour(string args)
    {
        var seg = Assert.Single(P($"{E}[{args}mx"));
        Assert.True(seg.Style.Fg.IsDefault, args);
    }

    [Fact]
    public void Colon_Separated_Parameters_Are_Understood()
    {
        var seg = Assert.Single(P($"{E}[38:2:10:20:30mx"));
        Assert.Equal("rgb(10,20,30)", seg.Style.Fg.CssRgb);
    }

    [Fact]
    public void Unsupported_Sgr_Codes_Are_Ignored_But_Text_Kept()
    {
        var seg = Assert.Single(P($"{E}[5;7;8;53mkept"));
        Assert.Equal("kept", seg.Text);
        Assert.True(seg.Style.IsPlain);
    }

    [Theory]
    [InlineData("A\u001b[2Jb", "Ab")]              // erase display
    [InlineData("A\u001b[10;20Hb", "Ab")]          // cursor position
    [InlineData("A\u001b[3Ab", "Ab")]              // cursor up
    [InlineData("A\u001b[?25lb", "Ab")]            // hide cursor (private parameter)
    [InlineData("A\u001b[Kb", "Ab")]               // erase line
    [InlineData("A\u001b]0;evil title\u0007b", "Ab")]          // OSC window title, BEL terminated
    [InlineData("A\u001b]0;evil title\u001b\\b", "Ab")]        // OSC, ST terminated
    [InlineData("A\u001bPdcs payload\u001b\\b", "Ab")]         // DCS
    [InlineData("A\u001b_apc payload\u001b\\b", "Ab")]         // APC
    [InlineData("A\u001b=b", "Ab")]                            // keypad mode
    [InlineData("A\u001b(0b", "Ab")]                           // charset select
    [InlineData("A\u001bcb", "Ab")]                            // full reset
    public void Non_Sgr_Escapes_Are_Stripped(string input, string expected)
    {
        Assert.Equal(expected, TerminalAnsi.Strip(input));
        Assert.Equal(expected, string.Concat(P(input).Select(s => s.Text)));
    }

    [Fact]
    public void Osc8_Hyperlink_Keeps_Only_The_Visible_Text()
    {
        var s = $"see {E}]8;;https://example.invalid/x{E}\\the docs{E}]8;;{E}\\ now";
        Assert.Equal("see the docs now", TerminalAnsi.Strip(s));
        Assert.DoesNotContain("example.invalid", string.Concat(P(s).Select(x => x.Text)));
        var bel = $"{E}]8;;https://example.invalid/x\u0007link{E}]8;;\u0007";
        Assert.Equal("link", TerminalAnsi.Strip(bel));
    }

    [Fact]
    public void Truncated_Sequences_At_The_End_Are_Dropped()
    {
        Assert.Equal("abc", TerminalAnsi.Strip($"abc{E}"));
        Assert.Equal("abc", TerminalAnsi.Strip($"abc{E}["));
        Assert.Equal("abc", TerminalAnsi.Strip($"abc{E}[31"));
        Assert.Equal("abc", TerminalAnsi.Strip($"abc{E}]0;unterminated title"));
    }

    [Fact]
    public void Unterminated_Osc_Does_Not_Swallow_The_Next_Line()
    {
        Assert.Equal("a\nnext", TerminalAnsi.Strip($"a{E}]0;oops\nnext"));
    }

    [Fact]
    public void Escape_Followed_By_Control_Char_Drops_Only_The_Escape()
    {
        Assert.Equal("a\nb", TerminalAnsi.Strip($"a{E}\nb"));
        Assert.Equal("x", TerminalAnsi.Strip($"{E}{E}[31mx"));
    }

    [Fact]
    public void Control_Characters_Other_Than_Newline_And_Tab_Are_Removed()
    {
        Assert.Equal("a\tb\nc", TerminalAnsi.Strip("a\tb\n\u0007c\u0000\u0008\u007f"));
        Assert.Equal("ab", TerminalAnsi.Strip("a\u009bb"));   // C1 CSI introducer is not honoured
    }

    [Fact]
    public void Carriage_Return_Overwrites_The_Current_Line()
    {
        Assert.Equal("100%", TerminalAnsi.Strip("10%\r50%\r100%"));
        Assert.Equal("first\nB", TerminalAnsi.Strip("first\nA\rB"));
        Assert.Equal("a\nb", TerminalAnsi.Strip("a\r\nb"));
    }

    [Fact]
    public void Markup_Is_Left_Alone_As_Text()
    {
        // The decoder never interprets HTML; the component renders text nodes.
        var seg = Assert.Single(P("<script>alert(1)</script>"));
        Assert.Equal("<script>alert(1)</script>", seg.Text);
    }

    [Fact]
    public void Strip_Of_Plain_Text_Returns_Same_Instance()
    {
        var s = "no escapes here";
        Assert.Same(s, TerminalAnsi.Strip(s));
    }

    [Fact]
    public void Huge_Digit_Runs_Do_Not_Throw()
    {
        var s = $"{E}[{new string('9', 5000)}mx";
        Assert.Equal("x", TerminalAnsi.Strip(s));
    }
}
