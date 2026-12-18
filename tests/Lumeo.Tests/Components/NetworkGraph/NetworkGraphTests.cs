using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.NetworkGraphTests;

public class NetworkGraphTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly TrackingInteropService _interop = new();

    public NetworkGraphTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddSingleton<IComponentInteropService>(_interop);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static L.NetworkGraph.NetworkNode N(string id, string? label = null, double? x = null, double? y = null)
        => new(id, label ?? id.ToUpperInvariant(), X: x, Y: y);

    private static List<L.NetworkGraph.NetworkNode> Many(int n)
        => Enumerable.Range(0, n).Select(i => N("n" + i)).ToList();

    private IRenderedComponent<L.NetworkGraph> Render(
        IReadOnlyList<L.NetworkGraph.NetworkNode>? nodes,
        IReadOnlyList<L.NetworkGraph.NetworkLink>? links = null,
        Action<ComponentParameterCollectionBuilder<L.NetworkGraph>>? p = null)
        => _ctx.Render<L.NetworkGraph>(b =>
        {
            b.Add(c => c.Nodes, nodes);
            if (links is not null) b.Add(c => c.Links, links);
            p?.Invoke(b);
        });

    // ---- placement ---------------------------------------------------------------

    [Fact]
    public void Without_Nodes_It_Renders_An_Empty_Stage()
    {
        var cut = _ctx.Render<L.NetworkGraph>();
        Assert.Empty(cut.FindAll("button"));
        Assert.NotNull(cut.Find("[data-slot='network-graph']"));
    }

    [Fact]
    public void Auto_Placement_Is_Deterministic_Across_Renders()
    {
        var a = Render(Many(20), null, p => p.Add(c => c.HubId, "n0"));
        var b = Render(Many(20), null, p => p.Add(c => c.HubId, "n0"));
        Assert.Equal(a.Instance.PlacedNodes.Select(n => (n.X, n.Y)), b.Instance.PlacedNodes.Select(n => (n.X, n.Y)));
    }

    [Fact]
    public void The_Hub_Is_Centred_And_Large_And_The_Rest_Go_On_Rings_Around_It()
    {
        var cut = Render(Many(9), null, p => p.Add(c => c.HubId, "n3"));
        var placed = cut.Instance.PlacedNodes;
        var hub = placed[3];
        Assert.True(hub.IsHub);
        Assert.Equal((50.0, 50.0), (hub.X, hub.Y));
        Assert.Equal(L.NetworkGraph.NodeFaceSize.Lg, hub.Size);
        Assert.Single(placed, n => n.IsHub);
        Assert.All(placed.Where(n => !n.IsHub), n =>
        {
            var d = Math.Sqrt(Math.Pow(n.X - 50, 2) + Math.Pow(n.Y - 50, 2));
            Assert.InRange(d, 1, 40.001);
        });
    }

    [Fact]
    public void Without_A_Hub_Nothing_Is_Centred()
    {
        var cut = Render(Many(6));
        Assert.DoesNotContain(cut.Instance.PlacedNodes, n => n.IsHub);
        Assert.Equal("false", cut.Find("[data-hub]").GetAttribute("data-hub"));
    }

    [Fact]
    public void An_Unknown_HubId_Is_Ignored()
    {
        var cut = Render(Many(3), null, p => p.Add(c => c.HubId, "nope"));
        Assert.DoesNotContain(cut.Instance.PlacedNodes, n => n.IsHub);
    }

    [Fact]
    public void Explicit_Positions_Are_Kept_And_Clamped_And_Half_Positions_Are_Auto_Placed()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode>
        {
            N("a", x: 20, y: 30), N("b", x: 250, y: -10), N("c", x: 10), N("d"),
        };
        var placed = Render(nodes).Instance.PlacedNodes;
        Assert.Equal((20.0, 30.0), (placed[0].X, placed[0].Y));
        Assert.Equal((100.0, 0.0), (placed[1].X, placed[1].Y));
        Assert.True(placed[2].AutoPlaced);
        Assert.True(placed[3].AutoPlaced);
        Assert.False(placed[0].AutoPlaced);
    }

    [Fact]
    public void Outer_Ring_Faces_Are_Small_In_A_Three_Ring_Graph()
    {
        var placed = Render(Many(40), null, p => p.Add(c => c.HubId, "n0")).Instance.PlacedNodes;
        Assert.Contains(placed, n => n.Size == L.NetworkGraph.NodeFaceSize.Sm);
        Assert.Contains(placed, n => n.Size == L.NetworkGraph.NodeFaceSize.Md);
    }

    [Fact]
    public void An_Explicit_Size_Wins()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode> { new("a", "A", Size: L.NetworkGraph.NodeFaceSize.Lg), N("b") };
        var placed = Render(nodes).Instance.PlacedNodes;
        Assert.Equal(L.NetworkGraph.NodeFaceSize.Lg, placed[0].Size);
        Assert.Equal(L.NetworkGraph.NodeFaceSize.Md, placed[1].Size);
    }

    // ---- caps and invalid input ----------------------------------------------------

    [Fact]
    public void Nodes_Are_Capped_At_200_And_Repeated_Or_Blank_Ids_Are_Skipped()
    {
        var nodes = Many(250);
        nodes.Insert(1, N("n0"));      // repeat
        nodes.Insert(2, N(""));        // blank
        var cut = Render(nodes);
        Assert.Equal(200, cut.Instance.PlacedNodes.Count);
        Assert.Equal(200, cut.Instance.PlacedNodes.Select(n => n.Source.Id).Distinct().Count());
    }

    [Fact]
    public void Links_Are_Capped_At_1000()
    {
        var nodes = Many(200);
        var links = new List<L.NetworkGraph.NetworkLink>();
        for (var i = 0; i < 200 && links.Count < 1500; i++)
            for (var j = i + 1; j < 200 && links.Count < 1500; j++)
                links.Add(new($"n{i}", $"n{j}"));
        Assert.Equal(1500, links.Count);
        Assert.Equal(1000, Render(nodes, links).Instance.KeptLinks.Count);
    }

    [Fact]
    public void Unknown_Ids_Self_Loops_And_Repeats_In_Either_Direction_Are_Ignored()
    {
        var links = new List<L.NetworkGraph.NetworkLink>
        {
            new("n0", "n1"), new("n1", "n0"), new("n0", "n0"), new("n0", "ghost"), new("ghost", "n1"), new("n1", "n2"),
        };
        var cut = Render(Many(3), links);
        Assert.Equal(2, cut.Instance.KeptLinks.Count);
        Assert.Equal(2, cut.FindAll(".lumeo-network-graph-line").Count);
    }

    [Fact]
    public void Null_Entries_Do_Not_Break_Rendering()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode> { N("a"), null!, N("b") };
        var links = new List<L.NetworkGraph.NetworkLink> { null!, new("a", "b") };
        var cut = Render(nodes, links);
        Assert.Equal(2, cut.FindAll("button").Count);
        Assert.Single(cut.Instance.KeptLinks);
    }

    // ---- faces ------------------------------------------------------------------------

    [Fact]
    public void Face_Is_Image_Then_Icon_Then_Fallback_Then_Initials()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode>
        {
            new("a", "Ada Lovelace", ImageUrl: "/a.png", Icon: b => b.AddContent(0, "ICON")),
            new("b", "Bob", Icon: b => b.AddContent(0, "ICON")),
            new("c", "Cy", Fallback: "CY!"),
            new("d", "Dana Scully"),
            new("e", "plain"),
        };
        var faces = Render(nodes).FindAll("button");
        Assert.Equal("/a.png", faces[0].QuerySelector("img")!.GetAttribute("src"));
        Assert.Contains("ICON", faces[1].TextContent);
        Assert.Contains("CY!", faces[2].TextContent);
        Assert.Contains("DS", faces[3].TextContent);
        Assert.Contains("P", faces[4].TextContent);
    }

    [Fact]
    public void Role_Is_A_Second_Label_Line()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode> { new("a", "Ada", Role: "Engineer"), N("b") };
        var cut = Render(nodes);
        Assert.Equal("Engineer", cut.Find(".lumeo-network-graph-label-role").TextContent);
        Assert.Single(cut.FindAll(".lumeo-network-graph-label-role"));
    }

    // ---- accessibility ----------------------------------------------------------------

    [Fact]
    public void Nodes_Are_Focusable_Buttons_With_A_Label_And_A_Connection_Count()
    {
        var links = new List<L.NetworkGraph.NetworkLink> { new("n0", "n1"), new("n0", "n2") };
        var cut = Render(Many(3), links);
        var stage = cut.Find(".lumeo-network-graph-stage");
        Assert.Equal("list", stage.GetAttribute("role"));
        Assert.Equal("Network graph", stage.GetAttribute("aria-label"));
        var buttons = cut.FindAll("button");
        Assert.Equal("N0", buttons[0].GetAttribute("aria-label"));
        var described = cut.Find("#" + buttons[0].GetAttribute("aria-describedby"));
        Assert.Equal("Connections: 2", described.TextContent);
        Assert.Equal("Connections: 1", cut.Find("#" + buttons[1].GetAttribute("aria-describedby")).TextContent);
        Assert.All(cut.FindAll("[role='listitem']"), li => Assert.NotNull(li));
        Assert.Equal(3, cut.FindAll("[role='listitem']").Count);
    }

    [Fact]
    public void Only_One_Node_Is_In_The_Tab_Order()
    {
        var cut = Render(Many(5));
        Assert.Equal(1, cut.FindAll("button").Count(b => b.GetAttribute("tabindex") == "0"));
    }

    [Fact]
    public async Task Hovering_A_Node_Lights_Its_Connections_And_Dims_The_Rest()
    {
        var links = new List<L.NetworkGraph.NetworkLink> { new("n0", "n1"), new("n2", "n3") };
        var cut = Render(Many(4), links);
        await cut.FindAll("button")[0].PointerEnterAsync(new Microsoft.AspNetCore.Components.Web.PointerEventArgs());
        var nodes = cut.FindAll(".lumeo-network-graph-node");
        Assert.Equal("active", nodes[0].GetAttribute("data-state"));
        Assert.Equal("lit", nodes[1].GetAttribute("data-state"));
        Assert.Equal("dim", nodes[2].GetAttribute("data-state"));
        var lines = cut.FindAll("line.lumeo-network-graph-line");
        Assert.Equal("lit", lines[0].GetAttribute("data-state"));
        Assert.Equal("dim", lines[1].GetAttribute("data-state"));
        await cut.FindAll("button")[0].PointerLeaveAsync(new Microsoft.AspNetCore.Components.Web.PointerEventArgs());
        Assert.All(cut.FindAll(".lumeo-network-graph-node"), n => Assert.Equal("idle", n.GetAttribute("data-state")));
    }

    [Fact]
    public async Task Focusing_A_Node_Lights_Its_Connections_And_Blur_Clears_Them()
    {
        var cut = Render(Many(3), [new("n0", "n1")]);
        await cut.FindAll("button")[0].FocusAsync(new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
        Assert.Equal("true", cut.Find("[data-slot='network-graph']").GetAttribute("data-active"));
        await cut.FindAll("button")[0].BlurAsync(new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
        Assert.Equal("false", cut.Find("[data-slot='network-graph']").GetAttribute("data-active"));
    }

    [Fact]
    public async Task Arrow_Keys_Move_Focus_Between_Connected_Nodes_In_That_Direction()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode>
        {
            N("hub", x: 50, y: 50), N("right", x: 80, y: 50), N("below", x: 50, y: 80), N("far", x: 10, y: 10),
        };
        var links = new List<L.NetworkGraph.NetworkLink> { new("hub", "right"), new("hub", "below"), new("right", "far") };
        var cut = Render(nodes, links);
        var ids = cut.FindAll("button").Select(b => b.Id).ToList();

        await cut.FindAll("button")[0].KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal(ids[1], _interop.FocusElementCalls.Last());
        await cut.FindAll("button")[0].KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowDown" });
        Assert.Equal(ids[2], _interop.FocusElementCalls.Last());
    }

    [Fact]
    public async Task Arrow_Keys_Without_A_Connected_Node_That_Way_Do_Nothing()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode> { N("a", x: 50, y: 50), N("b", x: 80, y: 50) };
        var cut = Render(nodes, [new("a", "b")]);
        await cut.FindAll("button")[0].KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowLeft" });
        await cut.FindAll("button")[0].KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowUp" });
        await cut.FindAll("button")[0].KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "a" });
        Assert.Empty(_interop.FocusElementCalls);
    }

    [Fact]
    public async Task Moving_By_Keyboard_Moves_The_Tab_Stop()
    {
        var nodes = new List<L.NetworkGraph.NetworkNode> { N("a", x: 20, y: 50), N("b", x: 60, y: 50) };
        var cut = Render(nodes, [new("a", "b")]);
        await cut.FindAll("button")[0].KeyDownAsync(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("-1", cut.FindAll("button")[0].GetAttribute("tabindex"));
        Assert.Equal("0", cut.FindAll("button")[1].GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Clicking_A_Node_Raises_The_Callback_With_Its_Id()
    {
        string? clicked = null;
        var cut = Render(Many(3), null, p => p.Add(c => c.OnNodeClick, EventCallback.Factory.Create<string>(this, id => clicked = id)));
        await cut.FindAll("button")[2].ClickAsync();
        Assert.Equal("n2", clicked);
    }

    // ---- layout, variant, flow ---------------------------------------------------------

    [Fact]
    public void Web_Layout_Draws_One_Svg_Of_Lines_And_Flow_Lights_Follow_The_Flow_Parameter()
    {
        var links = new List<L.NetworkGraph.NetworkLink> { new("n0", "n1"), new("n1", "n2") };
        var cut = Render(Many(3), links);
        Assert.Single(cut.FindAll("svg"));
        Assert.Equal(2, cut.FindAll("line.lumeo-network-graph-flow").Count);
        Assert.Equal("true", cut.Find("[data-slot='network-graph']").GetAttribute("data-flow"));

        var off = Render(Many(3), links, p => p.Add(c => c.Flow, false));
        Assert.Empty(off.FindAll("line.lumeo-network-graph-flow"));
        Assert.Equal("false", off.Find("[data-slot='network-graph']").GetAttribute("data-flow"));
    }

    [Fact]
    public void Variant_And_Layout_Are_Reflected_On_The_Root()
    {
        var cut = Render(Many(3), null, p => p.Add(c => c.Variant, L.NetworkGraph.GraphVariant.Bare).Add(c => c.Layout, L.NetworkGraph.GraphLayout.Orbit));
        var root = cut.Find("[data-slot='network-graph']");
        Assert.Equal("bare", root.GetAttribute("data-variant"));
        Assert.Equal("orbit", root.GetAttribute("data-layout"));
        Assert.Equal("tray", Render(Many(3)).Find("[data-slot='network-graph']").GetAttribute("data-variant"));
    }

    [Fact]
    public void Orbit_Puts_Each_Ring_In_Its_Own_Turning_Group_With_Alternating_Direction_And_Speed()
    {
        var cut = Render(Many(25), null, p => p
            .Add(c => c.Layout, L.NetworkGraph.GraphLayout.Orbit)
            .Add(c => c.OrbitSpeed, 2));
        var rings = cut.FindAll(".lumeo-network-graph-ring");
        Assert.Equal(3, rings.Count);
        Assert.Contains("--lumeo-ng-dir:normal", rings[0].GetAttribute("style"));
        Assert.Contains("--lumeo-ng-dir:reverse", rings[1].GetAttribute("style"));
        Assert.Contains("--lumeo-ng-duration:35s", rings[0].GetAttribute("style"));
        Assert.Equal(25, cut.FindAll("button").Count);
    }

    [Fact]
    public void Orbit_Only_Draws_Links_Inside_A_Ring_Or_To_The_Hub()
    {
        var nodes = Many(12);
        var cut = Render(nodes, [new("n0", "n1"), new("n1", "n11")], p => p
            .Add(c => c.Layout, L.NetworkGraph.GraphLayout.Orbit)
            .Add(c => c.HubId, "n0"));
        var kept = cut.Instance.KeptLinks;
        Assert.Equal(2, kept.Count);
        Assert.Equal(1, kept.Count(k => k.Ring == -2));          // cross-ring link: kept for focus and keyboard, not drawn
        Assert.Single(cut.FindAll("line.lumeo-network-graph-line"));
    }

    [Fact]
    public void OrbitSpeed_Is_Clamped()
    {
        var cut = Render(Many(3), null, p => p.Add(c => c.Layout, L.NetworkGraph.GraphLayout.Orbit).Add(c => c.OrbitSpeed, 0));
        Assert.Contains("--lumeo-network-graph-speed:0.1;", cut.Find("[data-slot='network-graph']").GetAttribute("style"));
    }

    [Fact]
    public void Class_Attributes_And_Style_Are_Merged()
    {
        var cut = Render(Many(2), null, p => p.Add(c => c.Class, "w-96").AddUnmatched("data-x", "1").AddUnmatched("style", "--lumeo-network-graph-flow: red"));
        var root = cut.Find("[data-slot='network-graph']");
        Assert.Contains("w-96", root.ClassName);
        Assert.Equal("1", root.GetAttribute("data-x"));
        Assert.Contains("--lumeo-network-graph-speed:1;", root.GetAttribute("style"));
        Assert.Contains("--lumeo-network-graph-flow: red", root.GetAttribute("style"));
    }

    [Fact]
    public void Shrinking_The_Node_List_Resets_Hover_State_Safely()
    {
        var cut = Render(Many(5));
        cut.Render(p => p.Add(c => c.Nodes, Many(2)));
        Assert.Equal(2, cut.FindAll("button").Count);
    }
}
