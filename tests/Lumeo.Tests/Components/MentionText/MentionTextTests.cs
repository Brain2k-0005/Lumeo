using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.MentionText;

public class MentionTextParseTests
{
    private static string[] Names(string? text, params string[] triggers) =>
        L.MentionText.Parse(text, triggers.Length == 0 ? null : triggers).Select(t => t.Name).ToArray();

    [Fact]
    public void Null_empty_and_plain_text_have_no_mentions()
    {
        Assert.Empty(L.MentionText.Parse(null));
        Assert.Empty(L.MentionText.Parse(""));
        Assert.Empty(L.MentionText.Parse("nothing to see here"));
    }

    [Fact]
    public void Finds_a_mention_with_position_and_length()
    {
        var t = Assert.Single(L.MentionText.Parse("Thanks @ana for this"));
        Assert.Equal(new L.MentionText.MentionToken("@", "ana", 7, 4), t);
    }

    [Fact]
    public void Mention_at_the_very_start_counts()
    {
        var t = Assert.Single(L.MentionText.Parse("@ana hi"));
        Assert.Equal(0, t.Index);
        Assert.Equal("ana", t.Name);
    }

    [Theory]
    [InlineData("Thanks @ana.", "ana")]
    [InlineData("Thanks @ana!", "ana")]
    [InlineData("Thanks @ana?", "ana")]
    [InlineData("Thanks @ana,", "ana")]
    [InlineData("Thanks @ana;", "ana")]
    [InlineData("Thanks @ana:", "ana")]
    [InlineData("Thanks @ana...", "ana")]
    [InlineData("Thanks @ana!?", "ana")]
    [InlineData("Say \"hi @ana\"", "ana")]
    [InlineData("Say 'hi @ana'", "ana")]
    [InlineData("thanks (to @ana)", "ana")]
    [InlineData("see [with @ana]", "ana")]
    [InlineData("see {with @ana}", "ana")]
    public void Trailing_sentence_punctuation_is_not_part_of_the_name(string text, string expected)
    {
        Assert.Equal(new[] { expected }, Names(text));
    }

    [Fact]
    public void A_dot_inside_the_name_is_kept()
    {
        Assert.Equal(new[] { "j.doe" }, Names("@j.doe"));
        Assert.Equal(new[] { "j.doe" }, Names("cc @j.doe."));
    }

    [Theory]
    [InlineData("mail me at a@b.com")]
    [InlineData("mail me at ana@example.org please")]
    [InlineData("x1@y")]
    [InlineData("a@")]
    public void Email_addresses_are_not_mentions(string text)
    {
        Assert.Empty(L.MentionText.Parse(text));
    }

    [Fact]
    public void Bare_trigger_is_not_a_mention()
    {
        Assert.Empty(L.MentionText.Parse("@ alone"));
        Assert.Empty(L.MentionText.Parse("@"));
        Assert.Empty(L.MentionText.Parse("hello @"));
        Assert.Empty(L.MentionText.Parse("@..."));
    }

    [Fact]
    public void Several_mentions_come_back_in_order()
    {
        var tokens = L.MentionText.Parse("@ana and @bob, plus @carol.");
        Assert.Equal(new[] { "ana", "bob", "carol" }, tokens.Select(t => t.Name));
        Assert.Equal(new[] { 0, 9, 20 }, tokens.Select(t => t.Index));
    }

    [Fact]
    public void Mentions_across_lines_and_tabs()
    {
        Assert.Equal(new[] { "a", "b", "c" }, Names("@a\n@b\r\n\t@c"));
    }

    [Fact]
    public void Several_triggers()
    {
        var tokens = L.MentionText.Parse("ping @ana about #release", new[] { "@", "#" });
        Assert.Collection(tokens,
            t => Assert.Equal(("@", "ana"), (t.Trigger, t.Name)),
            t => Assert.Equal(("#", "release"), (t.Trigger, t.Name)));
    }

    [Fact]
    public void Default_trigger_is_at_sign_only()
    {
        Assert.Empty(L.MentionText.Parse("#release"));
        Assert.Single(L.MentionText.Parse("@ana #release"));
        Assert.Single(L.MentionText.Parse("@ana #release", Array.Empty<string>()));
    }

    [Fact]
    public void Longest_trigger_wins_when_triggers_share_a_prefix()
    {
        var t = Assert.Single(L.MentionText.Parse("hi @@ana", new[] { "@", "@@" }));
        Assert.Equal("@@", t.Trigger);
        Assert.Equal("ana", t.Name);
        Assert.Equal(3, t.Index);
        Assert.Equal(5, t.Length);

        var order = Assert.Single(L.MentionText.Parse("hi @@ana", new[] { "@@", "@" }));
        Assert.Equal("@@", order.Trigger);
    }

    [Fact]
    public void Multi_character_trigger()
    {
        var t = Assert.Single(L.MentionText.Parse("see ref:42 now", new[] { "ref:" }));
        Assert.Equal("42", t.Name);
    }

    [Fact]
    public void Trigger_inside_a_word_is_ignored()
    {
        Assert.Empty(L.MentionText.Parse("foo#bar", new[] { "#" }));
        Assert.Single(L.MentionText.Parse("foo #bar", new[] { "#" }));
    }

    [Fact]
    public void Blank_triggers_are_ignored_and_fall_back_to_default()
    {
        Assert.Single(L.MentionText.Parse("@ana", new[] { "", "" }));
    }

    [Fact]
    public void Index_plus_Length_slices_the_mention_out_of_the_text()
    {
        const string text = "x @ana! y";
        var t = Assert.Single(L.MentionText.Parse(text));
        Assert.Equal("@ana", text.Substring(t.Index, t.Length));
    }

    [Fact]
    public void Unicode_names()
    {
        Assert.Equal(new[] { "Zoë" }, Names("hi @Zoë."));
    }
}

public class MentionTextRenderTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public MentionTextRenderTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    [Fact]
    public void Renders_plain_text_without_chips()
    {
        var cut = _ctx.Render<L.MentionText>(p => p.Add(c => c.Text, "nothing here"));
        Assert.Contains("nothing here", cut.Markup);
        Assert.Empty(cut.FindAll("[data-slot='mention-text-item']"));
    }

    [Fact]
    public void Renders_null_text_as_empty()
    {
        var cut = _ctx.Render<L.MentionText>();
        Assert.Equal("", cut.Find("[data-slot='mention-text']").TextContent);
    }

    [Fact]
    public void Marks_mentions_as_spans_with_surrounding_text_kept()
    {
        var cut = _ctx.Render<L.MentionText>(p => p.Add(c => c.Text, "Thanks @ana, see you."));

        var chip = Assert.Single(cut.FindAll("span[data-slot='mention-text-item']"));
        Assert.Equal("@ana", chip.TextContent);
        Assert.Contains("lumeo-mention-chip", chip.ClassName);
        Assert.Equal("Thanks @ana, see you.", cut.Find("[data-slot='mention-text']").TextContent);
    }

    [Fact]
    public void Keeps_line_breaks_with_pre_wrap()
    {
        var cut = _ctx.Render<L.MentionText>(p => p.Add(c => c.Text, "line one\n@ana\nline three"));

        Assert.Contains("whitespace-pre-wrap", cut.Find("[data-slot='mention-text']").ClassName);
        Assert.Equal("line one\n@ana\nline three", cut.Find("[data-slot='mention-text']").TextContent);
    }

    [Fact]
    public void Href_turns_a_mention_into_a_link()
    {
        var cut = _ctx.Render<L.MentionText>(p =>
        {
            p.Add(c => c.Text, "hi @ana and #tag");
            p.Add(c => c.Triggers, new[] { "@", "#" });
            p.Add(c => c.Href, (Func<L.MentionText.MentionToken, string?>)(t => t.Trigger == "@" ? "/people/" + t.Name : null));
        });

        var link = Assert.Single(cut.FindAll("a[data-slot='mention-text-item']"));
        Assert.Equal("/people/ana", link.GetAttribute("href"));
        Assert.Equal("@ana", link.TextContent);
        var plain = Assert.Single(cut.FindAll("span[data-slot='mention-text-item']"));
        Assert.Equal("#tag", plain.TextContent);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("  javascript:alert(1)")]
    [InlineData("java\tscript:alert(1)")]
    [InlineData("java\nscript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/x")]
    public void Unsafe_hrefs_are_dropped_and_the_mention_stays_unlinked(string href)
    {
        var cut = _ctx.Render<L.MentionText>(p =>
        {
            p.Add(c => c.Text, "hi @ana");
            p.Add(c => c.Href, (Func<L.MentionText.MentionToken, string?>)(_ => href));
        });

        Assert.Empty(cut.FindAll("a"));
        Assert.DoesNotContain("javascript", cut.Markup, StringComparison.OrdinalIgnoreCase);
        Assert.Single(cut.FindAll("span[data-slot='mention-text-item']"));
    }

    [Theory]
    [InlineData("https://example.com/u/ana")]
    [InlineData("http://example.com/u/ana")]
    [InlineData("HTTPS://example.com/u/ana")]
    [InlineData("mailto:ana@example.com")]
    [InlineData("/people/ana")]
    [InlineData("people/ana")]
    [InlineData("./ana")]
    [InlineData("../ana")]
    [InlineData("#ana")]
    [InlineData("?user=ana")]
    [InlineData("/search?q=a:b")]
    [InlineData("//cdn.example.com/ana")]
    public void Safe_hrefs_are_linked(string href)
    {
        var cut = _ctx.Render<L.MentionText>(p =>
        {
            p.Add(c => c.Text, "hi @ana");
            p.Add(c => c.Href, (Func<L.MentionText.MentionToken, string?>)(_ => href));
        });

        Assert.Equal(href, Assert.Single(cut.FindAll("a")).GetAttribute("href"));
    }

    [Fact]
    public void Text_is_encoded_never_raw_markup()
    {
        var cut = _ctx.Render<L.MentionText>(p => p.Add(c => c.Text, "<script>alert(1)</script> <b>@ana</b> @<i>x</i>"));

        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(cut.FindAll("b"));
        Assert.Empty(cut.FindAll("i"));
        Assert.Contains("&lt;script&gt;", cut.Markup);
    }

    [Fact]
    public void ItemTemplate_replaces_the_chip_content_and_receives_the_token()
    {
        var cut = _ctx.Render<L.MentionText>(p =>
        {
            p.Add(c => c.Text, "hi @ana");
            p.Add(c => c.ItemTemplate, (RenderFragment<L.MentionText.MentionToken>)(t => b =>
            {
                b.OpenElement(0, "b");
                b.AddContent(1, t.Trigger + "/" + t.Name);
                b.CloseElement();
            }));
        });

        var chip = cut.Find("[data-slot='mention-text-item']");
        Assert.Equal("@/ana", chip.TextContent);
        Assert.NotNull(chip.QuerySelector("b"));
    }

    [Fact]
    public void Merges_class_and_forwards_attributes()
    {
        var cut = _ctx.Render<L.MentionText>(p =>
        {
            p.Add(c => c.Text, "x");
            p.Add(c => c.Class, "my-cls");
            p.Add(c => c.AdditionalAttributes, new Dictionary<string, object>
            {
                ["data-testid"] = "mt",
                ["style"] = "--lumeo-mention-fg: red",
            });
        });

        var root = cut.Find("[data-slot='mention-text']");
        Assert.Contains("my-cls", root.ClassName);
        Assert.Contains("lumeo-mention-text", root.ClassName);
        Assert.Equal("mt", root.GetAttribute("data-testid"));
        Assert.Equal("--lumeo-mention-fg: red", root.GetAttribute("style"));
    }

    [Fact]
    public void Custom_triggers_apply()
    {
        var cut = _ctx.Render<L.MentionText>(p =>
        {
            p.Add(c => c.Text, "@ana #tag");
            p.Add(c => c.Triggers, new[] { "#" });
        });

        var chip = Assert.Single(cut.FindAll("[data-slot='mention-text-item']"));
        Assert.Equal("#tag", chip.TextContent);
    }

    [Fact]
    public void Updates_when_Text_changes()
    {
        var cut = _ctx.Render<L.MentionText>(p => p.Add(c => c.Text, "hi @ana"));
        cut.Render(p => p.Add(c => c.Text, "hi @bob"));
        Assert.Equal("@bob", Assert.Single(cut.FindAll("[data-slot='mention-text-item']")).TextContent);
    }
}
