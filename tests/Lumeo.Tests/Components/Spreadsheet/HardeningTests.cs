using Lumeo.SpreadsheetEngine;
using Xunit;
using static Lumeo.Tests.Components.SpreadsheetEngineTests.Ss;

namespace Lumeo.Tests.Components.SpreadsheetEngineTests;

public class HardeningTests
{
    [Fact]
    public void Formulas_longer_than_8192_characters_are_refused()
    {
        var ok = "=" + string.Join("+", Enumerable.Repeat("1", 4096)); // 8192 characters
        Assert.Equal(8192, ok.Length);
        Assert.Equal(N(4096), Eval(ok));
        var tooLong = ok + "+1";
        Assert.Equal(8194, tooLong.Length);
        Assert.False(FormulaParser.TryParse(tooLong, out _));
        Assert.Equal(E(SheetError.Name), Eval(tooLong));
        Assert.False(FormulaParser.TryParse("=" + new string('1', 8192), out _)); // 8193 characters
    }

    [Fact]
    public void A_4000_term_chain_evaluates_without_overflowing_the_stack()
    {
        var f = "=" + string.Join("+", Enumerable.Repeat("1", 4000));
        Assert.Equal(N(4000), Eval(f));
        var concat = "=" + string.Join("&", Enumerable.Repeat("\"a\"", 2000));
        Assert.Equal(2000, Eval(concat).Text.Length);
        var refs = "=" + string.Join("+", Enumerable.Repeat("A1", 2000));
        Assert.Equal(N(4000), Eval(refs, ("A1", "2")));
        // dependency tracking walks the same chain
        var s = Ws(("A1", "2"), ("B1", refs));
        var c = Calc(s);
        Assert.Equal(N(4000), c.GetValue(0, "B1"));
        s.Cells["A1"].Value = "3";
        c.CellChanged(0, "A1");
        Assert.Equal(N(6000), c.GetValue(0, "B1"));
    }

    [Fact]
    public void Runs_of_percent_signs_and_unary_signs_are_bounded()
    {
        Assert.Equal(E(SheetError.Name), Eval("=1" + new string('%', 5000)));
        Assert.Equal(E(SheetError.Name), Eval("=" + new string('-', 5000) + "1"));
    }

    [Fact]
    public void Doubling_a_string_through_references_hits_the_text_cap()
    {
        var s = Ws(("A1", new string('x', 1000)));
        for (var r = 2; r <= 40; r++) s.Cells["A" + r] = new SheetCell { Value = $"=A{r - 1}&A{r - 1}" };
        var c = Calc(s);
        Assert.Equal(1000 * 32, c.GetValue(0, "A6").Text.Length);   // 32000 fits
        Assert.Equal(E(SheetError.Value), c.GetValue(0, "A7"));      // 64000 would not
        Assert.Equal(E(SheetError.Value), c.GetValue(0, "A40"));     // and the error carries on, nothing explodes
    }

    [Fact]
    public void Concat_and_textjoin_are_capped_too()
    {
        var big = new string('y', 20000);
        var cells = new (string, string?)[] { ("A1", big), ("A2", big), ("A3", "z") };
        Assert.Equal(E(SheetError.Value), Eval("=CONCAT(A1,A2)", cells));
        Assert.Equal(E(SheetError.Value), Eval("=CONCATENATE(A1,A2)", cells));
        Assert.Equal(E(SheetError.Value), Eval("=CONCAT(A1:A2)", cells));
        Assert.Equal(E(SheetError.Value), Eval("=TEXTJOIN(\",\",TRUE,A1:A2)", cells));
        Assert.Equal(E(SheetError.Value), Eval("=TEXTJOIN(\"" + new string('-', 5000) + "\",TRUE,A1,A3,A3,A3,A3,A3,A3)", cells));
        Assert.Equal(20001, Eval("=CONCAT(A1,A3)", cells).Text.Length);
        Assert.Equal(20001, Eval("=A1&A3", cells).Text.Length);
        Assert.Equal(E(SheetError.Value), Eval("=A1&A2", cells));
    }

    [Fact]
    public void Wildcard_matching_is_linear()
    {
        var text = new string('a', 5000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(Criterion.WildcardMatch("*a*a*a*a*a*a*a*a*b", text));
        Assert.True(Criterion.WildcardMatch("*a*a*a*a*a*a*a*a*", text));
        Assert.False(Criterion.WildcardMatch("*a*a*a*a*a*a*a*a*b", text + "c"));
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 100, $"took {sw.ElapsedMilliseconds} ms");

        var cells = new (string, string?)[] { ("A1", text), ("A2", text + "b") };
        sw.Restart();
        Assert.Equal(N(1), Eval("=COUNTIF(A1:A2,\"*a*a*a*a*a*a*a*a*b\")", cells));
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 100, $"took {sw.ElapsedMilliseconds} ms");
    }

    [Theory]
    [InlineData("a*", "abc", true)]
    [InlineData("*c", "abc", true)]
    [InlineData("a*c", "abc", true)]
    [InlineData("a*c", "ab", false)]
    [InlineData("a?c", "abc", true)]
    [InlineData("a?c", "ac", false)]
    [InlineData("a~*c", "a*c", true)]
    [InlineData("a~*c", "abc", false)]
    [InlineData("a~?c", "a?c", true)]
    [InlineData("a~?c", "abc", false)]
    [InlineData("a~~c", "a~c", true)]
    [InlineData("**", "", true)]
    [InlineData("*", "anything", true)]
    [InlineData("?", "", false)]
    [InlineData("*b*", "aaBaa", true)]
    [InlineData("A*Z", "abcz", true)]
    [InlineData("*ab", "aab", true)]
    [InlineData("*ab", "abab", true)]
    [InlineData("a*b*c", "axxbyyc", true)]
    [InlineData("a*b*c", "axxbyy", false)]
    public void Wildcards(string pattern, string text, bool expected) =>
        Assert.Equal(expected, Criterion.WildcardMatch(pattern, text));
}
