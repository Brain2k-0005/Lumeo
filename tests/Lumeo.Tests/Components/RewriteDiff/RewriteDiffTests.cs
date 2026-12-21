using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.RewriteDiffTests;

public class RewriteDiffTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public RewriteDiffTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private const string Original = "We can meet on Friday to review the design.";
    private const string Suggestion = "We can meet on Thursday to finalize the design.";

    private IRenderedComponent<L.RewriteDiff> Render(
        string? original = Original, string? suggestion = Suggestion,
        Action<ComponentParameterCollectionBuilder<L.RewriteDiff>>? more = null) =>
        _ctx.Render<L.RewriteDiff>(p =>
        {
            p.Add(c => c.Original, original);
            p.Add(c => c.Suggestion, suggestion);
            more?.Invoke(p);
        });

    private static IReadOnlyList<AngleSharp.Dom.IElement> Edits(IRenderedComponent<L.RewriteDiff> cut) =>
        cut.FindAll("[data-slot='rewrite-diff-edit']");

    private static string PaneText(IRenderedComponent<L.RewriteDiff> cut)
    {
        // Visible text of the pane: what the user reads, without the buttons' labels (they are aria only).
        return cut.Find("[data-slot='rewrite-diff-text']").TextContent;
    }

    private static string State(IRenderedComponent<L.RewriteDiff> cut, int i) =>
        cut.FindAll("[data-slot='rewrite-diff-change']")[i].GetAttribute("data-state")!;

    private static Task Key(IRenderedComponent<L.RewriteDiff> cut, int i, string key, bool ctrl = false) =>
        cut.InvokeAsync(() => Edits(cut)[i].KeyDown(new KeyboardEventArgs { Key = key, CtrlKey = ctrl }));

    // --- rendering ---------------------------------------------------------------------------------

    [Fact]
    public void Renders_the_changes_and_the_default_title()
    {
        var cut = Render();
        Assert.Equal(2, Edits(cut).Count);
        Assert.Contains("Suggested edits", cut.Find("[data-slot='rewrite-diff-title']").TextContent);
        Assert.Contains("2 remaining", cut.Find("[data-slot='rewrite-diff-count']").TextContent);
        Assert.Equal("region", cut.Find("[data-slot='rewrite-diff']").GetAttribute("role"));
    }

    [Fact]
    public void Without_text_it_renders_empty_with_no_sample_copy()
    {
        var cut = _ctx.Render<L.RewriteDiff>();
        Assert.Empty(Edits(cut));
        Assert.Equal("", cut.Find("[data-slot='rewrite-diff-text']").TextContent.Trim());
        Assert.Contains("No changes suggested", cut.Find("[data-slot='rewrite-diff-title']").TextContent);
        Assert.Empty(cut.FindAll("[data-slot='rewrite-diff-footer']"));
    }

    [Fact]
    public void Identical_texts_show_no_edits()
    {
        var cut = Render("Same.", "Same.");
        Assert.Empty(Edits(cut));
        Assert.Contains("Same.", PaneText(cut));
        Assert.Contains("No changes suggested", cut.Markup);
    }

    [Fact]
    public void Custom_title_shows_while_pending()
    {
        var cut = Render(more: p => p.Add(c => c.Title, "Review the rewrite"));
        Assert.Contains("Review the rewrite", cut.Find("[data-slot='rewrite-diff-title']").TextContent);
    }

    [Fact]
    public void Pending_change_shows_both_sides()
    {
        var cut = Render();
        var first = cut.FindAll("[data-slot='rewrite-diff-change']")[0];
        Assert.Equal("Friday", first.QuerySelector("del")!.TextContent);
        Assert.Equal("Thursday", first.QuerySelector("ins")!.TextContent);
        Assert.Equal("replace", first.GetAttribute("data-kind"));
    }

    [Fact]
    public void Insert_and_delete_kinds_are_marked()
    {
        var ins = Render("a house", "a big house");
        Assert.Equal("insert", ins.Find("[data-slot='rewrite-diff-change']").GetAttribute("data-kind"));
        var del = Render("a big house", "a house");
        Assert.Equal("delete", del.Find("[data-slot='rewrite-diff-change']").GetAttribute("data-kind"));
    }

    [Fact]
    public void Each_change_announces_replace_x_with_y()
    {
        var cut = Render();
        Assert.Equal("Replace “Friday” with “Thursday”", Edits(cut)[0].GetAttribute("aria-label"));
        Assert.Equal("Replace “review” with “finalize”", Edits(cut)[1].GetAttribute("aria-label"));
    }

    [Fact]
    public void Insert_and_delete_have_their_own_labels()
    {
        Assert.Equal("Insert “big”", Edits(Render("a house", "a big house"))[0].GetAttribute("aria-label"));
        Assert.Equal("Delete “big”", Edits(Render("a big house", "a house"))[0].GetAttribute("aria-label"));
    }

    [Fact]
    public void Visual_words_are_hidden_from_the_accessibility_tree()
    {
        var cut = Render();
        Assert.All(cut.FindAll("del, ins"), e => Assert.Equal("true", e.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void Root_has_the_live_region_and_layout_variables()
    {
        var cut = Render(more: p =>
        {
            p.Add(c => c.FontSize, 20);
            p.Add(c => c.Duration, 120);
            p.Add(c => c.Width, 500);
            p.Add(c => c.Radius, 8);
        });
        var live = cut.Find("[data-slot='rewrite-diff-live']");
        Assert.Equal("polite", live.GetAttribute("aria-live"));
        var style = cut.Find("[data-slot='rewrite-diff']").GetAttribute("style")!;
        Assert.Contains("--lumeo-rewrite-diff-font-size: 20px", style);
        Assert.Contains("--lumeo-rewrite-diff-duration: 120ms", style);
        Assert.Contains("--lumeo-rewrite-diff-width: 500px", style);
        Assert.Contains("--lumeo-rewrite-diff-radius: 8px", style);
    }

    [Fact]
    public void Numbers_are_clamped()
    {
        var cut = Render(more: p =>
        {
            p.Add(c => c.FontSize, 5000);
            p.Add(c => c.Duration, -5);
            p.Add(c => c.Width, 1);
            p.Add(c => c.Radius, 9999);
        });
        var style = cut.Find("[data-slot='rewrite-diff']").GetAttribute("style")!;
        Assert.Contains("--lumeo-rewrite-diff-font-size: 72px", style);
        Assert.Contains("--lumeo-rewrite-diff-duration: 0ms", style);
        Assert.Contains("--lumeo-rewrite-diff-width: 120px", style);
        Assert.Contains("--lumeo-rewrite-diff-radius: 64px", style);
    }

    [Fact]
    public void StrikeThrough_is_a_data_flag()
    {
        Assert.Equal("true", Render().Find("[data-slot='rewrite-diff']").GetAttribute("data-strike"));
        var off = Render(more: p => p.Add(c => c.StrikeThrough, false));
        Assert.Equal("false", off.Find("[data-slot='rewrite-diff']").GetAttribute("data-strike"));
    }

    [Fact]
    public void Class_and_attributes_reach_the_root_and_caller_style_is_kept()
    {
        var cut = Render(more: p =>
        {
            p.Add(c => c.Class, "my-extra");
            p.AddUnmatched("data-test", "x");
            p.AddUnmatched("style", "--lumeo-rewrite-diff-added: hotpink");
        });
        var root = cut.Find("[data-slot='rewrite-diff']");
        Assert.Contains("my-extra", root.GetAttribute("class"));
        Assert.Equal("x", root.GetAttribute("data-test"));
        Assert.Contains("--lumeo-rewrite-diff-added: hotpink", root.GetAttribute("style"));
        Assert.Contains("--lumeo-rewrite-diff-width", root.GetAttribute("style"));
    }

    // --- decisions ---------------------------------------------------------------------------------

    [Fact]
    public void Accept_button_applies_the_suggestion()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        Assert.Equal("accepted", State(cut, 0));
        Assert.Equal("pending", State(cut, 1));
        Assert.Contains("1 remaining", cut.Find("[data-slot='rewrite-diff-count']").TextContent);
    }

    [Fact]
    public void Reject_button_keeps_the_original()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-reject']")[0].Click();
        Assert.Equal("rejected", State(cut, 0));
    }

    [Fact]
    public void Decided_changes_lose_their_buttons()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        Assert.Single(cut.FindAll("[data-slot='rewrite-diff-accept']"));
    }

    [Fact]
    public void Buttons_are_labelled_and_out_of_the_tab_order()
    {
        var cut = Render();
        var accept = cut.FindAll("[data-slot='rewrite-diff-accept']")[0];
        Assert.Equal("Accept change", accept.GetAttribute("aria-label"));
        Assert.Equal("-1", accept.GetAttribute("tabindex"));
        Assert.Equal("Reject change", cut.FindAll("[data-slot='rewrite-diff-reject']")[0].GetAttribute("aria-label"));
    }

    [Fact]
    public void OnChange_reports_text_and_remaining_pending_keeps_original_wording()
    {
        var states = new List<L.RewriteDiff.ReviewState>();
        var cut = Render(more: p => p.Add(c => c.OnChange, EventCallback.Factory.Create<L.RewriteDiff.ReviewState>(this, s => states.Add(s))));
        cut.FindAll("[data-slot='rewrite-diff-accept']")[1].Click();
        var state = Assert.Single(states);
        Assert.Equal(1, state.Remaining);
        Assert.Equal("We can meet on Friday to finalize the design.", state.Text);
    }

    [Fact]
    public void Rejecting_gives_the_original_wording()
    {
        var states = new List<L.RewriteDiff.ReviewState>();
        var cut = Render(more: p => p.Add(c => c.OnChange, EventCallback.Factory.Create<L.RewriteDiff.ReviewState>(this, s => states.Add(s))));
        cut.FindAll("[data-slot='rewrite-diff-reject']")[0].Click();
        Assert.Equal(Original, Assert.Single(states).Text);
    }

    [Fact]
    public void OnComplete_fires_once_with_the_reviewed_text_after_the_last_decision()
    {
        var done = new List<string>();
        var cut = Render(more: p => p.Add(c => c.OnComplete, EventCallback.Factory.Create<string>(this, s => done.Add(s))));
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        Assert.Empty(done);
        cut.FindAll("[data-slot='rewrite-diff-reject']")[0].Click();
        var text = Assert.Single(done);
        Assert.Equal("We can meet on Thursday to review the design.", text);
    }

    [Fact]
    public void Done_state_replaces_title_and_hides_bulk_buttons()
    {
        var cut = Render();
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        Assert.Equal("done", cut.Find("[data-slot='rewrite-diff']").GetAttribute("data-state"));
        Assert.Contains("All edits reviewed", cut.Find("[data-slot='rewrite-diff-title']").TextContent);
        Assert.Empty(cut.FindAll("[data-slot='rewrite-diff-accept-all']"));
        Assert.Empty(cut.FindAll("[data-slot='rewrite-diff-count']"));
        Assert.NotNull(cut.Find("[data-slot='rewrite-diff-undo']"));
    }

    [Fact]
    public void Accept_all_decides_every_pending_change_in_one_step()
    {
        var states = new List<L.RewriteDiff.ReviewState>();
        var done = new List<string>();
        var cut = Render(more: p =>
        {
            p.Add(c => c.OnChange, EventCallback.Factory.Create<L.RewriteDiff.ReviewState>(this, s => states.Add(s)));
            p.Add(c => c.OnComplete, EventCallback.Factory.Create<string>(this, s => done.Add(s)));
        });
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        Assert.Equal(Suggestion, Assert.Single(states).Text);
        Assert.Equal(Suggestion, Assert.Single(done));
        Assert.All(new[] { 0, 1 }, i => Assert.Equal("accepted", State(cut, i)));
    }

    [Fact]
    public void Reject_all_keeps_the_original()
    {
        var done = new List<string>();
        var cut = Render(more: p => p.Add(c => c.OnComplete, EventCallback.Factory.Create<string>(this, s => done.Add(s))));
        cut.Find("[data-slot='rewrite-diff-reject-all']").Click();
        Assert.Equal(Original, Assert.Single(done));
    }

    [Fact]
    public void Accept_all_leaves_earlier_rejections_alone()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-reject']")[0].Click();
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        Assert.Equal("rejected", State(cut, 0));
        Assert.Equal("accepted", State(cut, 1));
    }

    // --- undo --------------------------------------------------------------------------------------

    [Fact]
    public void Undo_is_disabled_until_there_is_a_decision()
    {
        var cut = Render();
        Assert.NotNull(cut.Find("[data-slot='rewrite-diff-undo']").GetAttribute("disabled"));
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        Assert.Null(cut.Find("[data-slot='rewrite-diff-undo']").GetAttribute("disabled"));
    }

    [Fact]
    public void Undo_takes_back_the_last_decision_and_reports_it()
    {
        var states = new List<L.RewriteDiff.ReviewState>();
        var cut = Render(more: p => p.Add(c => c.OnChange, EventCallback.Factory.Create<L.RewriteDiff.ReviewState>(this, s => states.Add(s))));
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("pending", State(cut, 0));
        Assert.Equal(2, states.Count);
        Assert.Equal(2, states[1].Remaining);
        Assert.Equal(Original, states[1].Text);
    }

    [Fact]
    public void Undo_is_a_stack()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        cut.FindAll("[data-slot='rewrite-diff-reject']")[0].Click();
        Assert.Equal("done", cut.Find("[data-slot='rewrite-diff']").GetAttribute("data-state"));
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("accepted", State(cut, 0));
        Assert.Equal("pending", State(cut, 1));
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("pending", State(cut, 0));
        Assert.NotNull(cut.Find("[data-slot='rewrite-diff-undo']").GetAttribute("disabled"));
    }

    [Fact]
    public void One_undo_takes_back_a_whole_accept_all()
    {
        var cut = Render();
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("pending", State(cut, 0));
        Assert.Equal("pending", State(cut, 1));
        Assert.Equal("pending", cut.Find("[data-slot='rewrite-diff']").GetAttribute("data-state"));
    }

    [Fact]
    public void Undo_does_not_fire_OnComplete()
    {
        var done = new List<string>();
        var cut = Render(more: p => p.Add(c => c.OnComplete, EventCallback.Factory.Create<string>(this, s => done.Add(s))));
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Single(done);
    }

    // --- reset -------------------------------------------------------------------------------------

    [Fact]
    public void A_new_suggestion_resets_the_review()
    {
        var cut = Render();
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        cut.Render(p =>
        {
            p.Add(c => c.Original, Original);
            p.Add(c => c.Suggestion, "We can meet on Monday to review the design.");
        });
        Assert.Single(Edits(cut));
        Assert.Equal("pending", State(cut, 0));
        Assert.NotNull(cut.Find("[data-slot='rewrite-diff-undo']").GetAttribute("disabled"));
    }

    [Fact]
    public void A_new_original_resets_the_review()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        cut.Render(p =>
        {
            p.Add(c => c.Original, "We can meet on Tuesday to review the design.");
            p.Add(c => c.Suggestion, Suggestion);
        });
        Assert.All(cut.FindAll("[data-slot='rewrite-diff-change']"), c => Assert.Equal("pending", c.GetAttribute("data-state")));
    }

    [Fact]
    public void Re_rendering_with_the_same_texts_keeps_the_decisions()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        cut.Render(p =>
        {
            p.Add(c => c.Original, Original);
            p.Add(c => c.Suggestion, Suggestion);
            p.Add(c => c.FontSize, 18);
        });
        Assert.Equal("accepted", State(cut, 0));
    }

    // --- keyboard ----------------------------------------------------------------------------------

    [Fact]
    public void Only_one_edit_is_in_the_tab_order()
    {
        var cut = Render();
        Assert.Equal(new[] { "0", "-1" }, Edits(cut).Select(e => e.GetAttribute("tabindex")).ToArray());
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData("a")]
    [InlineData("A")]
    public async Task Accept_keys_accept(string key)
    {
        var cut = Render();
        await Key(cut, 0, key);
        Assert.Equal("accepted", State(cut, 0));
    }

    [Theory]
    [InlineData("Backspace")]
    [InlineData("Delete")]
    [InlineData("r")]
    [InlineData("R")]
    public async Task Reject_keys_reject(string key)
    {
        var cut = Render();
        await Key(cut, 0, key);
        Assert.Equal("rejected", State(cut, 0));
    }

    [Fact]
    public async Task Deciding_moves_the_roving_tab_stop_to_the_next_pending_edit()
    {
        var cut = Render();
        await Key(cut, 0, "Enter");
        Assert.Equal(new[] { "-1", "0" }, Edits(cut).Select(e => e.GetAttribute("tabindex")).ToArray());
    }

    [Fact]
    public async Task Arrow_keys_move_the_roving_tab_stop()
    {
        var cut = Render();
        await Key(cut, 0, "ArrowRight");
        Assert.Equal("0", Edits(cut)[1].GetAttribute("tabindex"));
        await Key(cut, 1, "ArrowLeft");
        Assert.Equal("0", Edits(cut)[0].GetAttribute("tabindex"));
        await Key(cut, 0, "End");
        Assert.Equal("0", Edits(cut)[1].GetAttribute("tabindex"));
        await Key(cut, 1, "Home");
        Assert.Equal("0", Edits(cut)[0].GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Arrows_do_not_run_past_the_ends()
    {
        var cut = Render();
        await Key(cut, 0, "ArrowLeft");
        Assert.Equal("0", Edits(cut)[0].GetAttribute("tabindex"));
        await Key(cut, 1, "ArrowDown");
        Assert.Equal("0", Edits(cut)[1].GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Ctrl_Z_undoes()
    {
        var cut = Render();
        await Key(cut, 0, "Enter");
        await Key(cut, 1, "z", ctrl: true);
        Assert.Equal("pending", State(cut, 0));
    }

    [Fact]
    public async Task Ctrl_Z_with_nothing_to_undo_does_nothing()
    {
        var cut = Render();
        await Key(cut, 0, "z", ctrl: true);
        Assert.Equal("pending", State(cut, 0));
    }

    [Fact]
    public async Task Modifier_chords_do_not_decide()
    {
        var cut = Render();
        await Key(cut, 0, "a", ctrl: true);
        Assert.Equal("pending", State(cut, 0));
    }

    [Fact]
    public async Task Keys_work_on_a_decided_edit_to_change_the_decision()
    {
        var cut = Render();
        await Key(cut, 0, "Enter");
        await Key(cut, 0, "r");
        Assert.Equal("rejected", State(cut, 0));
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("accepted", State(cut, 0));
    }

    [Fact]
    public async Task The_same_decision_twice_is_not_a_new_undo_step()
    {
        var cut = Render();
        await Key(cut, 0, "Enter");
        await Key(cut, 0, "Enter");
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("pending", State(cut, 0));
        Assert.NotNull(cut.Find("[data-slot='rewrite-diff-undo']").GetAttribute("disabled"));
    }

    // --- announcements -----------------------------------------------------------------------------

    [Fact]
    public void Decisions_are_announced_in_the_live_region()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        Assert.Equal("Change accepted. 1 remaining.", cut.Find("[data-slot='rewrite-diff-live']").TextContent);
        cut.FindAll("[data-slot='rewrite-diff-reject']")[0].Click();
        Assert.Equal("Change rejected. 0 remaining.", cut.Find("[data-slot='rewrite-diff-live']").TextContent);
        cut.Find("[data-slot='rewrite-diff-undo']").Click();
        Assert.Equal("Last decision undone. 1 remaining.", cut.Find("[data-slot='rewrite-diff-live']").TextContent);
    }

    [Fact]
    public void Bulk_decisions_are_announced()
    {
        var cut = Render();
        cut.Find("[data-slot='rewrite-diff-accept-all']").Click();
        Assert.Equal("All changes accepted.", cut.Find("[data-slot='rewrite-diff-live']").TextContent);
    }

    [Fact]
    public void A_decided_edit_names_its_state_in_its_label()
    {
        var cut = Render();
        cut.FindAll("[data-slot='rewrite-diff-accept']")[0].Click();
        Assert.Equal("Replace “Friday” with “Thursday”, accepted", Edits(cut)[0].GetAttribute("aria-label"));
    }

    // --- public API --------------------------------------------------------------------------------

    [Fact]
    public async Task Public_methods_drive_the_review()
    {
        var cut = Render();
        var rd = cut.Instance;
        Assert.Equal(2, rd.Remaining);
        await cut.InvokeAsync(() => rd.AcceptAllAsync());
        Assert.Equal(0, rd.Remaining);
        Assert.Equal(Suggestion, rd.Text);
        await cut.InvokeAsync(() => rd.UndoAsync());
        Assert.Equal(Original, rd.Text);
        await cut.InvokeAsync(() => rd.RejectAllAsync());
        Assert.Equal(Original, rd.Text);
        Assert.Equal(0, rd.Remaining);
    }

    [Fact]
    public async Task Undo_with_nothing_to_undo_is_a_no_op()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.UndoAsync());
        Assert.Equal(2, cut.Instance.Remaining);
    }

    [Fact]
    public async Task Disposal_is_clean()
    {
        var cut = Render();
        await cut.InvokeAsync(async () => await ((IAsyncDisposable)cut.Instance).DisposeAsync());
    }

    [Fact]
    public void Newlines_are_kept_in_the_text_text()
    {
        var cut = Render("one\ntwo", "one\nthree");
        Assert.Contains("one\n", PaneText(cut));
    }
}
