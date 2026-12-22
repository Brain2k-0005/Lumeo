using System.Globalization;
using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.KeyRevealTests;

public class KeyRevealTests : IAsyncLifetime
{
    // 19 characters. Default prefix 3 ("kr_") and suffix 4 ("Wn4T") leave 12 masked: "9f3Zq7Lm2Xv8".
    private const string Key = "kr_9f3Zq7Lm2Xv8Wn4T";
    private const string Middle = "9f3Zq7Lm2Xv8";

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public KeyRevealTests()
    {
        _module = _ctx.SetupComponentsModule();
        _ctx.AddLumeoServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.KeyReveal> Render(Action<ComponentParameterCollectionBuilder<Lumeo.KeyReveal>>? p = null)
        => _ctx.Render<Lumeo.KeyReveal>(b =>
        {
            b.Add(c => c.Value, Key);
            p?.Invoke(b);
        });

    private static AngleSharp.Dom.IElement Root(IRenderedComponent<Lumeo.KeyReveal> cut) => cut.Find("[data-slot='key-reveal']");
    private static AngleSharp.Dom.IElement Toggle(IRenderedComponent<Lumeo.KeyReveal> cut) => cut.Find("[data-slot='key-reveal-toggle']");
    private static AngleSharp.Dom.IElement Copy(IRenderedComponent<Lumeo.KeyReveal> cut) => cut.Find("[data-slot='key-reveal-copy']");
    private static string State(IRenderedComponent<Lumeo.KeyReveal> cut) => Root(cut).GetAttribute("data-state")!;

    /// <summary>The characters a sighted user sees: the real glyph where one is revealed, otherwise the text of the cell.</summary>
    private static string Visible(IRenderedComponent<Lumeo.KeyReveal> cut)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in cut.FindAll("[data-slot='key-reveal-value'] .lumeo-keyreveal-ch"))
        {
            var real = ch.QuerySelector(".lumeo-keyreveal-real");
            sb.Append(real is not null ? real.TextContent : ch.TextContent);
        }
        return sb.ToString();
    }

    // ---- masking rules ----------------------------------------------------------------------

    [Fact]
    public void Masked_by_default_shows_only_prefix_and_suffix()
    {
        var cut = Render();
        Assert.Equal("masked", State(cut));
        Assert.Equal("kr_" + new string('•', 12) + "Wn4T", Visible(cut));
    }

    [Fact]
    public void The_full_value_is_not_in_the_dom_while_masked()
    {
        var cut = Render();
        Assert.DoesNotContain(Key, cut.Markup);
        Assert.DoesNotContain(Middle, cut.Markup);
        foreach (var piece in new[] { "9f3Z", "q7Lm", "2Xv8", "3Zq7" })
            Assert.DoesNotContain(piece, cut.Markup);
        // No attribute anywhere carries the value either.
        foreach (var el in cut.FindAll("*"))
            foreach (var attr in el.Attributes)
                Assert.DoesNotContain("9f3Z", attr.Value);
    }

    [Fact]
    public void Screen_readers_hear_hidden_instead_of_bullets()
    {
        var cut = Render();
        Assert.Equal("true", cut.Find("[data-slot='key-reveal-value']").GetAttribute("aria-hidden"));
        Assert.Contains("API key, hidden", cut.Find(".sr-only").TextContent);
    }

    [Theory]
    [InlineData(19, 3, 4, 3, 4)]
    [InlineData(5, 3, 4, 3, 1)]     // suffix shrinks first so one character stays masked
    [InlineData(4, 3, 4, 3, 0)]
    [InlineData(2, 5, 5, 1, 0)]
    [InlineData(1, 3, 4, 0, 0)]     // a single character is fully masked
    [InlineData(0, 3, 4, 0, 0)]
    [InlineData(10, -1, -1, 0, 0)]  // negatives count as zero
    [InlineData(10, 0, 20, 0, 9)]
    [InlineData(10, 20, 0, 9, 0)]
    [InlineData(10, 4, 5, 4, 5)]    // exactly one masked character left
    [InlineData(10, 5, 5, 5, 4)]
    public void ResolveVisible_always_keeps_one_character_masked(int length, int prefix, int suffix, int expectedPrefix, int expectedSuffix)
    {
        var (p, s) = Lumeo.KeyReveal.ResolveVisible(length, prefix, suffix);
        Assert.Equal((expectedPrefix, expectedSuffix), (p, s));
        if (length > 0) Assert.True(p + s <= length - 1 || length == 1 && p + s == 0);
    }

    [Fact]
    public void Prefix_and_suffix_parameters_change_what_is_visible()
    {
        var cut = Render(p => p.Add(c => c.Prefix, 1).Add(c => c.Suffix, 2));
        Assert.Equal("k" + new string('•', 16) + "4T", Visible(cut));

        var none = Render(p => p.Add(c => c.Prefix, 0).Add(c => c.Suffix, 0));
        Assert.Equal(new string('•', 19), Visible(none));
    }

    [Fact]
    public void Oversized_prefix_and_suffix_still_leave_a_masked_character()
    {
        var cut = Render(p => p.Add(c => c.Prefix, 50).Add(c => c.Suffix, 50));
        var text = Visible(cut);
        Assert.Equal(19, text.Length);
        Assert.Equal(1, text.Count(c => c == '•'));
        Assert.EndsWith("•", text);
    }

    [Fact]
    public void Single_character_value_is_fully_masked()
    {
        var cut = _ctx.Render<Lumeo.KeyReveal>(p => p.Add(c => c.Value, "x"));
        Assert.Equal("•", Visible(cut));
        Assert.DoesNotContain(">x<", cut.Markup);
    }

    [Fact]
    public void Null_and_empty_values_render_an_inert_control()
    {
        foreach (var value in new string?[] { null, "" })
        {
            var cut = _ctx.Render<Lumeo.KeyReveal>(p => p.Add(c => c.Value, value));
            Assert.True(Toggle(cut).HasAttribute("disabled"));
            Assert.True(Copy(cut).HasAttribute("disabled"));
            Assert.Equal(string.Empty, Visible(cut));
            Assert.Empty(cut.FindAll(".sr-only:not([role])"));
        }
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "copyToClipboard");
    }

    [Fact]
    public void Default_value_is_null_not_sample_data()
    {
        var cut = _ctx.Render<Lumeo.KeyReveal>();
        Assert.Equal(string.Empty, Visible(cut));
        Assert.Null(new Lumeo.KeyReveal().Value);
    }

    [Fact]
    public void Very_long_values_skip_per_character_markup()
    {
        var value = "ab" + new string('x', 300) + "yz";
        var masked = _ctx.Render<Lumeo.KeyReveal>(p => p.Add(c => c.Value, value));
        Assert.DoesNotContain(new string('x', 20), masked.Markup);
        Assert.True(masked.FindAll(".lumeo-keyreveal-ch").Count <= 1);

        var toggle = _ctx.Render<Lumeo.KeyReveal>(p => p.Add(c => c.Value, value).Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle));
        toggle.Find("[data-slot='key-reveal-toggle']").Click();
        Assert.Equal(value, toggle.Find(".lumeo-keyreveal-plain").TextContent);
    }

    // ---- toggle mode ------------------------------------------------------------------------

    [Fact]
    public void Toggle_click_reveals_and_hides()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Assert.Equal("false", Toggle(cut).GetAttribute("aria-pressed"));
        Assert.Equal("Reveal API key", Toggle(cut).GetAttribute("aria-label"));

        Toggle(cut).Click();
        Assert.Equal("revealed", State(cut));
        Assert.Equal(Key, Visible(cut));
        Assert.Equal("true", Toggle(cut).GetAttribute("aria-pressed"));
        Assert.Equal("Hide API key", Toggle(cut).GetAttribute("aria-label"));
        Assert.Null(cut.Find("[data-slot='key-reveal-value']").GetAttribute("aria-hidden"));

        Toggle(cut).Click();
        Assert.Equal("masked", State(cut));
        Assert.DoesNotContain(Middle, cut.Markup);
    }

    [Fact]
    public void Toggle_mode_ignores_pointer_and_key_press_semantics()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Toggle(cut).PointerDown(new PointerEventArgs { Button = 0 });
        Assert.Equal("masked", State(cut));
        Toggle(cut).KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("masked", State(cut));
    }

    [Fact]
    public void Escape_hides_a_revealed_value()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Toggle(cut).Click();
        Assert.Equal("revealed", State(cut));
        Root(cut).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("masked", State(cut));
    }

    // ---- timer / countdown ------------------------------------------------------------------

    [Fact]
    public void Revealed_value_hides_again_after_HideAfter()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 120));
        Toggle(cut).Click();
        Assert.Equal("revealed", State(cut));
        cut.WaitForAssertion(() => Assert.Equal("masked", State(cut)), TimeSpan.FromSeconds(5));
        Assert.DoesNotContain(Middle, cut.Markup);
    }

    [Fact]
    public void HideAfter_zero_disables_the_timer_and_the_countdown()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Toggle(cut).Click();
        Assert.Empty(cut.FindAll("[data-slot='key-reveal-countdown']"));
        Thread.Sleep(250);
        Assert.Equal("revealed", State(cut));
    }

    [Fact]
    public void Countdown_runs_for_HideAfter_while_revealed()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 7000));
        Assert.Empty(cut.FindAll("[data-slot='key-reveal-countdown']"));
        Toggle(cut).Click();
        var bar = cut.Find("[data-slot='key-reveal-countdown']");
        Assert.Contains("animation-duration:7000ms", bar.GetAttribute("style"));
        Assert.Equal("true", bar.GetAttribute("aria-hidden"));
        Toggle(cut).Click();
        Assert.Empty(cut.FindAll("[data-slot='key-reveal-countdown']"));
    }

    [Fact]
    public void Manual_hide_cancels_the_pending_timer()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 1000));
        Toggle(cut).Click();
        Toggle(cut).Click();                       // hidden by hand
        Thread.Sleep(500);
        var sinceSecondReveal = System.Diagnostics.Stopwatch.StartNew();
        Toggle(cut).Click();                       // revealed again, new timer
        Thread.Sleep(650);                         // the first timer (1 s from the first click) is over, the second is not
        var state = State(cut);
        // On a stalled runner the second timer may be over as well; then the state says nothing about the first one.
        if (sinceSecondReveal.ElapsedMilliseconds < 950) Assert.Equal("revealed", state);
        cut.WaitForAssertion(() => Assert.Equal("masked", State(cut)), TimeSpan.FromSeconds(5));
    }

    // ---- hold mode --------------------------------------------------------------------------

    [Fact]
    public void Hold_is_the_default_mode()
    {
        var cut = Render();
        Assert.Equal("hold", Root(cut).GetAttribute("data-mode"));
        Assert.Equal("Hold to reveal API key", Toggle(cut).GetAttribute("aria-label"));
    }

    [Fact]
    public void Pointer_hold_reveals_and_release_hides()
    {
        var cut = Render(p => p.Add(c => c.HideAfter, 0));
        Toggle(cut).PointerDown(new PointerEventArgs { Button = 0 });
        Assert.Equal("revealed", State(cut));
        Assert.Equal(Key, Visible(cut));
        Toggle(cut).PointerUp(new PointerEventArgs { Button = 0 });
        Assert.Equal("masked", State(cut));
    }

    [Theory]
    [InlineData("leave")]
    [InlineData("cancel")]
    [InlineData("blur")]
    public void Leaving_cancelling_or_losing_focus_ends_the_hold(string how)
    {
        var cut = Render(p => p.Add(c => c.HideAfter, 0));
        Toggle(cut).PointerDown(new PointerEventArgs { Button = 0 });
        Assert.Equal("revealed", State(cut));
        switch (how)
        {
            case "leave": Toggle(cut).PointerLeave(new PointerEventArgs()); break;
            case "cancel": Toggle(cut).PointerCancel(new PointerEventArgs()); break;
            default: Toggle(cut).Blur(); break;
        }
        Assert.Equal("masked", State(cut));
    }

    [Fact]
    public void Secondary_mouse_buttons_do_not_reveal()
    {
        var cut = Render();
        Toggle(cut).PointerDown(new PointerEventArgs { Button = 2 });
        Assert.Equal("masked", State(cut));
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData(" ")]
    public void Holding_enter_or_space_reveals_and_releasing_hides(string key)
    {
        var cut = Render(p => p.Add(c => c.HideAfter, 0));
        Toggle(cut).KeyDown(new KeyboardEventArgs { Key = key });
        Assert.Equal("revealed", State(cut));
        // auto-repeat while held keeps it revealed
        Toggle(cut).KeyDown(new KeyboardEventArgs { Key = key, Repeat = true });
        Assert.Equal("revealed", State(cut));
        Toggle(cut).KeyUp(new KeyboardEventArgs { Key = key });
        Assert.Equal("masked", State(cut));
    }

    [Fact]
    public void Other_keys_do_not_reveal()
    {
        var cut = Render();
        Toggle(cut).KeyDown(new KeyboardEventArgs { Key = "a" });
        Toggle(cut).KeyDown(new KeyboardEventArgs { Key = "Tab" });
        Assert.Equal("masked", State(cut));
    }

    [Fact]
    public void A_plain_click_does_not_toggle_in_hold_mode()
    {
        var cut = Render();
        Toggle(cut).Click();
        Assert.Equal("masked", State(cut));
    }

    [Fact]
    public void Hold_is_capped_by_HideAfter_even_while_still_held()
    {
        var cut = Render(p => p.Add(c => c.HideAfter, 100));
        Toggle(cut).PointerDown(new PointerEventArgs { Button = 0 });
        Assert.Equal("revealed", State(cut));
        cut.WaitForAssertion(() => Assert.Equal("masked", State(cut)), TimeSpan.FromSeconds(5));
        // releasing afterwards is harmless
        Toggle(cut).PointerUp(new PointerEventArgs { Button = 0 });
        Assert.Equal("masked", State(cut));
    }

    // ---- stagger ----------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 12, 16, 0.0)]
    [InlineData(1, 12, 16, 16.0)]
    [InlineData(11, 12, 16, 176.0)]
    [InlineData(39, 40, 16, 300.0)]     // 16 ms * 39 would be 624 ms: capped so the last character lands at 300 ms
    [InlineData(3, 4, 1000, 300.0)]
    [InlineData(5, 40, 0, 0.0)]         // zero stagger reveals everything at once
    [InlineData(5, 40, -4, 0.0)]
    [InlineData(0, 1, 16, 0.0)]         // a single masked character has nothing to stagger
    [InlineData(0, 0, 16, 0.0)]
    public void Stagger_delay_is_capped_at_300ms_in_total(int index, int count, int stagger, double expected)
        => Assert.Equal(expected, Lumeo.KeyReveal.StaggerDelay(index, count, stagger), 2);

    [Fact]
    public void Revealed_characters_carry_their_stagger_delay()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0).Add(c => c.Stagger, 20));
        Toggle(cut).Click();
        var delays = cut.FindAll(".lumeo-keyreveal-ch-rev").Select(e => e.GetAttribute("style")).ToArray();
        Assert.Equal(12, delays.Length);
        Assert.Equal("animation-delay:0ms", delays[0]);
        Assert.Equal("animation-delay:20ms", delays[1]);
        Assert.Equal("animation-delay:220ms", delays[11]);
        // Always-visible prefix and suffix cells never animate.
        Assert.Equal(19 - 12, cut.FindAll(".lumeo-keyreveal-ch:not(.lumeo-keyreveal-ch-rev)").Count);
    }

    // ---- copy -------------------------------------------------------------------------------

    [Fact]
    public void Copy_sends_the_complete_value_from_csharp_even_while_masked()
    {
        var copied = 0;
        var cut = Render(p => p.Add(c => c.OnCopy, EventCallback.Factory.Create(this, () => copied++)));
        Assert.Equal("masked", State(cut));

        Copy(cut).Click();

        var call = Assert.Single(_module.Invocations, i => i.Identifier == "copyToClipboard");
        Assert.Equal(Key, call.Arguments[0]);
        Assert.Equal(1, copied);
        Assert.Equal("copied", Copy(cut).GetAttribute("data-copy-state"));
        Assert.Equal("Copied", cut.Find("[data-slot='key-reveal-status']").TextContent);
        Assert.Equal("masked", State(cut));                 // copying never reveals
        Assert.DoesNotContain(Middle, cut.Markup);
    }

    [Fact]
    public void Copy_feedback_resets_after_a_moment()
    {
        var cut = Render();
        Copy(cut).Click();
        Assert.Equal("copied", Copy(cut).GetAttribute("data-copy-state"));
        cut.WaitForAssertion(() => Assert.Equal("idle", Copy(cut).GetAttribute("data-copy-state")), TimeSpan.FromSeconds(6));
        Assert.Equal(string.Empty, cut.Find("[data-slot='key-reveal-status']").TextContent);
    }

    [Fact]
    public void Failed_clipboard_write_raises_OnCopyError_and_not_OnCopy()
    {
        _module.SetupVoid("copyToClipboard", _ => true).SetException(new JSException("denied"));
        var copied = false;
        Exception? error = null;
        var cut = Render(p => p
            .Add(c => c.OnCopy, EventCallback.Factory.Create(this, () => copied = true))
            .Add(c => c.OnCopyError, EventCallback.Factory.Create<Exception>(this, e => error = e)));

        Copy(cut).Click();

        Assert.False(copied);
        Assert.IsType<JSException>(error);
        Assert.Equal("failed", Copy(cut).GetAttribute("data-copy-state"));
        Assert.Equal("Copy failed", cut.Find("[data-slot='key-reveal-status']").TextContent);
    }

    [Fact]
    public void Copyable_false_removes_the_copy_button()
    {
        var cut = Render(p => p.Add(c => c.Copyable, false));
        Assert.Empty(cut.FindAll("[data-slot='key-reveal-copy']"));
        Assert.Single(cut.FindAll("[data-slot='key-reveal-toggle']"));
    }

    [Fact]
    public void Copy_button_uses_the_label()
    {
        var cut = Render(p => p.Add(c => c.Label, "Webhook secret"));
        Assert.Equal("Copy Webhook secret", Copy(cut).GetAttribute("aria-label"));
        Assert.Equal("Webhook secret", Root(cut).GetAttribute("aria-label"));
        Assert.Equal("Hold to reveal Webhook secret", Toggle(cut).GetAttribute("aria-label"));
        Assert.Contains("Webhook secret, hidden", cut.Find(".sr-only").TextContent);
    }

    // ---- disabled / value changes -----------------------------------------------------------

    [Fact]
    public void Disabled_masks_the_value_and_disables_both_actions()
    {
        var cut = Render(p => p.Add(c => c.Disabled, true));
        Assert.Equal("true", Root(cut).GetAttribute("data-disabled"));
        Assert.True(Toggle(cut).HasAttribute("disabled"));
        Assert.True(Copy(cut).HasAttribute("disabled"));

        // Even if an event slips through, nothing reveals or copies.
        Toggle(cut).TriggerEvent("onpointerdown", new PointerEventArgs { Button = 0 });
        Toggle(cut).TriggerEvent("onkeydown", new KeyboardEventArgs { Key = "Enter" });
        Copy(cut).TriggerEvent("onclick", new MouseEventArgs());
        Assert.Equal("masked", State(cut));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "copyToClipboard");
    }

    [Fact]
    public void Becoming_disabled_re_masks_a_revealed_value()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Toggle(cut).Click();
        Assert.Equal("revealed", State(cut));
        cut.Render(p => p.Add(c => c.Value, Key).Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0).Add(c => c.Disabled, true));
        Assert.Equal("masked", State(cut));
        Assert.DoesNotContain(Middle, cut.Markup);
    }

    [Fact]
    public void Changing_the_value_while_revealed_masks_the_new_one()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Toggle(cut).Click();
        Assert.Equal("revealed", State(cut));
        cut.Render(p => p.Add(c => c.Value, "zz_NEWSECRETVALUE_end1").Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 0));
        Assert.Equal("masked", State(cut));
        Assert.DoesNotContain("NEWSECRET", cut.Markup);
    }

    // ---- layout parameters / attributes -----------------------------------------------------

    [Fact]
    public void Width_and_radius_are_pixel_parameters()
    {
        var def = Root(Render()).GetAttribute("style")!;
        Assert.Contains("max-width:352px", def);
        Assert.Contains("border-radius:18px", def);

        var custom = Root(Render(p => p.Add(c => c.Width, 240).Add(c => c.Radius, 6))).GetAttribute("style")!;
        Assert.Contains("max-width:240px", custom);
        Assert.Contains("border-radius:6px", custom);

        var unlimited = Root(Render(p => p.Add(c => c.Width, 0).Add(c => c.Radius, -4))).GetAttribute("style")!;
        Assert.DoesNotContain("max-width", unlimited);
        Assert.Contains("border-radius:0px", unlimited);
    }

    [Fact]
    public void Caller_style_is_merged_not_replaced()
    {
        var cut = Render(p => p
            .AddUnmatched("style", "--lumeo-key-reveal-accent: hotpink")
            .AddUnmatched("data-testid", "kr"));
        var style = Root(cut).GetAttribute("style")!;
        Assert.Contains("max-width:352px", style);
        Assert.Contains("--lumeo-key-reveal-accent: hotpink", style);
        Assert.Equal("kr", Root(cut).GetAttribute("data-testid"));
    }

    [Fact]
    public void Class_is_merged_last_and_icon_is_optional()
    {
        var cut = Render(p => p.Add(c => c.Class, "mt-4"));
        Assert.Contains("lumeo-keyreveal", Root(cut).ClassName);
        Assert.Contains("mt-4", Root(cut).ClassName);
        Assert.Single(cut.FindAll("[data-slot='key-reveal-icon']"));

        var noIcon = Render(p => p.Add(c => c.ShowIcon, false));
        Assert.Empty(noIcon.FindAll("[data-slot='key-reveal-icon']"));
    }

    [Fact]
    public void Group_role_and_default_label_are_localised()
    {
        var cut = Render();
        Assert.Equal("group", Root(cut).GetAttribute("role"));
        Assert.Equal("API key", Root(cut).GetAttribute("aria-label"));

        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
            var de = Render();
            Assert.Equal("API-Schlüssel", Root(de).GetAttribute("aria-label"));
            Assert.Contains("Gedrückt", Toggle(de).GetAttribute("aria-label"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    // ---- disposal ---------------------------------------------------------------------------

    [Fact]
    public async Task Disposing_with_a_pending_timer_is_clean()
    {
        var cut = Render(p => p.Add(c => c.Mode, Lumeo.KeyReveal.RevealMode.Toggle).Add(c => c.HideAfter, 60));
        Toggle(cut).Click();
        Copy(cut).Click();
        await cut.Instance.DisposeAsync();
        await Task.Delay(200);   // timers fire into a disposed component: must not throw or re-render
        await cut.Instance.DisposeAsync();   // idempotent
    }
}
