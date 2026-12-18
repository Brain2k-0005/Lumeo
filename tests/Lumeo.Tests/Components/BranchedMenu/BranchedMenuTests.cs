using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.BranchedMenuTests;

public class BranchedMenuGeometryTests
{
    [Fact]
    public void Branch_starts_on_the_trunk_one_radius_above_the_row_centre()
    {
        Assert.Equal("M 14 8 Q 14 18 24 18 H 32", L.BranchedMenuGeometry.Branch(14, 18, 10, 32));
    }

    [Fact]
    public void Trace_runs_down_the_trunk_then_curves_to_the_same_end()
    {
        Assert.Equal("M 14 0 V 44 Q 14 54 24 54 H 32", L.BranchedMenuGeometry.Trace(14, 0, 54, 10, 32));
    }

    [Fact]
    public void Trunk_is_a_vertical_line()
    {
        Assert.Equal("M 14 18 V 36", L.BranchedMenuGeometry.Trunk(14, 18, 36));
    }

    [Fact]
    public void Numbers_are_invariant_and_rounded()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("M 14 7.5 Q 14 17.5 24 17.5 H 32.25", L.BranchedMenuGeometry.Branch(14, 17.5, 10, 32.254));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Theory]
    [InlineData(10, 36, 14, 32, 10)]
    [InlineData(40, 36, 14, 32, 18)]   // half a row
    [InlineData(40, 36, 14, 20, 6)]    // room before the end
    [InlineData(-3, 36, 14, 32, 0)]
    public void Radius_is_limited_to_what_fits(double radius, double row, double trunk, double endX, double expected)
    {
        Assert.Equal(expected, L.BranchedMenuGeometry.Radius(radius, row, trunk, endX));
    }

    [Fact]
    public void Branch_ends_just_before_the_indent()
    {
        Assert.Equal(32, L.BranchedMenuGeometry.EndX(40, 14));
        Assert.Equal(16, L.BranchedMenuGeometry.EndX(10, 14)); // never left of the trunk
    }

    [Fact]
    public void Branch_stays_inside_its_row_and_right_of_the_trunk()
    {
        const double row = 36, trunk = 14;
        for (var j = 0; j < 5; j++)
        {
            var cy = j * row + row / 2;
            var end = L.BranchedMenuGeometry.EndX(40, trunk);
            var r = L.BranchedMenuGeometry.Radius(10, row, trunk, end);
            Assert.True(cy - r >= j * row);
            Assert.True(trunk + r <= end);
        }
    }

    [Fact]
    public void Trace_length_grows_with_depth()
    {
        var shallow = L.BranchedMenuGeometry.TraceLength(14, 0, 18, 10, 32);
        var deep = L.BranchedMenuGeometry.TraceLength(14, 0, 90, 10, 32);
        Assert.True(deep > shallow);
        Assert.Equal(72, deep - shallow, 6);
    }
}

public class BranchedMenuTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public BranchedMenuTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly IReadOnlyList<L.BranchedMenuItem> Sample = new[]
    {
        new L.BranchedMenuItem(null, "Library", null, new[]
        {
            new L.BranchedMenuItem("recent", "Recent"),
            new L.BranchedMenuItem("starred", "Starred"),
            new L.BranchedMenuItem("shared", "Shared"),
        }),
        new L.BranchedMenuItem(null, "Studio", null, new[]
        {
            new L.BranchedMenuItem("drafts", "Drafts"),
            new L.BranchedMenuItem("published", "Published"),
        }),
        new L.BranchedMenuItem("settings", "Settings"),
    };

    private IRenderedComponent<L.BranchedMenu> Render(Action<ComponentParameterCollectionBuilder<L.BranchedMenu>>? more = null) =>
        _ctx.Render<L.BranchedMenu>(p =>
        {
            p.Add(c => c.Items, Sample);
            more?.Invoke(p);
        });

    private static AngleSharp.Dom.IElement Trigger(IRenderedComponent<L.BranchedMenu> cut, string label) =>
        cut.FindAll("[data-slot='branched-menu-trigger']").First(b => b.TextContent.Trim() == label);

    private static AngleSharp.Dom.IElement Item(IRenderedComponent<L.BranchedMenu> cut, string label) =>
        cut.FindAll("[data-slot='branched-menu-item']").First(b => b.TextContent.Trim() == label);

    private static bool IsOpen(IRenderedComponent<L.BranchedMenu> cut, string label) =>
        Trigger(cut, label).GetAttribute("aria-expanded") == "true";

    private static Task Key(IRenderedComponent<L.BranchedMenu> cut, string key) =>
        cut.InvokeAsync(() => cut.Find("[data-slot='branched-menu']").KeyDown(new KeyboardEventArgs { Key = key }));

    private static Task Focus(IRenderedComponent<L.BranchedMenu> cut, AngleSharp.Dom.IElement el) =>
        cut.InvokeAsync(() => el.Focus());

    // --- structure ---------------------------------------------------------------------------------

    [Fact]
    public void Without_items_it_renders_an_empty_nav_with_no_sample_entries()
    {
        var cut = _ctx.Render<L.BranchedMenu>();
        Assert.Equal("NAV", cut.Find("[data-slot='branched-menu']").TagName);
        Assert.Empty(cut.FindAll("button"));
    }

    [Fact]
    public void Is_a_labelled_nav_landmark()
    {
        var cut = Render();
        Assert.Equal("Menu", cut.Find("nav").GetAttribute("aria-label"));
        var named = Render(p => p.Add(c => c.AriaLabel, "Sections"));
        Assert.Equal("Sections", named.Find("nav").GetAttribute("aria-label"));
    }

    [Fact]
    public void Sections_are_buttons_with_aria_expanded_and_aria_controls()
    {
        var cut = Render();
        var library = Trigger(cut, "Library");
        Assert.Equal("true", library.GetAttribute("aria-expanded"));
        var panel = cut.Find("#" + library.GetAttribute("aria-controls"));
        Assert.Equal("group", panel.GetAttribute("role"));
        Assert.Equal(library.Id, panel.GetAttribute("aria-labelledby"));
        Assert.Equal("false", Trigger(cut, "Studio").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void A_top_level_leaf_is_an_item_not_a_section()
    {
        var cut = Render();
        Assert.Equal(2, cut.FindAll("[data-slot='branched-menu-trigger']").Count);
        Assert.Null(Item(cut, "Settings").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Children_render_for_every_section_even_when_folded()
    {
        var cut = Render();
        Assert.Equal(5, cut.FindAll("[data-slot='branched-menu-child']").Count);
        Assert.Equal("false", cut.Find("#" + Trigger(cut, "Studio").GetAttribute("aria-controls")).GetAttribute("data-open"));
    }

    [Fact]
    public void An_empty_children_list_makes_a_leaf()
    {
        var cut = _ctx.Render<L.BranchedMenu>(p => p.Add(c => c.Items, new[] { new L.BranchedMenuItem("a", "Alpha", null, Array.Empty<L.BranchedMenuItem>()) }));
        Assert.Empty(cut.FindAll("[data-slot='branched-menu-trigger']"));
        Assert.Single(cut.FindAll("[data-slot='branched-menu-item']"));
    }

    [Fact]
    public void Grandchildren_are_not_shown()
    {
        var items = new[]
        {
            new L.BranchedMenuItem(null, "Top", null, new[]
            {
                new L.BranchedMenuItem("kid", "Kid", null, new[] { new L.BranchedMenuItem("deep", "Deep") }),
            }),
        };
        var cut = _ctx.Render<L.BranchedMenu>(p => p.Add(c => c.Items, items));
        Assert.DoesNotContain("Deep", cut.Markup);
    }

    [Fact]
    public void Icons_render_hidden_from_assistive_tech()
    {
        var items = new[] { new L.BranchedMenuItem("a", "Alpha", b => b.AddMarkupContent(0, "<svg data-test-icon></svg>")) };
        var cut = _ctx.Render<L.BranchedMenu>(p => p.Add(c => c.Items, items));
        Assert.Equal("true", cut.Find("[data-slot='branched-menu-icon']").GetAttribute("aria-hidden"));
        Assert.NotNull(cut.Find("[data-test-icon]"));
    }

    [Fact]
    public void Class_and_attributes_reach_the_nav()
    {
        var cut = Render(p =>
        {
            p.Add(c => c.Class, "mine");
            p.AddUnmatched("data-x", "1");
            p.AddUnmatched("style", "--lumeo-branched-menu-accent: tomato");
        });
        var nav = cut.Find("nav");
        Assert.Contains("mine", nav.GetAttribute("class"));
        Assert.Equal("1", nav.GetAttribute("data-x"));
        Assert.Contains("--lumeo-branched-menu-accent: tomato", nav.GetAttribute("style"));
        Assert.Contains("--lumeo-branched-menu-width: 240px", nav.GetAttribute("style"));
    }

    // --- open state --------------------------------------------------------------------------------

    [Fact]
    public void The_first_section_is_open_by_default()
    {
        var cut = Render();
        Assert.True(IsOpen(cut, "Library"));
        Assert.False(IsOpen(cut, "Studio"));
    }

    [Fact]
    public void DefaultOpen_accepts_a_list()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, new[] { 0, 1 }));
        Assert.True(IsOpen(cut, "Library"));
        Assert.True(IsOpen(cut, "Studio"));
    }

    [Fact]
    public void DefaultOpen_empty_opens_none()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, Array.Empty<int>()));
        Assert.False(IsOpen(cut, "Library"));
        Assert.False(IsOpen(cut, "Studio"));
    }

    [Fact]
    public void DefaultOpenIndex_picks_one_and_minus_one_none()
    {
        Assert.True(IsOpen(Render(p => p.Add(c => c.DefaultOpenIndex, 1)), "Studio"));
        var none = Render(p => p.Add(c => c.DefaultOpenIndex, -1));
        Assert.False(IsOpen(none, "Library"));
        Assert.False(IsOpen(none, "Studio"));
    }

    [Fact]
    public void DefaultOpen_ignores_out_of_range_indexes_and_leaves()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, new[] { 9, -4, 2 }));
        Assert.False(IsOpen(cut, "Library"));
        Assert.False(IsOpen(cut, "Studio"));
    }

    [Fact]
    public void Clicking_a_section_folds_and_unfolds_it()
    {
        var cut = Render();
        Trigger(cut, "Library").Click();
        Assert.False(IsOpen(cut, "Library"));
        Assert.Equal("false", cut.Find("#" + Trigger(cut, "Library").GetAttribute("aria-controls")).GetAttribute("data-open"));
        Trigger(cut, "Library").Click();
        Assert.True(IsOpen(cut, "Library"));
    }

    [Fact]
    public void Sections_fold_independently()
    {
        var cut = Render();
        Trigger(cut, "Studio").Click();
        Assert.True(IsOpen(cut, "Library"));
        Assert.True(IsOpen(cut, "Studio"));
    }

    [Fact]
    public void OnToggle_reports_index_and_state()
    {
        var calls = new List<L.BranchedMenu.ToggleArgs>();
        var cut = Render(p => p.Add(c => c.OnToggle, EventCallback.Factory.Create<L.BranchedMenu.ToggleArgs>(this, a => calls.Add(a))));
        Trigger(cut, "Studio").Click();
        Trigger(cut, "Library").Click();
        Assert.Equal(new[] { new L.BranchedMenu.ToggleArgs(1, true), new L.BranchedMenu.ToggleArgs(0, false) }, calls);
    }

    [Fact]
    public void Folding_does_not_select()
    {
        var picked = new List<L.BranchedMenu.SelectArgs>();
        var cut = Render(p => p.Add(c => c.OnSelect, EventCallback.Factory.Create<L.BranchedMenu.SelectArgs>(this, a => picked.Add(a))));
        Trigger(cut, "Studio").Click();
        Assert.Empty(picked);
    }

    // --- selection ---------------------------------------------------------------------------------

    [Fact]
    public void With_nothing_given_the_first_child_of_the_open_section_is_current()
    {
        var cut = Render();
        Assert.Equal("true", Item(cut, "Recent").GetAttribute("aria-current"));
        Assert.Null(Item(cut, "Starred").GetAttribute("aria-current"));
    }

    [Fact]
    public void With_all_closed_nothing_is_current_by_default()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, Array.Empty<int>()));
        Assert.Empty(cut.FindAll("[aria-current]"));
    }

    [Fact]
    public void DefaultActive_selects_that_value_and_marks_its_section()
    {
        var cut = Render(p =>
        {
            p.Add(c => c.DefaultActive, "published");
            p.Add(c => c.DefaultOpen, new[] { 1 });
        });
        Assert.Equal("true", Item(cut, "Published").GetAttribute("aria-current"));
        var studio = cut.FindAll("[data-slot='branched-menu-section']")[1];
        Assert.Equal("true", studio.GetAttribute("data-has-active"));
        Assert.Equal("false", cut.FindAll("[data-slot='branched-menu-section']")[0].GetAttribute("data-has-active"));
    }

    [Fact]
    public void Clicking_a_child_selects_it_and_reports_value_and_item()
    {
        var picked = new List<L.BranchedMenu.SelectArgs>();
        var changed = new List<string?>();
        var cut = Render(p =>
        {
            p.Add(c => c.OnSelect, EventCallback.Factory.Create<L.BranchedMenu.SelectArgs>(this, a => picked.Add(a)));
            p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<string?>(this, v => changed.Add(v)));
        });
        Item(cut, "Starred").Click();
        Assert.Equal("true", Item(cut, "Starred").GetAttribute("aria-current"));
        Assert.Null(Item(cut, "Recent").GetAttribute("aria-current"));
        var call = Assert.Single(picked);
        Assert.Equal("starred", call.Value);
        Assert.Equal("Starred", call.Item.Label);
        Assert.Equal(new[] { "starred" }, changed);
    }

    [Fact]
    public void Reselecting_fires_OnSelect_but_not_ActiveChanged()
    {
        var picked = 0;
        var changed = 0;
        var cut = Render(p =>
        {
            p.Add(c => c.OnSelect, EventCallback.Factory.Create<L.BranchedMenu.SelectArgs>(this, _ => picked++));
            p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<string?>(this, _ => changed++));
        });
        Item(cut, "Starred").Click();
        Item(cut, "Starred").Click();
        Assert.Equal(2, picked);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void A_top_level_leaf_selects_by_its_value()
    {
        var picked = new List<string>();
        var cut = Render(p => p.Add(c => c.OnSelect, EventCallback.Factory.Create<L.BranchedMenu.SelectArgs>(this, a => picked.Add(a.Value))));
        Item(cut, "Settings").Click();
        Assert.Equal(new[] { "settings" }, picked);
        Assert.Equal("true", Item(cut, "Settings").GetAttribute("aria-current"));
        Assert.Null(Item(cut, "Recent").GetAttribute("aria-current"));
    }

    [Fact]
    public void An_item_without_a_value_reports_its_label()
    {
        var picked = new List<string>();
        var items = new[] { new L.BranchedMenuItem(null, "Plain") };
        var cut = _ctx.Render<L.BranchedMenu>(p =>
        {
            p.Add(c => c.Items, items);
            p.Add(c => c.OnSelect, EventCallback.Factory.Create<L.BranchedMenu.SelectArgs>(this, a => picked.Add(a.Value)));
        });
        cut.Find("[data-slot='branched-menu-item']").Click();
        Assert.Equal(new[] { "Plain" }, picked);
    }

    [Fact]
    public void Active_parameter_controls_the_selection()
    {
        var cut = Render(p => p.Add(c => c.Active, "shared"));
        Assert.Equal("true", Item(cut, "Shared").GetAttribute("aria-current"));
        cut.Render(p =>
        {
            p.Add(c => c.Items, Sample);
            p.Add(c => c.Active, "drafts");
        });
        Assert.Equal("true", Item(cut, "Drafts").GetAttribute("aria-current"));
        Assert.Null(Item(cut, "Shared").GetAttribute("aria-current"));
    }

    [Fact]
    public void An_unknown_active_value_marks_nothing()
    {
        var cut = Render(p => p.Add(c => c.Active, "nope"));
        Assert.Empty(cut.FindAll("[aria-current]"));
    }

    [Fact]
    public void Items_arriving_later_still_get_their_defaults()
    {
        var cut = _ctx.Render<L.BranchedMenu>();
        cut.Render(p => p.Add(c => c.Items, Sample));
        Assert.True(IsOpen(cut, "Library"));
        Assert.Equal("true", Item(cut, "Recent").GetAttribute("aria-current"));
    }

    // --- accent line geometry ----------------------------------------------------------------------

    [Fact]
    public void An_accent_path_exists_in_the_panel_of_the_active_section_only()
    {
        var cut = Render(p => p.Add(c => c.Active, "starred"));
        var panels = cut.FindAll("[data-slot='branched-menu-panel']");
        Assert.Single(panels[0].QuerySelectorAll(".lumeo-bm-accent"));
        Assert.Empty(panels[1].QuerySelectorAll(".lumeo-bm-accent"));
    }

    [Fact]
    public void The_accent_path_ends_at_the_active_row()
    {
        // row 36, trunk 14, radius 10, indent 40 -> branch end x = 32; "starred" is the second child.
        var cut = Render(p => p.Add(c => c.Active, "starred"));
        var panel = cut.FindAll("[data-slot='branched-menu-panel']")[0];
        var d = panel.QuerySelector(".lumeo-bm-accent")!.GetAttribute("d");
        Assert.Equal("M 14 0 V 44 Q 14 54 24 54 H 32", d);
    }

    [Fact]
    public void The_accent_branch_leaves_the_trunk_in_the_header_too()
    {
        var cut = Render(p => p.Add(c => c.Active, "starred"));
        var head = cut.FindAll("[data-slot='branched-menu-head']")[0];
        Assert.Equal("M 14 18 V 36", head.QuerySelector(".lumeo-bm-accent")!.GetAttribute("d"));
    }

    [Fact]
    public void Each_child_has_a_branch_and_an_end_marker()
    {
        var cut = Render();
        var panel = cut.FindAll("[data-slot='branched-menu-panel']")[0];
        Assert.Equal(3, panel.QuerySelectorAll(".lumeo-bm-branch").Length);
        Assert.Equal(3, panel.QuerySelectorAll(".lumeo-bm-end").Length);
    }

    [Fact]
    public void Geometry_follows_the_parameters()
    {
        var cut = Render(p =>
        {
            p.Add(c => c.Active, "recent");
            p.Add(c => c.RowHeight, 40);
            p.Add(c => c.Trunk, 20);
            p.Add(c => c.Indent, 60);
            p.Add(c => c.Radius, 8);
        });
        var panel = cut.FindAll("[data-slot='branched-menu-panel']")[0];
        // end x = 60 - 8 = 52; first row centre = 20; curve starts at 12.
        Assert.Equal("M 20 0 V 12 Q 20 20 28 20 H 52", panel.QuerySelector(".lumeo-bm-accent")!.GetAttribute("d"));
    }

    [Fact]
    public void Radius_is_limited_to_half_a_row()
    {
        var cut = Render(p =>
        {
            p.Add(c => c.Active, "recent");
            p.Add(c => c.Radius, 48);
        });
        var d = cut.FindAll("[data-slot='branched-menu-panel']")[0].QuerySelector(".lumeo-bm-accent")!.GetAttribute("d")!;
        Assert.Equal("M 14 0 V 0 Q 14 18 32 18 H 32", d);
    }

    [Fact]
    public void Trunk_stops_at_the_last_branch_of_the_last_open_section()
    {
        var items = new[] { new L.BranchedMenuItem(null, "Only", null, new[] { new L.BranchedMenuItem("a", "A"), new L.BranchedMenuItem("b", "B") }) };
        var cut = _ctx.Render<L.BranchedMenu>(p => p.Add(c => c.Items, items));
        var trunk = cut.Find("[data-slot='branched-menu-panel'] .lumeo-bm-trunk").GetAttribute("d");
        Assert.Equal("M 14 0 V 44", trunk); // second row centre 54 minus the 10px curve
    }

    [Fact]
    public void Trunk_runs_to_the_bottom_of_a_section_that_is_not_the_last()
    {
        var cut = Render();
        var trunk = cut.FindAll("[data-slot='branched-menu-panel']")[0].QuerySelector(".lumeo-bm-trunk")!.GetAttribute("d");
        Assert.Equal("M 14 0 V 108", trunk);
    }

    [Fact]
    public void Accent_paths_are_replaced_on_every_selection_so_the_draw_replays()
    {
        var cut = Render();
        Item(cut, "Starred").Click();
        var first = cut.FindAll("[data-slot='branched-menu-panel']")[0].QuerySelector(".lumeo-bm-accent")!.GetAttribute("d");
        Item(cut, "Shared").Click();
        var second = cut.FindAll("[data-slot='branched-menu-panel']")[0].QuerySelector(".lumeo-bm-accent")!.GetAttribute("d");
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Draw_duration_is_split_between_header_and_panel_and_zero_is_instant()
    {
        var cut = Render(p =>
        {
            p.Add(c => c.Active, "shared");
            p.Add(c => c.DrawDuration, 600);
        });
        var head = cut.FindAll("[data-slot='branched-menu-head']")[0].QuerySelector(".lumeo-bm-accent")!.GetAttribute("style")!;
        var panel = cut.FindAll("[data-slot='branched-menu-panel']")[0].QuerySelector(".lumeo-bm-accent")!.GetAttribute("style")!;
        var firstMs = int.Parse(System.Text.RegularExpressions.Regex.Match(head, @"animation-duration:\s*(\d+)ms").Groups[1].Value);
        var secondMs = int.Parse(System.Text.RegularExpressions.Regex.Match(panel, @"animation-duration:\s*(\d+)ms").Groups[1].Value);
        var delay = int.Parse(System.Text.RegularExpressions.Regex.Match(panel, @"animation-delay:\s*(\d+)ms").Groups[1].Value);
        Assert.Equal(600, firstMs + secondMs);
        Assert.Equal(firstMs, delay);

        var instant = Render(p =>
        {
            p.Add(c => c.Active, "shared");
            p.Add(c => c.DrawDuration, 0);
        });
        Assert.Contains("animation-duration: 0ms", instant.FindAll("[data-slot='branched-menu-panel']")[0].QuerySelector(".lumeo-bm-accent")!.GetAttribute("style"));
    }

    [Fact]
    public void A_top_level_leaf_has_a_stub_and_an_accent_stub_when_active()
    {
        var cut = Render(p => p.Add(c => c.Active, "settings"));
        var head = cut.FindAll("[data-slot='branched-menu-head']")[2];
        Assert.Single(head.QuerySelectorAll(".lumeo-bm-branch"));
        Assert.Equal("M 14 18 H 26", head.QuerySelector(".lumeo-bm-accent")!.GetAttribute("d"));
    }

    [Fact]
    public void The_trunk_stops_at_the_marker_of_a_last_closed_section()
    {
        var items = new[]
        {
            new L.BranchedMenuItem("x", "X"),
            new L.BranchedMenuItem(null, "Last", null, new[] { new L.BranchedMenuItem("y", "Y") }),
        };
        var cut = _ctx.Render<L.BranchedMenu>(p =>
        {
            p.Add(c => c.Items, items);
            p.Add(c => c.DefaultOpen, Array.Empty<int>());
        });
        var heads = cut.FindAll("[data-slot='branched-menu-head']");
        Assert.Equal("M 14 0 V 18", heads[1].QuerySelector(".lumeo-bm-trunk")!.GetAttribute("d"));
        Assert.Equal("M 14 18 V 36", heads[0].QuerySelector(".lumeo-bm-trunk")!.GetAttribute("d"));
    }

    [Fact]
    public void Style_variables_carry_the_sizes_clamped()
    {
        var cut = Render(p =>
        {
            p.Add(c => c.Width, 5);
            p.Add(c => c.RowHeight, 1);
            p.Add(c => c.FontSize, 99);
            p.Add(c => c.LineWidth, 40);
            p.Add(c => c.FoldDuration, -1);
        });
        var style = cut.Find("nav").GetAttribute("style")!;
        Assert.Contains("--lumeo-branched-menu-width: 120px", style);
        Assert.Contains("--lumeo-branched-menu-row: 20px", style);
        Assert.Contains("--lumeo-branched-menu-font-size: 28px", style);
        Assert.Contains("--lumeo-branched-menu-line-width: 6px", style);
        Assert.Contains("--lumeo-branched-menu-fold: 0ms", style);
    }

    [Fact]
    public void Rows_have_the_row_height()
    {
        var cut = Render(p => p.Add(c => c.RowHeight, 44));
        Assert.Contains("height: 44px", cut.Find("[data-slot='branched-menu-child']").GetAttribute("style"));
        Assert.Contains("height: 44px", cut.Find("[data-slot='branched-menu-head']").GetAttribute("style"));
    }

    // --- keyboard ----------------------------------------------------------------------------------

    [Fact]
    public void One_button_is_in_the_tab_order_and_it_is_the_active_one()
    {
        var cut = Render(p => p.Add(c => c.Active, "starred"));
        var stops = cut.FindAll("button[tabindex='0']");
        Assert.Single(stops);
        Assert.Equal("Starred", stops[0].TextContent.Trim());
    }

    [Fact]
    public void Without_a_visible_active_the_first_button_is_the_tab_stop()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, Array.Empty<int>()));
        var stops = cut.FindAll("button[tabindex='0']");
        Assert.Single(stops);
        Assert.Equal("Library", stops[0].TextContent.Trim());
    }

    [Fact]
    public async Task Arrow_down_and_up_move_through_the_visible_rows()
    {
        var cut = Render();
        await Focus(cut, Trigger(cut, "Library"));
        await Key(cut, "ArrowDown");
        Assert.Equal("0", Item(cut, "Recent").GetAttribute("tabindex"));
        // fire the focus the browser would raise
        await Focus(cut, Item(cut, "Recent"));
        await Key(cut, "ArrowDown");
        await Focus(cut, Item(cut, "Starred"));
        await Key(cut, "ArrowUp");
        Assert.Equal("0", Item(cut, "Recent").GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Folded_children_are_skipped_by_the_arrows()
    {
        var cut = Render(p => p.Add(c => c.DefaultOpen, Array.Empty<int>()));
        await Focus(cut, Trigger(cut, "Library"));
        await Key(cut, "ArrowDown");
        Assert.Equal("0", Trigger(cut, "Studio").GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Home_and_End_jump_to_the_ends()
    {
        var cut = Render();
        await Focus(cut, Item(cut, "Recent"));
        await Key(cut, "End");
        Assert.Equal("0", Item(cut, "Settings").GetAttribute("tabindex"));
        await Focus(cut, Item(cut, "Settings"));
        await Key(cut, "Home");
        Assert.Equal("0", Trigger(cut, "Library").GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Arrows_stop_at_the_ends()
    {
        var cut = Render();
        await Focus(cut, Trigger(cut, "Library"));
        await Key(cut, "ArrowUp");
        Assert.Equal("0", Trigger(cut, "Library").GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Arrow_right_opens_a_closed_section_and_then_enters_it()
    {
        var cut = Render();
        await Focus(cut, Trigger(cut, "Studio"));
        await Key(cut, "ArrowRight");
        Assert.True(IsOpen(cut, "Studio"));
        await Key(cut, "ArrowRight");
        Assert.Equal("0", Item(cut, "Drafts").GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Arrow_left_folds_an_open_section_and_from_a_child_goes_to_its_header()
    {
        var cut = Render();
        await Focus(cut, Item(cut, "Starred"));
        await Key(cut, "ArrowLeft");
        Assert.Equal("0", Trigger(cut, "Library").GetAttribute("tabindex"));
        await Focus(cut, Trigger(cut, "Library"));
        await Key(cut, "ArrowLeft");
        Assert.False(IsOpen(cut, "Library"));
    }

    [Fact]
    public async Task Modifier_chords_do_not_navigate()
    {
        var cut = Render();
        await Focus(cut, Trigger(cut, "Library"));
        await cut.InvokeAsync(() => cut.Find("nav").KeyDown(new KeyboardEventArgs { Key = "End", CtrlKey = true }));
        Assert.Equal("0", Trigger(cut, "Library").GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Keys_before_any_focus_do_nothing()
    {
        var cut = Render();
        await Key(cut, "ArrowDown");
        Assert.NotNull(cut.Find("nav"));
    }

    // --- lifecycle ---------------------------------------------------------------------------------

    [Fact]
    public async Task Disposal_is_clean()
    {
        var cut = Render();
        await cut.InvokeAsync(async () => await ((IAsyncDisposable)cut.Instance).DisposeAsync());
    }

    [Fact]
    public void Item_value_falls_back_to_the_label()
    {
        Assert.Equal("Plain", new L.BranchedMenuItem(null, "Plain").EffectiveValue);
        Assert.Equal("Plain", new L.BranchedMenuItem("", "Plain").EffectiveValue);
        Assert.Equal("v", new L.BranchedMenuItem("v", "Plain").EffectiveValue);
        Assert.False(new L.BranchedMenuItem("v", "x").IsSection);
        Assert.True(new L.BranchedMenuItem(null, "x", null, Sample).IsSection);
    }
}
