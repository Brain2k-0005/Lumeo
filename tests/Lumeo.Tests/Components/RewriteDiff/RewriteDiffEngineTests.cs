using Xunit;

namespace Lumeo.Tests.Components.RewriteDiffTests;

public class RewriteDiffEngineTests
{
    private static string Marked(IEnumerable<RewriteDiffEngine.Part> parts) =>
        string.Join("|", parts.Select(p => p.IsChange ? $"[{p.Original}>{p.Suggestion}]" : p.Original));

    private static void AssertRoundTrip(string? a, string? b)
    {
        var parts = RewriteDiffEngine.Diff(a, b);
        Assert.Equal(a ?? "", string.Concat(parts.Select(p => p.Original)));
        Assert.Equal(b ?? "", string.Concat(parts.Select(p => p.Suggestion)));
    }

    // --- tokenizer ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("", new string[0])]
    [InlineData("hello", new[] { "hello" })]
    [InlineData("hello world", new[] { "hello", " ", "world" })]
    [InlineData("a,b", new[] { "a", ",", "b" })]
    [InlineData("Hi!", new[] { "Hi", "!" })]
    [InlineData("a  b", new[] { "a", "  ", "b" })]
    [InlineData("a\n\tb", new[] { "a", "\n\t", "b" })]
    [InlineData("don't", new[] { "don't" })]
    [InlineData("ana’s", new[] { "ana’s" })]
    [InlineData("'quoted'", new[] { "'", "quoted", "'" })]
    [InlineData("well-known", new[] { "well", "-", "known" })]
    [InlineData("(x)", new[] { "(", "x", ")" })]
    [InlineData("3.14", new[] { "3", ".", "14" })]
    [InlineData("a...", new[] { "a", ".", ".", "." })]
    public void Tokenize_splits_at_word_and_punctuation_boundaries(string text, string[] expected)
    {
        Assert.Equal(expected, RewriteDiffEngine.Tokenize(text));
    }

    [Theory]
    [InlineData("Größe überprüfen")]
    [InlineData("naïve café")]
    [InlineData("日本語のテキスト、です。")]
    [InlineData("emoji 👍🏽 and 👨‍👩‍👧 family")]
    [InlineData("é combining")]
    [InlineData("اللغة العربية")]
    [InlineData("mixed \t\r\n whitespace")]
    public void Tokenize_always_joins_back_to_the_text(string text)
    {
        Assert.Equal(text, string.Concat(RewriteDiffEngine.Tokenize(text)));
    }

    [Fact]
    public void Tokenize_keeps_a_word_with_umlauts_whole()
    {
        Assert.Equal(new[] { "Größe", " ", "ändern" }, RewriteDiffEngine.Tokenize("Größe ändern"));
    }

    [Fact]
    public void Tokenize_keeps_a_surrogate_pair_emoji_as_one_token()
    {
        var tokens = RewriteDiffEngine.Tokenize("a👍b");
        Assert.Equal(new[] { "a", "👍", "b" }, tokens);
    }

    [Fact]
    public void Tokenize_attaches_skin_tone_and_zero_width_joiner_sequences()
    {
        Assert.Single(RewriteDiffEngine.Tokenize("👍🏽"));
        Assert.Single(RewriteDiffEngine.Tokenize("👨‍👩‍👧"));
        Assert.Single(RewriteDiffEngine.Tokenize("🇩🇪"));
        Assert.Equal(2, RewriteDiffEngine.Tokenize("🇩🇪🇫🇷").Count);
    }

    [Fact]
    public void Tokenize_attaches_a_combining_mark_to_its_letter()
    {
        Assert.Equal(new[] { "é" }, RewriteDiffEngine.Tokenize("é"));
    }

    [Fact]
    public void Tokenize_survives_a_lone_surrogate()
    {
        var text = "a\uD83Db";
        Assert.Equal(text, string.Concat(RewriteDiffEngine.Tokenize(text)));
    }

    // --- diff --------------------------------------------------------------------------------------

    [Fact]
    public void Identical_text_is_one_unchanged_part()
    {
        var parts = RewriteDiffEngine.Diff("Same text.", "Same text.");
        var part = Assert.Single(parts);
        Assert.False(part.IsChange);
        Assert.Equal("Same text.", part.Original);
    }

    [Fact]
    public void Two_empty_texts_have_no_parts()
    {
        Assert.Empty(RewriteDiffEngine.Diff("", ""));
        Assert.Empty(RewriteDiffEngine.Diff(null, null));
    }

    [Fact]
    public void An_empty_original_is_one_insertion()
    {
        Assert.Equal("[>Hello there]", Marked(RewriteDiffEngine.Diff("", "Hello there")));
    }

    [Fact]
    public void An_empty_suggestion_is_one_deletion()
    {
        Assert.Equal("[Hello there>]", Marked(RewriteDiffEngine.Diff("Hello there", "")));
    }

    [Fact]
    public void Null_is_treated_as_empty()
    {
        Assert.Equal("[>x]", Marked(RewriteDiffEngine.Diff(null, "x")));
        Assert.Equal("[x>]", Marked(RewriteDiffEngine.Diff("x", null)));
    }

    [Fact]
    public void A_replaced_word_is_one_change_between_unchanged_text()
    {
        Assert.Equal(
            "We can meet on |[Friday>Thursday]| to review the design.",
            Marked(RewriteDiffEngine.Diff("We can meet on Friday to review the design.", "We can meet on Thursday to review the design.")));
    }

    [Fact]
    public void The_sample_rewrite_gives_two_changes()
    {
        var parts = RewriteDiffEngine.Diff("We can meet on Friday to review the design.", "We can meet on Thursday to finalize the design.");
        var changes = parts.Where(p => p.IsChange).ToList();
        Assert.Equal(2, changes.Count);
        Assert.Equal(("Friday", "Thursday"), (changes[0].Original, changes[0].Suggestion));
        Assert.Equal(("review", "finalize"), (changes[1].Original, changes[1].Suggestion));
    }

    [Fact]
    public void An_inserted_word_has_no_original_side()
    {
        var parts = RewriteDiffEngine.Diff("a house", "a big house");
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal("", change.Original);
        Assert.Equal("big", change.Suggestion.Trim());
        AssertRoundTrip("a house", "a big house");
    }

    [Fact]
    public void A_deleted_word_has_no_suggestion_side()
    {
        var parts = RewriteDiffEngine.Diff("a big house", "a house");
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal("", change.Suggestion);
        Assert.Equal("big", change.Original.Trim());
    }

    [Fact]
    public void Punctuation_is_its_own_boundary()
    {
        var parts = RewriteDiffEngine.Diff("Hello, world.", "Hello, world!");
        Assert.Equal("Hello, world|[.>!]", Marked(parts));
    }

    [Fact]
    public void A_comma_added_is_a_single_insert()
    {
        var parts = RewriteDiffEngine.Diff("Hello world", "Hello, world");
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal("", change.Original);
        Assert.Equal(",", change.Suggestion);
    }

    [Fact]
    public void Changes_only_separated_by_white_space_are_grouped()
    {
        Assert.Equal("[a b>c d]", Marked(RewriteDiffEngine.Diff("a b", "c d")));
    }

    [Fact]
    public void Changes_separated_by_a_word_stay_separate()
    {
        var changes = RewriteDiffEngine.Diff("a x b", "c x d").Count(p => p.IsChange);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Adjacent_delete_and_insert_become_one_replacement()
    {
        var parts = RewriteDiffEngine.Diff("one two three", "one 2 three");
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal("two", change.Original);
        Assert.Equal("2", change.Suggestion);
    }

    [Fact]
    public void A_whitespace_only_difference_is_a_change()
    {
        var parts = RewriteDiffEngine.Diff("a b", "a  b");
        Assert.Contains(parts, p => p.IsChange);
        AssertRoundTrip("a b", "a  b");
    }

    [Fact]
    public void A_newline_difference_is_a_change()
    {
        var parts = RewriteDiffEngine.Diff("a b", "a\nb");
        Assert.Contains(parts, p => p.IsChange);
        AssertRoundTrip("a b", "a\nb");
    }

    [Fact]
    public void Case_differences_are_changes()
    {
        Assert.Equal("[hello>Hello]| world", Marked(RewriteDiffEngine.Diff("hello world", "Hello world")));
    }

    [Fact]
    public void Unicode_words_are_diffed_as_whole_words()
    {
        var parts = RewriteDiffEngine.Diff("Wir treffen uns Freitag.", "Wir treffen uns Donnerstag.");
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal(("Freitag", "Donnerstag"), (change.Original, change.Suggestion));
    }

    [Fact]
    public void Cjk_text_without_spaces_still_round_trips()
    {
        AssertRoundTrip("今日は晴れです。", "今日は雨です！");
    }

    [Fact]
    public void Emoji_changes_stay_whole()
    {
        var parts = RewriteDiffEngine.Diff("great 👍", "great 🎉");
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal(("👍", "🎉"), (change.Original, change.Suggestion));
    }

    [Fact]
    public void Completely_different_text_is_one_grouped_change()
    {
        var parts = RewriteDiffEngine.Diff("alpha beta", "gamma delta");
        var change = Assert.Single(parts);
        Assert.True(change.IsChange);
        Assert.Equal("alpha beta", change.Original);
        Assert.Equal("gamma delta", change.Suggestion);
    }

    [Theory]
    [InlineData("The quick brown fox", "The slow brown fox jumps")]
    [InlineData("", "x")]
    [InlineData("x", "")]
    [InlineData("a,b;c", "a;b,c")]
    [InlineData("  leading", "leading  ")]
    [InlineData("tab\tsep", "tab sep")]
    [InlineData("Ünïcödé ✓", "Unicode ✗")]
    [InlineData("one\r\ntwo", "one\ntwo")]
    public void Parts_always_reproduce_both_texts(string a, string b) => AssertRoundTrip(a, b);

    [Fact]
    public void Random_edits_round_trip()
    {
        var rng = new Random(1234);
        var words = new[] { "alpha", "beta", "gamma", "delta", ",", ".", " ", "  ", "\n", "ü", "👍", "x" };
        for (var round = 0; round < 60; round++)
        {
            string Make() => string.Concat(Enumerable.Range(0, rng.Next(0, 25)).Select(_ => words[rng.Next(words.Length)] + (rng.Next(2) == 0 ? " " : "")));
            AssertRoundTrip(Make(), Make());
        }
    }

    [Fact]
    public void Unchanged_parts_are_never_empty_and_changes_never_both_empty()
    {
        foreach (var part in RewriteDiffEngine.Diff("one two three four", "one 2 three 4"))
        {
            if (part.IsChange) Assert.False(part.Original.Length == 0 && part.Suggestion.Length == 0);
            else Assert.NotEmpty(part.Original);
        }
    }

    [Fact]
    public void Above_the_token_cap_the_whole_text_is_one_change()
    {
        var a = string.Join(" ", Enumerable.Range(0, 3000).Select(i => "w" + i));
        var b = string.Join(" ", Enumerable.Range(0, 3000).Select(i => i == 5 ? "changed" : "w" + i));
        // 3000 words + 2999 spaces = 5999 tokens, over the 5000 cap.
        var parts = RewriteDiffEngine.Diff(a, b);
        var part = Assert.Single(parts);
        Assert.True(part.IsChange);
        Assert.Equal(a, part.Original);
        Assert.Equal(b, part.Suggestion);
    }

    [Fact]
    public void The_cap_can_be_lowered_for_a_check()
    {
        var parts = RewriteDiffEngine.Diff("a b c d", "a b c e", maxTokens: 3);
        Assert.Single(parts);
        Assert.True(parts[0].IsChange);
    }

    [Fact]
    public void Below_the_cap_a_large_text_is_still_diffed_finely()
    {
        var a = string.Join(" ", Enumerable.Range(0, 2000).Select(i => "w" + i));
        var b = string.Join(" ", Enumerable.Range(0, 2000).Select(i => i == 1000 ? "changed" : "w" + i));
        var parts = RewriteDiffEngine.Diff(a, b);
        var change = Assert.Single(parts, p => p.IsChange);
        Assert.Equal(("w1000", "changed"), (change.Original, change.Suggestion));
    }

    [Fact]
    public void An_unrelated_large_pair_under_the_cap_finishes_and_round_trips()
    {
        var a = string.Join(" ", Enumerable.Range(0, 2400).Select(i => "a" + i));
        var b = string.Join(" ", Enumerable.Range(0, 2400).Select(i => "b" + i));
        AssertRoundTrip(a, b);
    }
}
