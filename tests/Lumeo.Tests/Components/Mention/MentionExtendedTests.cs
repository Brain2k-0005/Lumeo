using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.Mention;

/// <summary>Multiple triggers, SearchAsync with debounce, option template, disabled options, separator,
/// placement, auto-grow, clearable, read-only and max length (#643).</summary>
public class MentionExtendedTests
{
    private static BunitContext CreateContext(int caret)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var v = typeof(ComponentInteropService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? typeof(ComponentInteropService).Assembly.GetName().Version?.ToString()
            ?? "0";
        var module = ctx.JSInterop.SetupModule($"./_content/Lumeo/js/components.js?v={v}");
        module.Mode = JSRuntimeMode.Loose;
        module.Setup<ComponentInteropService.TextareaCaretInfo>("getTextareaCaretPosition", _ => true)
            .SetResult(new ComponentInteropService.TextareaCaretInfo(0, 0, caret, OffsetTop: 40, OffsetLeft: 6, LineHeight: 20));
        ctx.AddLumeoServices();
        return ctx;
    }

    private static List<L.Mention.MentionOption> People() =>
    [
        new("Alice", "alice"),
        new("Bob", "bob") { Disabled = true },
        new("Carol", "carol"),
    ];

    // ---- triggers + SearchAsync ------------------------------------------------------------

    [Fact]
    public void Search_receives_trigger_and_empty_text_right_after_trigger()
    {
        using var ctx = CreateContext(1);
        var queries = new List<L.Mention.MentionQuery>();
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Triggers, new[] { "@", "#" });
            p.Add(c => c.SearchAsync, (q, _) => { queries.Add(q); return Task.FromResult<IEnumerable<L.Mention.MentionOption>>(People()); });
        });

        cut.Find("textarea").Input("#");

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("[role='option']").Count));
        Assert.Equal(new L.Mention.MentionQuery("#", ""), Assert.Single(queries));
    }

    [Fact]
    public void Search_text_after_second_trigger_is_reported_with_that_trigger()
    {
        using var ctx = CreateContext(5);
        var queries = new List<L.Mention.MentionQuery>();
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Triggers, new[] { "@", "#" });
            p.Add(c => c.Debounce, TimeSpan.Zero);
            p.Add(c => c.SearchAsync, (q, _) => { queries.Add(q); return Task.FromResult<IEnumerable<L.Mention.MentionOption>>(People()); });
        });

        cut.Find("textarea").Input("@a #b");

        cut.WaitForAssertion(() => Assert.Contains(new L.Mention.MentionQuery("#", "b"), queries));
        Assert.DoesNotContain(queries, q => q.Trigger == "@");
    }

    [Fact]
    public void Single_Trigger_char_still_applies_when_Triggers_is_null()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Trigger, '#');
            p.Add(c => c.Options, People());
        });

        cut.Find("textarea").Input("@");
        Assert.Empty(cut.FindAll("[role='option']"));

        cut.Find("textarea").Input("#");
        Assert.Equal(3, cut.FindAll("[role='option']").Count);
    }

    [Fact]
    public void Longest_trigger_wins_when_triggers_share_a_prefix()
    {
        using var ctx = CreateContext(3);
        var queries = new List<L.Mention.MentionQuery>();
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Triggers, new[] { "@", "@@" });
            p.Add(c => c.SearchAsync, (q, _) => { queries.Add(q); return Task.FromResult<IEnumerable<L.Mention.MentionOption>>(People()); });
        });

        cut.Find("textarea").Input("@@x");

        cut.WaitForAssertion(() => Assert.Equal(new L.Mention.MentionQuery("@@", "x"), queries[^1]));
    }

    [Fact]
    public void Newer_search_cancels_the_previous_one_and_debounce_waits()
    {
        using var ctx = CreateContext(2);
        var tokens = new List<CancellationToken>();
        var queries = new List<string>();
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Debounce, TimeSpan.FromMilliseconds(40));
            p.Add(c => c.SearchAsync, (q, t) =>
            {
                tokens.Add(t); queries.Add(q.Text);
                return Task.FromResult<IEnumerable<L.Mention.MentionOption>>(People());
            });
        });

        var ta = cut.Find("textarea");
        ta.Input("@");                       // immediate "" search
        cut.WaitForAssertion(() => Assert.Single(queries));
        ta.Input("@a");                      // debounced
        ta.Input("@b");                      // replaces the pending "a" search
        cut.WaitForAssertion(() => Assert.Equal(2, queries.Count));

        Assert.Equal(new[] { "", "b" }, queries);
        Assert.True(tokens[0].IsCancellationRequested);   // superseded by the later search
    }

    [Fact]
    public void Search_results_are_shown_verbatim_and_Options_is_ignored()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, new List<L.Mention.MentionOption> { new("Zed", "zed") });
            p.Add(c => c.SearchAsync, (_, _) => Task.FromResult<IEnumerable<L.Mention.MentionOption>>(People()));
        });

        cut.Find("textarea").Input("@");

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("[role='option']").Count));
        Assert.DoesNotContain("Zed", cut.Markup);
    }

    [Fact]
    public void Failing_search_shows_no_suggestions_instead_of_throwing()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p =>
            p.Add(c => c.SearchAsync, (_, _) => throw new InvalidOperationException("boom")));

        cut.Find("textarea").Input("@");

        Assert.Empty(cut.FindAll("[role='option']"));
    }

    // ---- keyboard + disabled ---------------------------------------------------------------

    [Fact]
    public void Arrow_keys_skip_disabled_options_and_activedescendant_follows()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p => p.Add(c => c.Options, People()));
        cut.Find("textarea").Input("@");
        var ta = cut.Find("textarea");

        var opts = cut.FindAll("[role='option']");
        Assert.Equal("true", opts[0].GetAttribute("aria-selected"));
        Assert.Equal("true", opts[1].GetAttribute("aria-disabled"));

        ta.KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        opts = cut.FindAll("[role='option']");
        Assert.Equal("true", opts[2].GetAttribute("aria-selected"));
        Assert.Equal(opts[2].Id, cut.Find("textarea").GetAttribute("aria-activedescendant"));

        cut.Find("textarea").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.Equal("true", cut.FindAll("[role='option']")[0].GetAttribute("aria-selected"));

        cut.Find("textarea").KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });
        Assert.Equal("true", cut.FindAll("[role='option']")[2].GetAttribute("aria-selected"));
    }

    [Fact]
    public void Initially_active_option_is_the_first_enabled_one()
    {
        using var ctx = CreateContext(1);
        var options = new List<L.Mention.MentionOption>
        {
            new("Off", "off") { Disabled = true },
            new("On", "on"),
        };
        var cut = ctx.Render<L.Mention>(p => p.Add(c => c.Options, options));

        cut.Find("textarea").Input("@");

        Assert.Equal("true", cut.FindAll("[role='option']")[1].GetAttribute("aria-selected"));
    }

    [Fact]
    public void Clicking_a_disabled_option_chooses_nothing()
    {
        using var ctx = CreateContext(1);
        string? value = null;
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.Value, "@");
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });
        cut.Find("textarea").Input("@");
        value = null;

        cut.FindAll("[role='option']")[1].Click();

        Assert.Null(value);
        Assert.Equal(3, cut.FindAll("[role='option']").Count);
    }

    [Fact]
    public void Enter_chooses_the_active_option_and_Escape_closes()
    {
        using var ctx = CreateContext(4);
        var value = "";
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });
        cut.Find("textarea").Input("hi @");

        cut.Find("textarea").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("hi @alice ", value);

        cut.Find("textarea").Input("hi @");
        cut.Find("textarea").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(cut.FindAll("[role='option']"));
    }

    [Fact]
    public void Chosen_option_writes_the_trigger_that_opened_the_list()
    {
        using var ctx = CreateContext(2);
        var value = "";
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Triggers, new[] { "@", "#" });
            p.Add(c => c.SearchAsync, (_, _) => Task.FromResult<IEnumerable<L.Mention.MentionOption>>(
                new[] { new L.Mention.MentionOption("Release", "release") }));
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });
        cut.Find("textarea").Input("a#");
        // "a#" - the trigger follows a letter, so nothing opens.
        Assert.Empty(cut.FindAll("[role='option']"));

        cut.Find("textarea").Input(" #");
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("[role='option']")));
        cut.Find("[role='option']").Click();

        Assert.Equal(" #release ", value);
    }

    // ---- separator -------------------------------------------------------------------------

    [Fact]
    public void Separator_is_written_after_the_name()
    {
        using var ctx = CreateContext(6);
        var value = "";
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.Separator, ", ");
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });
        cut.Find("textarea").Input("hey @a");

        cut.FindAll("[role='option']")[0].Click();

        Assert.Equal("hey @alice, ", value);
    }

    [Fact]
    public void Separator_is_not_doubled_when_the_text_already_continues_with_it()
    {
        using var ctx = CreateContext(5);
        var value = "";
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });
        cut.Find("textarea").Input("hi @a there");   // caret sits right after "@a"

        cut.FindAll("[role='option']")[0].Click();

        Assert.Equal("hi @alice there", value);
    }

    [Fact]
    public void Empty_separator_writes_nothing_after_the_name()
    {
        using var ctx = CreateContext(1);
        var value = "";
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.Separator, "");
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });
        cut.Find("textarea").Input("@");

        cut.FindAll("[role='option']")[0].Click();

        Assert.Equal("@alice", value);
    }

    // ---- rendering parameters --------------------------------------------------------------

    [Fact]
    public void OptionTemplate_replaces_the_default_option_content()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.OptionTemplate, (RenderFragment<L.Mention.MentionOption>)(o => b =>
            {
                b.OpenElement(0, "em");
                b.AddAttribute(1, "class", "tpl");
                b.AddContent(2, "T:" + o.Value);
                b.CloseElement();
            }));
        });

        cut.Find("textarea").Input("@");

        Assert.Equal(3, cut.FindAll("[role='option'] em.tpl").Count);
        Assert.Contains("T:alice", cut.Markup);
        Assert.DoesNotContain("text-sm font-medium", cut.Find("[role='option']").InnerHtml);
    }

    [Fact]
    public void Placement_top_moves_the_list_above_the_line()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Options, People());
            p.Add(c => c.Placement, Side.Top);
        });

        cut.Find("textarea").Input("@");

        var list = cut.Find("[role='listbox']");
        Assert.Equal("top", list.GetAttribute("data-placement"));
        Assert.Contains("translateY(-100%)", list.GetAttribute("style"));
        Assert.Contains("top: 40px", list.GetAttribute("style"));
    }

    [Fact]
    public void Placement_defaults_to_below_the_line()
    {
        using var ctx = CreateContext(1);
        var cut = ctx.Render<L.Mention>(p => p.Add(c => c.Options, People()));

        cut.Find("textarea").Input("@");

        var list = cut.Find("[role='listbox']");
        Assert.Equal("bottom", list.GetAttribute("data-placement"));
        Assert.Contains("top: 60px", list.GetAttribute("style"));
        Assert.DoesNotContain("translateY", list.GetAttribute("style"));
    }

    [Fact]
    public void AutoGrow_sets_field_sizing_with_Rows_as_minimum()
    {
        using var ctx = CreateContext(0);
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.AutoGrow, true);
            p.Add(c => c.Rows, 2);
        });

        var style = cut.Find("textarea").GetAttribute("style");
        Assert.Contains("field-sizing: content", style);
        Assert.Contains("calc(2lh", style);
        Assert.Equal("2", cut.Find("textarea").GetAttribute("rows"));
    }

    [Fact]
    public void Without_AutoGrow_no_inline_style()
    {
        using var ctx = CreateContext(0);
        var cut = ctx.Render<L.Mention>();
        Assert.Null(cut.Find("textarea").GetAttribute("style"));
    }

    [Fact]
    public void Clearable_button_appears_with_text_and_empties_the_field()
    {
        using var ctx = CreateContext(0);
        string? value = "hello";
        var cut = ctx.Render<L.Mention>(p =>
        {
            p.Add(c => c.Clearable, true);
            p.Add(c => c.Value, value);
            p.Add(c => c.ValueChanged, EventCallback.Factory.Create<string>(this, v => value = v));
        });

        var clear = cut.Find("[data-slot='mention-clear']");
        Assert.Equal("Clear", clear.GetAttribute("aria-label"));
        clear.Click();

        Assert.Equal("", value);
        Assert.Empty(cut.FindAll("[data-slot='mention-clear']"));
    }

    [Fact]
    public void Clearable_button_is_hidden_when_empty_disabled_or_readonly()
    {
        using var ctx = CreateContext(0);
        var empty = ctx.Render<L.Mention>(p => p.Add(c => c.Clearable, true));
        Assert.Empty(empty.FindAll("[data-slot='mention-clear']"));

        var disabled = ctx.Render<L.Mention>(p => { p.Add(c => c.Clearable, true); p.Add(c => c.Value, "x"); p.Add(c => c.Disabled, true); });
        Assert.Empty(disabled.FindAll("[data-slot='mention-clear']"));

        var ro = ctx.Render<L.Mention>(p => { p.Add(c => c.Clearable, true); p.Add(c => c.Value, "x"); p.Add(c => c.ReadOnly, true); });
        Assert.Empty(ro.FindAll("[data-slot='mention-clear']"));
    }

    [Fact]
    public void ReadOnly_sets_readonly_and_aria_readonly()
    {
        using var ctx = CreateContext(0);
        var cut = ctx.Render<L.Mention>(p => p.Add(c => c.ReadOnly, true));
        var ta = cut.Find("textarea");
        Assert.NotNull(ta.GetAttribute("readonly"));
        Assert.Equal("true", ta.GetAttribute("aria-readonly"));
    }

    [Fact]
    public void MaxLength_is_forwarded()
    {
        using var ctx = CreateContext(0);
        var cut = ctx.Render<L.Mention>(p => p.Add(c => c.MaxLength, 140));
        Assert.Equal("140", cut.Find("textarea").GetAttribute("maxlength"));
        Assert.Null(ctx.Render<L.Mention>().Find("textarea").GetAttribute("maxlength"));
    }

    [Fact]
    public void Existing_defaults_are_unchanged()
    {
        using var ctx = CreateContext(0);
        var cut = ctx.Render<L.Mention>();
        var ta = cut.Find("textarea");
        Assert.Equal("3", ta.GetAttribute("rows"));
        Assert.Equal("combobox", ta.GetAttribute("role"));
        Assert.Null(ta.GetAttribute("readonly"));
    }

    [Fact]
    public void MentionOption_Disabled_defaults_to_false_and_keeps_positional_shape()
    {
        var o = new L.Mention.MentionOption("A", "a", "img.png", "desc");
        Assert.False(o.Disabled);
        var (label, value, avatar, description) = o;
        Assert.Equal(("A", "a", "img.png", "desc"), (label, value, avatar, description));
        Assert.True((o with { Disabled = true }).Disabled);
    }
}
