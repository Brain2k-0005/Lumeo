using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.OrgChartTests;

using Node = L.OrgNode<string>;

public class OrgChartTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public OrgChartTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    // CEO -> (CTO -> (Dev, Ops), CFO)
    private static Node Tree(bool ctoCollapsed = false) =>
        new("CEO", new[]
        {
            new Node("CTO", new[] { new Node("Dev"), new Node("Ops") }, ctoCollapsed),
            new Node("CFO"),
        });

    private IRenderedComponent<L.OrgChart<string>> Render(
        Node? root, Action<ComponentParameterCollectionBuilder<L.OrgChart<string>>>? more = null) =>
        _ctx.Render<L.OrgChart<string>>(p =>
        {
            p.Add(c => c.Root, root);
            more?.Invoke(p);
        });

    private static List<string> CardTexts(IRenderedComponent<L.OrgChart<string>> cut) =>
        cut.FindAll("[data-slot='org-card']").Select(c => c.TextContent.Trim()).ToList();

    private static AngleSharp.Dom.IElement NodeOf(IRenderedComponent<L.OrgChart<string>> cut, string text) =>
        cut.FindAll("[data-slot='org-node']").First(n => n.TextContent.Trim() == text);

    [Fact]
    public void Renders_The_Hierarchy_In_Depth_First_Order()
    {
        var cut = Render(Tree());
        Assert.Equal(new[] { "CEO", "CTO", "Dev", "Ops", "CFO" }, CardTexts(cut));
        Assert.Equal("tree", cut.Find("[data-slot='org-tree']").GetAttribute("role"));
        Assert.Equal(2, cut.FindAll("[role='group']").Count); // CEO's children, CTO's children
    }

    [Fact]
    public void Null_Root_Renders_An_Empty_Chart()
    {
        var cut = Render(null);
        Assert.Empty(cut.FindAll("[data-slot='org-node']"));
        Assert.NotNull(cut.Find("[data-slot='org-chart']"));
    }

    [Fact]
    public void Treeitems_Carry_Level_Position_And_Expanded_State()
    {
        var cut = Render(Tree());
        var ceo = NodeOf(cut, "CEO");
        Assert.Equal("treeitem", ceo.GetAttribute("role"));
        Assert.Equal("1", ceo.GetAttribute("aria-level"));
        Assert.Equal("true", ceo.GetAttribute("aria-expanded"));
        var ops = NodeOf(cut, "Ops");
        Assert.Equal("3", ops.GetAttribute("aria-level"));
        Assert.Equal("2", ops.GetAttribute("aria-posinset"));
        Assert.Equal("2", ops.GetAttribute("aria-setsize"));
        Assert.Null(ops.GetAttribute("aria-expanded")); // leaf
    }

    [Fact]
    public void Orientation_Defaults_To_Vertical_And_Switches_To_Horizontal()
    {
        Assert.Equal("vertical", Render(Tree()).Find("[data-slot='org-chart']").GetAttribute("data-orientation"));
        var h = Render(Tree(), p => p.Add(c => c.Orientation, Orientation.Horizontal));
        Assert.Equal("horizontal", h.Find("[data-slot='org-chart']").GetAttribute("data-orientation"));
        Assert.Equal("horizontal", h.Find("[data-slot='org-tree']").GetAttribute("aria-orientation"));
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Land_On_Root()
    {
        var cut = Render(Tree(), p => p.Add(c => c.Class, "max-w-xl").AddUnmatched("data-x", "1"));
        var root = cut.Find("[data-slot='org-chart']");
        Assert.Contains("max-w-xl", root.ClassName);
        Assert.Contains("overflow-auto", root.ClassName);
        Assert.Equal("1", root.GetAttribute("data-x"));
    }

    [Fact]
    public void Default_Card_Shows_ToString_And_ItemTemplate_Replaces_It()
    {
        var cut = Render(Tree(), p => p.Add(c => c.ItemTemplate, (RenderFragment<string>)(s => b => b.AddContent(0, $"<{s}>"))));
        Assert.Equal(new[] { "<CEO>", "<CTO>", "<Dev>", "<Ops>", "<CFO>" }, CardTexts(cut));
    }

    // ---- collapse ----

    [Fact]
    public void No_Toggle_Buttons_Unless_Collapsible()
    {
        Assert.Empty(Render(Tree()).FindAll("[data-slot='org-toggle']"));
    }

    [Fact]
    public void Collapsible_Adds_A_Toggle_To_Parents_Only()
    {
        var cut = Render(Tree(), p => p.Add(c => c.Collapsible, true));
        Assert.Equal(2, cut.FindAll("[data-slot='org-toggle']").Count); // CEO, CTO
        Assert.Equal("Collapse", cut.Find("[data-slot='org-toggle']").GetAttribute("aria-label"));
    }

    [Fact]
    public void IsCollapsed_Hides_Children_Initially()
    {
        var cut = Render(Tree(ctoCollapsed: true), p => p.Add(c => c.Collapsible, true));
        Assert.Equal(new[] { "CEO", "CTO", "CFO" }, CardTexts(cut));
        Assert.Equal("false", NodeOf(cut, "CTO").GetAttribute("aria-expanded"));
        Assert.Contains(cut.FindAll("[data-slot='org-toggle']"), b => b.GetAttribute("aria-label") == "Expand");
    }

    [Fact]
    public async Task Clicking_Toggle_Collapses_And_Expands_And_Fires_OnToggle()
    {
        var toggled = new List<(string, bool)>();
        var root = Tree();
        var cut = Render(root, p => p
            .Add(c => c.Collapsible, true)
            .Add(c => c.OnToggle, EventCallback.Factory.Create<Node>(this, n => toggled.Add((n.Data, n.IsCollapsed)))));

        await cut.InvokeAsync(() => cut.FindAll("[data-slot='org-toggle']")[1].Click()); // CTO
        Assert.Equal(new[] { "CEO", "CTO", "CFO" }, CardTexts(cut));
        Assert.True(root.Children![0].IsCollapsed);

        await cut.InvokeAsync(() => cut.FindAll("[data-slot='org-toggle']")[1].Click());
        Assert.Equal(new[] { "CEO", "CTO", "Dev", "Ops", "CFO" }, CardTexts(cut));
        Assert.Equal(new[] { ("CTO", true), ("CTO", false) }, toggled);
    }

    [Fact]
    public async Task Collapse_State_Survives_A_Rerender_With_The_Same_Nodes()
    {
        var root = Tree();
        var cut = Render(root, p => p.Add(c => c.Collapsible, true));
        await cut.InvokeAsync(() => cut.FindAll("[data-slot='org-toggle']")[1].Click());
        cut.Render(p => p.Add(c => c.Root, root).Add(c => c.Collapsible, true));
        Assert.Equal(new[] { "CEO", "CTO", "CFO" }, CardTexts(cut));
    }

    [Fact]
    public void Toggle_Labels_Are_Overridable()
    {
        var cut = Render(Tree(), p => p.Add(c => c.Collapsible, true).Add(c => c.CollapseLabel, "Hide team"));
        Assert.Equal("Hide team", cut.Find("[data-slot='org-toggle']").GetAttribute("aria-label"));
    }

    // ---- keyboard ----

    private static Task Key(IRenderedComponent<L.OrgChart<string>> cut, string text, string key) =>
        cut.InvokeAsync(() => NodeOf(cut, text).KeyDown(new KeyboardEventArgs { Key = key }));

    private static string Active(IRenderedComponent<L.OrgChart<string>> cut) =>
        cut.FindAll("[data-slot='org-node'][tabindex='0']").Single().TextContent.Trim();

    [Fact]
    public void Only_One_Node_Is_In_The_Tab_Order_Starting_At_The_Root()
    {
        var cut = Render(Tree());
        Assert.Equal("CEO", Active(cut));
        Assert.Equal(4, cut.FindAll("[data-slot='org-node'][tabindex='-1']").Count);
    }

    [Fact]
    public async Task TopDown_Arrows_Walk_Child_Parent_And_Siblings()
    {
        var cut = Render(Tree());
        await Key(cut, "CEO", "ArrowDown");
        Assert.Equal("CTO", Active(cut));
        await Key(cut, "CTO", "ArrowRight");
        Assert.Equal("CFO", Active(cut));
        await Key(cut, "CFO", "ArrowLeft");
        Assert.Equal("CTO", Active(cut));
        await Key(cut, "CTO", "ArrowDown");
        Assert.Equal("Dev", Active(cut));
        await Key(cut, "Dev", "ArrowUp");
        Assert.Equal("CTO", Active(cut));
        await Key(cut, "CTO", "ArrowUp");
        Assert.Equal("CEO", Active(cut));
    }

    [Fact]
    public async Task LeftRight_Arrows_Swap_The_Axes()
    {
        var cut = Render(Tree(), p => p.Add(c => c.Orientation, Orientation.Horizontal));
        await Key(cut, "CEO", "ArrowRight");
        Assert.Equal("CTO", Active(cut));
        await Key(cut, "CTO", "ArrowDown");
        Assert.Equal("CFO", Active(cut));
        await Key(cut, "CFO", "ArrowUp");
        Assert.Equal("CTO", Active(cut));
        await Key(cut, "CTO", "ArrowLeft");
        Assert.Equal("CEO", Active(cut));
        await Key(cut, "CEO", "ArrowDown"); // no sibling along this axis: stays
        Assert.Equal("CEO", Active(cut));
    }

    [Fact]
    public async Task Home_And_End_Jump_To_First_And_Last_Sibling()
    {
        var cut = Render(Tree());
        await Key(cut, "CEO", "ArrowDown");
        await Key(cut, "CTO", "End");
        Assert.Equal("CFO", Active(cut));
        await Key(cut, "CFO", "Home");
        Assert.Equal("CTO", Active(cut));
    }

    [Fact]
    public async Task Enter_And_Space_Toggle_When_Collapsible()
    {
        var cut = Render(Tree(), p => p.Add(c => c.Collapsible, true));
        await Key(cut, "CTO", "Enter");
        Assert.Equal(new[] { "CEO", "CTO", "CFO" }, CardTexts(cut));
        await Key(cut, "CTO", " ");
        Assert.Equal(5, CardTexts(cut).Count);
    }

    [Fact]
    public async Task Enter_Does_Nothing_When_Not_Collapsible()
    {
        var cut = Render(Tree());
        await Key(cut, "CTO", "Enter");
        Assert.Equal(5, CardTexts(cut).Count);
    }

    [Fact]
    public async Task ArrowDown_On_A_Collapsed_Node_Stays_Put()
    {
        var cut = Render(Tree(ctoCollapsed: true), p => p.Add(c => c.Collapsible, true));
        await Key(cut, "CEO", "ArrowDown");
        await Key(cut, "CTO", "ArrowDown");
        Assert.Equal("CTO", Active(cut));
    }

    // ---- CSS variable parameters ----

    private static string? RootStyle(IRenderedComponent<L.OrgChart<string>> cut) =>
        cut.Find("[data-slot='org-chart']").GetAttribute("style");

    [Fact]
    public void Style_Params_Only_Set_The_Matching_Variables()
    {
        var cut = Render(Tree(), p => p
            .Add(c => c.ConnectorColor, "var(--color-primary)")
            .Add(c => c.ConnectorWidth, 3)
            .Add(c => c.NodeSpacing, 40)
            .Add(c => c.LevelSpacing, 64));
        var style = RootStyle(cut)!;
        Assert.Contains("--lumeo-org-connector: var(--color-primary)", style);
        Assert.Contains("--lumeo-org-connector-width: 3px", style);
        Assert.Contains("--lumeo-org-node-gap: 40px", style);
        Assert.Contains("--lumeo-org-level-gap: 64px", style);
    }

    [Fact]
    public void No_Style_Params_Means_No_Inline_Style()
    {
        Assert.Null(RootStyle(Render(Tree())));
    }

    [Theory]
    [InlineData("red; background: url(x)")]
    [InlineData("url(https://evil.example/x)")]
    [InlineData("red}body{color:blue")]
    [InlineData("\"><script>")]
    [InlineData("expression(alert(1))")]
    [InlineData("red /* x */")]
    [InlineData("a\\00")]
    public void Unsafe_Colours_Are_Ignored(string color)
    {
        var cut = Render(Tree(), p => p.Add(c => c.ConnectorColor, color));
        Assert.Null(RootStyle(cut));
    }

    [Theory]
    [InlineData("#3b82f6")]
    [InlineData("rgb(10 20 30 / 50%)")]
    [InlineData("oklch(0.6 0.2 250)")]
    [InlineData("var(--color-border)")]
    [InlineData("rebeccapurple")]
    public void Safe_Colours_Pass_Through(string color)
    {
        var cut = Render(Tree(), p => p.Add(c => c.ConnectorColor, color));
        Assert.Contains($"--lumeo-org-connector: {color}", RootStyle(cut)!);
    }

    [Fact]
    public void Out_Of_Range_Numbers_Are_Ignored()
    {
        var cut = Render(Tree(), p => p
            .Add(c => c.ConnectorWidth, -1)
            .Add(c => c.NodeSpacing, 100000)
            .Add(c => c.LevelSpacing, -5));
        Assert.Null(RootStyle(cut));
    }

    [Fact]
    public void Caller_Style_Is_Kept_After_The_Generated_Variables()
    {
        var cut = Render(Tree(), p => p.Add(c => c.ConnectorWidth, 4).AddUnmatched("style", "--lumeo-org-node-bg: red"));
        Assert.Equal("--lumeo-org-connector-width: 4px; --lumeo-org-node-bg: red", RootStyle(cut));
    }

    // ---- Build ----

    private sealed record Dept(string Name, List<Dept>? Teams = null);

    [Fact]
    public void Build_Wraps_A_Plain_Tree()
    {
        var data = new Dept("Co", new() { new("A", new() { new("A1") }), new("B") });
        var root = L.OrgNode<Dept>.Build(data, d => d.Teams);
        Assert.Equal("Co", root.Data.Name);
        Assert.Equal(2, root.Children!.Count);
        Assert.Equal("A1", root.Children[0].Children![0].Data.Name);
        Assert.False(root.Children[1].HasChildren);
    }

    [Fact]
    public void Build_Cuts_A_Cycle()
    {
        var a = new Dept("A", new());
        var b = new Dept("B", new() { a });
        a.Teams!.Add(b);
        var root = L.OrgNode<Dept>.Build(a, d => d.Teams);
        Assert.Equal("B", root.Children![0].Data.Name);
        Assert.False(root.Children[0].HasChildren);
    }
}
