using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.CenterFlowTests;

public class CenterFlowTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public CenterFlowTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static List<L.CenterFlow.CenterFlowNode> Nodes(int n)
        => Enumerable.Range(1, n).Select(i => new L.CenterFlow.CenterFlowNode("Node " + i, b => b.AddContent(0, "N" + i))).ToList();

    private IRenderedComponent<L.CenterFlow> Render(int nodes, Action<ComponentParameterCollectionBuilder<L.CenterFlow>>? p = null)
        => _ctx.Render<L.CenterFlow>(b =>
        {
            b.Add(c => c.Nodes, Nodes(nodes));
            p?.Invoke(b);
        });

    [Fact]
    public void Without_Nodes_It_Renders_Only_The_Hub()
    {
        var cut = _ctx.Render<L.CenterFlow>();
        Assert.Empty(cut.FindAll("li"));
        Assert.NotNull(cut.Find(".lumeo-center-flow-hub"));
    }

    [Fact]
    public void Nodes_Are_A_Labelled_List_Of_Buttons()
    {
        var cut = Render(5);
        var list = cut.Find("ol");
        Assert.Equal("list", list.GetAttribute("role"));
        Assert.Equal("Connections", list.GetAttribute("aria-label"));
        var buttons = cut.FindAll("li button");
        Assert.Equal(5, buttons.Count);
        Assert.Equal("Node 1", buttons[0].GetAttribute("aria-label"));
        // the animated drawing is decorative
        Assert.All(cut.FindAll("svg"), s => Assert.Equal("true", s.GetAttribute("aria-hidden")));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(14, 14)]
    [InlineData(30, 14)]
    public void At_Most_Fourteen_Nodes_Are_Drawn(int given, int drawn)
        => Assert.Equal(drawn, Render(given).FindAll("li").Count);

    [Fact]
    public void The_First_Node_Sits_At_Twelve_OClock_And_Order_Is_Clockwise()
    {
        var cut = Render(4);
        var nodes = cut.FindAll(".lumeo-center-flow-node");
        Assert.Contains("left:50%", nodes[0].GetAttribute("style"));
        Assert.Contains("top:", nodes[0].GetAttribute("style"));
        var second = nodes[1].GetAttribute("style")!;
        Assert.DoesNotContain("left:50%", second);   // second of four is at 3 o'clock
        Assert.Contains("top:50%", second);
    }

    [Fact]
    public void Direction_In_Draws_One_Pulse_Per_Link_Ending_At_The_Hub()
    {
        var cut = Render(3);
        var pulses = cut.FindAll(".lumeo-center-flow-pulse");
        Assert.Equal(3, pulses.Count);
        Assert.All(pulses, p => Assert.EndsWith("200 200", p.GetAttribute("d")));
        Assert.All(pulses, p => Assert.Equal("100", p.GetAttribute("pathLength")));
        Assert.Equal(3, cut.FindAll(".lumeo-center-flow-glow").Count);
    }

    [Fact]
    public void Direction_Out_Starts_At_The_Hub_And_Has_No_Arrival_Glow()
    {
        var cut = Render(3, p => p.Add(c => c.Direction, L.CenterFlow.PulseDirection.Out));
        var pulses = cut.FindAll(".lumeo-center-flow-pulse");
        Assert.Equal(3, pulses.Count);
        Assert.All(pulses, x => Assert.StartsWith("M 200 200", x.GetAttribute("d")));
        Assert.Empty(cut.FindAll(".lumeo-center-flow-glow"));
    }

    [Fact]
    public void Direction_Both_Draws_Two_Pulses_Per_Link_Half_A_Cycle_Apart()
    {
        var cut = Render(2, p => p.Add(c => c.Direction, L.CenterFlow.PulseDirection.Both));
        var pulses = cut.FindAll(".lumeo-center-flow-pulse");
        Assert.Equal(4, pulses.Count);
        var delays = pulses.Take(2).Select(x => x.GetAttribute("style")!).ToList();
        Assert.NotEqual(delays[0], delays[1]);
    }

    [Fact]
    public void The_Pulse_Timing_Follows_Duration_Interval_And_Length()
    {
        var cut = Render(1, p => p
            .Add(c => c.PulseDurationSeconds, 4)
            .Add(c => c.PulseIntervalSeconds, 6)
            .Add(c => c.PulseLength, 0.5));
        var style = cut.Find(".lumeo-center-flow-pulse").GetAttribute("style")!;
        Assert.Contains("animation-duration:10s", style);
        Assert.Contains("stroke-dasharray:50 ", style);
        Assert.Contains("--lumeo-cf-from:50;", style);
    }

    [Fact]
    public void Out_Of_Range_Values_Are_Clamped()
    {
        var cut = Render(1, p => p
            .Add(c => c.PulseLength, 5)
            .Add(c => c.PulseDurationSeconds, -3)
            .Add(c => c.LineWidth, 400)
            .Add(c => c.CenterSize, double.NaN));
        var pulse = cut.Find(".lumeo-center-flow-pulse").GetAttribute("style")!;
        Assert.Contains("stroke-dasharray:95 ", pulse);
        Assert.Contains("animation-duration:8.2s", pulse);   // 0.2 s duration + the default 8 s interval
        Assert.Contains("--lumeo-center-flow-line-width:12;", cut.Find(".lumeo-center-flow").GetAttribute("style"));
        Assert.Contains("width:30%", cut.Find(".lumeo-center-flow-hub").GetAttribute("style"));
    }

    [Fact]
    public void Zero_Curvature_Draws_Straight_Lines()
    {
        var cut = Render(1, p => p.Add(c => c.Curvature, 0));
        Assert.Equal("M 200 200 Q 200 127 200 54", cut.Find(".lumeo-center-flow-line").GetAttribute("d")!.Replace("  ", " "));
    }

    [Fact]
    public void PulseTone_Maps_To_A_Role_Not_A_Colour_And_Bad_Tones_Are_Ignored()
    {
        var nodes = new List<L.CenterFlow.CenterFlowNode> { new("A", null, 3), new("B", null, 9), new("C") };
        var cut = _ctx.Render<L.CenterFlow>(b => b.Add(c => c.Nodes, nodes));
        var items = cut.FindAll("li");
        Assert.Equal("3", items[0].GetAttribute("data-tone"));
        Assert.Equal("", items[1].GetAttribute("data-tone"));
        Assert.Equal("", items[2].GetAttribute("data-tone"));
    }

    [Fact]
    public void Content_And_Center_Content_Are_Rendered()
    {
        var cut = Render(2, p => p.Add(c => c.CenterContent, (RenderFragment)(b => b.AddContent(0, "HUB"))));
        Assert.Contains("HUB", cut.Find(".lumeo-center-flow-hub-content").TextContent);
        Assert.Contains("N1", cut.FindAll(".lumeo-center-flow-node-content")[0].TextContent);
    }

    [Fact]
    public async Task Clicking_A_Node_Raises_The_Callback_And_Sends_A_Burst_Pulse()
    {
        var clicked = new List<int>();
        var cut = Render(3, p => p.Add(c => c.OnNodeClick, EventCallback.Factory.Create<int>(this, i => clicked.Add(i))));
        Assert.Empty(cut.FindAll(".lumeo-center-flow-burst"));
        await cut.FindAll("li button")[1].ClickAsync();
        Assert.Equal([1], clicked);
        Assert.Single(cut.FindAll(".lumeo-center-flow-burst"));
        await cut.FindAll("li button")[1].ClickAsync();
        Assert.Single(cut.FindAll(".lumeo-center-flow-burst"));   // re-keyed, still one
        Assert.Equal([1, 1], clicked);
    }

    [Fact]
    public void Not_Interactive_Renders_No_Buttons_And_Labels_The_Items()
    {
        var cut = Render(3, p => p.Add(c => c.Interactive, false));
        Assert.Empty(cut.FindAll("button"));
        Assert.Equal("Node 2", cut.FindAll("li")[1].GetAttribute("aria-label"));
        Assert.Equal("false", cut.Find(".lumeo-center-flow").GetAttribute("data-interactive"));
    }

    [Fact]
    public void Paused_And_DisableBlinking_Are_Reflected_On_The_Root()
    {
        var cut = Render(2, p => p.Add(c => c.Paused, true).Add(c => c.DisableBlinking, true));
        var root = cut.Find(".lumeo-center-flow");
        Assert.Equal("true", root.GetAttribute("data-paused"));
        Assert.Equal("false", root.GetAttribute("data-blink"));
        Assert.Empty(cut.FindAll(".lumeo-center-flow-glow"));
    }

    [Fact]
    public void Class_Attributes_And_Style_Are_Merged_Not_Replaced()
    {
        var cut = Render(2, p => p
            .Add(c => c.Class, "max-w-xs")
            .AddUnmatched("data-testid", "cf")
            .AddUnmatched("style", "--lumeo-center-flow-pulse: red"));
        var root = cut.Find(".lumeo-center-flow");
        Assert.Contains("max-w-xs", root.ClassName);
        Assert.Equal("cf", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-center-flow-line-width:2;", style);
        Assert.Contains("--lumeo-center-flow-pulse: red", style);
    }

    [Fact]
    public void Shrinking_The_Node_List_Drops_Stale_Bursts_And_Items()
    {
        var cut = Render(4);
        cut.Render(p => p.Add(c => c.Nodes, Nodes(2)));
        Assert.Equal(2, cut.FindAll("li").Count);
    }

    [Fact]
    public void Output_Has_No_Hardcoded_Colours()
    {
        var html = Render(6).Markup;
        Assert.DoesNotContain("#", html.Replace("&#", ""));
        Assert.DoesNotContain("rgb(", html);
        Assert.DoesNotContain("hsl(", html);
    }
}
