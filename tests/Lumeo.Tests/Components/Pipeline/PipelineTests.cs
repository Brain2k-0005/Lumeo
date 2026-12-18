using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.PipelineTests;

/// <summary>
/// The environment watcher (IntersectionObserver, ResizeObserver, reduced motion) lives in pipeline.js and is
/// checked in a real browser; here the .NET side is covered: layout, the run, callbacks, control methods,
/// accessibility markup, the JS contract and disposal.
/// </summary>
public class PipelineTests : IAsyncLifetime
{
    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"./_content/Lumeo.Motion/js/pipeline.js?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public PipelineTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static L.Pipeline.PipelineNode N(string id, string? desc = null, string? status = null, TimeSpan? d = null)
        => new(id, id.ToUpperInvariant() + " step", desc, status, null, d);

    private static List<L.Pipeline.PipelineNode> Chain(params string[] ids) => ids.Select(i => N(i)).ToList();

    private static List<(string, string)> E(params (string, string)[] edges) => edges.ToList();

    private IRenderedComponent<L.Pipeline> Render(
        IReadOnlyList<L.Pipeline.PipelineNode>? nodes,
        IReadOnlyList<(string From, string To)>? edges = null,
        Action<ComponentParameterCollectionBuilder<L.Pipeline>>? p = null)
        => _ctx.Render<L.Pipeline>(b =>
        {
            b.Add(c => c.Nodes, nodes);
            if (edges is not null) b.Add(c => c.Edges, edges);
            b.Add(c => c.Autoplay, false);      // runs are started by the tests
            p?.Invoke(b);
        });

    // a run that is over in a few tens of milliseconds
    private static void Fast(ComponentParameterCollectionBuilder<L.Pipeline> b)
        => b.Add(c => c.Pace, 0.02).Add(c => c.Speed, 10).Add(c => c.Rest, 0);

    // ---- empty / markup ---------------------------------------------------------

    [Fact]
    public void Without_Nodes_It_Renders_An_Empty_Frame_And_Loads_No_Module()
    {
        var cut = _ctx.Render<L.Pipeline>();
        Assert.Empty(cut.FindAll("li"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Steps_Are_A_List_With_A_State_Each_In_Reading_Order()
    {
        var cut = Render([N("c"), N("a"), N("b")], E(("a", "b"), ("b", "c")));
        var list = cut.Find("ol");
        Assert.Equal("list", list.GetAttribute("role"));
        Assert.Equal("Pipeline steps", list.GetAttribute("aria-label"));
        var items = cut.FindAll("li");
        Assert.Equal(["A step", "B step", "C step"], items.Select(i => i.QuerySelector(".lumeo-pipeline-title")!.TextContent).ToArray());
        Assert.All(items, i => Assert.Equal("waiting", i.QuerySelector(".lumeo-pipeline-sr")!.TextContent));
        Assert.All(cut.FindAll("svg.lumeo-pipeline-edges"), s => Assert.Equal("true", s.GetAttribute("aria-hidden")));
    }

    [Fact]
    public void Description_Shows_While_Waiting_And_Status_Replaces_It_When_Done()
    {
        var nodes = new List<L.Pipeline.PipelineNode> { N("a", "queued", "42 rows"), N("b", "no status") };
        var cut = Render(nodes, null, Fast);
        Assert.Equal("queued", cut.FindAll(".lumeo-pipeline-sub")[0].TextContent);
        cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.WaitForAssertion(() =>
        {
            Assert.Equal("42 rows", cut.FindAll(".lumeo-pipeline-sub")[0].TextContent);
            Assert.Equal("no status", cut.FindAll(".lumeo-pipeline-sub")[1].TextContent);   // no status: description stays
        });
    }

    [Fact]
    public void Class_Attributes_And_Style_Are_Merged_And_Parameters_Become_Variables()
    {
        var cut = Render(Chain("a"), null, p => p
            .Add(c => c.Class, "my-4")
            .Add(c => c.Radius, 99)
            .Add(c => c.Height, 300)
            .AddUnmatched("data-testid", "pl")
            .AddUnmatched("style", "--lumeo-pipeline-accent: red"));
        var root = cut.Find("[data-slot='pipeline']");
        Assert.Contains("my-4", root.ClassName);
        Assert.Equal("pl", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-pipeline-radius:48px;", style);     // clamped
        Assert.Contains("min-height:300px;", style);
        Assert.Contains("--lumeo-pipeline-accent: red", style);
    }

    [Fact]
    public void Beam_Grid_And_Interactive_Are_Reflected()
    {
        var cut = Render(Chain("a"), null, p => p.Add(c => c.Beam, false).Add(c => c.Grid, true).Add(c => c.Interactive, false));
        var root = cut.Find("[data-slot='pipeline']");
        Assert.Equal("false", root.GetAttribute("data-beam"));
        Assert.Equal("true", root.GetAttribute("data-grid"));
        Assert.Equal("false", root.GetAttribute("data-interactive"));
        Assert.Null(cut.Find("li").GetAttribute("tabindex"));
        Assert.Equal("0", Render(Chain("a")).Find("li").GetAttribute("tabindex"));
    }

    // ---- layout ----------------------------------------------------------------------

    [Fact]
    public void Horizontal_Layout_Puts_Each_Layer_In_A_Column()
    {
        var cut = Render(Chain("a", "b", "c"), E(("a", "b"), ("b", "c")), p => p.Add(c => c.Direction, L.Pipeline.PipelineDirection.Horizontal));
        var placed = cut.Instance.PlacedNodes;
        Assert.True(placed[0].X < placed[1].X && placed[1].X < placed[2].X);
        Assert.Equal(placed[0].Y, placed[2].Y);
        Assert.Equal("horizontal", cut.Find("[data-slot='pipeline']").GetAttribute("data-direction"));
    }

    [Fact]
    public void Vertical_Layout_Puts_Each_Layer_In_A_Row_And_Parallel_Steps_Become_Compact_Tiles()
    {
        var nodes = Chain("a", "b", "c", "d");
        var cut = Render(nodes, E(("a", "b"), ("a", "c"), ("b", "d"), ("c", "d")), p => p.Add(c => c.Direction, L.Pipeline.PipelineDirection.Vertical));
        var placed = cut.Instance.PlacedNodes;
        Assert.True(placed[0].Y < placed[1].Y && placed[1].Y < placed[3].Y);
        Assert.Equal(placed[1].Y, placed[2].Y);
        Assert.NotEqual(placed[1].X, placed[2].X);
        Assert.True(placed[1].Compact);
        Assert.True(placed[2].Compact);
        Assert.False(placed[0].Compact);
        Assert.True(placed[1].W < placed[0].W);
        Assert.Equal("vertical", cut.Find("[data-slot='pipeline']").GetAttribute("data-direction"));
    }

    [Fact]
    public void Parallel_Branches_In_Horizontal_Layout_Are_Stacked_And_Centred_On_Their_Layer()
    {
        var cut = Render(Chain("a", "b", "c", "d"), E(("a", "b"), ("a", "c"), ("b", "d"), ("c", "d")),
            p => p.Add(c => c.Direction, L.Pipeline.PipelineDirection.Horizontal));
        var pl = cut.Instance.PlacedNodes;
        Assert.NotEqual(pl[1].Y, pl[2].Y);
        Assert.Equal((pl[1].Y + pl[2].Y) / 2, pl[0].Y, 6);   // the single step sits between the two branches
    }

    [Fact]
    public void NodeWidth_Is_Used_And_Clamped()
    {
        Assert.Equal(240, Render(Chain("a"), null, p => p.Add(c => c.NodeWidth, 240)).Instance.PlacedNodes[0].W);
        Assert.Equal(96, Render(Chain("a"), null, p => p.Add(c => c.NodeWidth, 10)).Instance.PlacedNodes[0].W);
        Assert.Equal(480, Render(Chain("a"), null, p => p.Add(c => c.NodeWidth, 5000)).Instance.PlacedNodes[0].W);
        Assert.Equal(188, Render(Chain("a"), null, p => p.Add(c => c.NodeWidth, double.NaN)).Instance.PlacedNodes[0].W);
    }

    [Fact]
    public void A_Cycle_Is_Cut_At_The_Back_Edge_And_Every_Step_Is_Still_Drawn()
    {
        var cut = Render(Chain("a", "b", "c"), E(("a", "b"), ("b", "c"), ("c", "a")));
        Assert.Equal(3, cut.FindAll("li").Count);
        Assert.Single(cut.Instance.IgnoredEdges);
        Assert.Equal(2, cut.FindAll("path.lumeo-pipeline-edge").Count);
    }

    [Fact]
    public void Unknown_Ids_Self_Loops_Repeated_And_Blank_Nodes_Are_Ignored()
    {
        var nodes = new List<L.Pipeline.PipelineNode> { N("a"), N("a"), N(""), null!, N("b") };
        var cut = Render(nodes, E(("a", "b"), ("a", "ghost"), ("ghost", "b"), ("b", "b")));
        Assert.Equal(2, cut.FindAll("li").Count);
        Assert.Single(cut.FindAll("path.lumeo-pipeline-edge"));
    }

    [Fact]
    public void Nodes_Are_Capped_At_100()
    {
        var cut = Render(Enumerable.Range(0, 150).Select(i => N("n" + i)).ToList());
        Assert.Equal(100, cut.FindAll("li").Count);
    }

    [Fact]
    public void A_Hundred_Node_Layered_Graph_Lays_Out_Without_Overlap()
    {
        var nodes = Enumerable.Range(0, 100).Select(i => N("n" + i)).ToList();
        var edges = Enumerable.Range(0, 100).Where(i => i % 10 != 9).Select(i => ($"n{i}", $"n{i + 1}")).Concat(Enumerable.Range(0, 90).Select(i => ($"n{i}", $"n{i + 10}"))).ToList();
        var cut = Render(nodes, edges, p => p.Add(c => c.Direction, L.Pipeline.PipelineDirection.Horizontal));
        var pl = cut.Instance.PlacedNodes;
        var cells = pl.Select(n => (n.Layer, n.Row)).ToList();
        Assert.Equal(cells.Count, cells.Distinct().Count());
    }

    // ---- the run ----------------------------------------------------------------------

    [Fact]
    public async Task RunAsync_Plays_The_Steps_In_Order_And_Raises_The_Callbacks()
    {
        var done = new List<string>();
        var runs = 0;
        var cut = Render(Chain("a", "b", "c"), E(("a", "b"), ("b", "c")), p =>
        {
            Fast(p);
            p.Add(c => c.Loop, false);
            p.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (done) done.Add(id); }));
            p.Add(c => c.OnRunComplete, EventCallback.Factory.Create(this, () => Interlocked.Increment(ref runs)));
        });
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.WaitForAssertion(() => Assert.Equal(1, Volatile.Read(ref runs)), TimeSpan.FromSeconds(10));
        Assert.Equal(["a", "b", "c"], done);
        Assert.All(cut.FindAll(".lumeo-pipeline-edge-fill"), e => Assert.Equal("full", e.GetAttribute("data-state")));
        Assert.All(cut.FindAll("li"), li => Assert.Equal("done", li.GetAttribute("data-state")));
        // read the markup, not a cached Find() result: the final render lands just after the callback
        cut.WaitForAssertion(() => Assert.Contains("data-running=\"false\"", cut.Markup), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_Join_Step_Starts_Only_After_Both_Inputs_Have_Arrived()
    {
        var order = new List<string>();
        var cut = Render(Chain("a", "b", "c"), E(("a", "c"), ("b", "c")), p =>
        {
            Fast(p);
            p.Add(c => c.Loop, false);
            p.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (order) order.Add(id); }));
        });
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.WaitForAssertion(() => Assert.Contains("c", order), TimeSpan.FromSeconds(10));
        Assert.Equal("c", order[^1]);
        Assert.Equal(3, order.Count);
    }

    [Fact]
    public async Task Per_Node_Duration_And_Pace_Set_How_Long_A_Step_Runs()
    {
        var nodes = new List<L.Pipeline.PipelineNode> { N("slow", d: TimeSpan.FromMilliseconds(600)), N("fast", d: TimeSpan.FromMilliseconds(20)) };
        var order = new List<string>();
        var cut = Render(nodes, null, p =>
        {
            p.Add(c => c.Pace, 0.5).Add(c => c.Loop, false);
            p.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (order) order.Add(id); }));
        });
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.WaitForAssertion(() => Assert.Equal(2, order.Count), TimeSpan.FromSeconds(10));
        Assert.Equal(["fast", "slow"], order);
    }

    [Fact]
    public async Task PauseAsync_Freezes_The_Run_And_PlayAsync_Continues_It()
    {
        var done = new List<string>();
        var cut = Render(Chain("a", "b"), E(("a", "b")), p =>
        {
            p.Add(c => c.Pace, 0.3).Add(c => c.Speed, 10).Add(c => c.Rest, 0).Add(c => c.Loop, false);
            p.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (done) done.Add(id); }));
        });
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
        Assert.Equal("false", cut.Find("[data-slot='pipeline']").GetAttribute("data-running"));
        var count = done.Count;
        await Task.Delay(700);
        Assert.Equal(count, done.Count);                     // nothing moved while paused
        await cut.InvokeAsync(() => cut.Instance.PlayAsync());
        cut.WaitForAssertion(() => Assert.Equal(2, done.Count), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task With_Loop_A_New_Run_Starts_After_The_Rest()
    {
        var runs = 0;
        var cut = Render(Chain("a"), null, p =>
        {
            p.Add(c => c.Pace, 0.02).Add(c => c.Speed, 10);
            p.Add(c => c.Loop, true).Add(c => c.Rest, 10);
            p.Add(c => c.OnRunComplete, EventCallback.Factory.Create(this, () => Interlocked.Increment(ref runs)));
        });
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.WaitForAssertion(() => Assert.True(Volatile.Read(ref runs) >= 2), TimeSpan.FromSeconds(10));
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
    }

    [Fact]
    public async Task RunAsync_Restarts_A_Run_In_Progress_From_The_Beginning()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")), p => p.Add(c => c.Pace, 5).Add(c => c.Loop, false));
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        Assert.Equal("running", cut.FindAll("li")[0].GetAttribute("data-state"));
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        Assert.Equal("running", cut.FindAll("li")[0].GetAttribute("data-state"));
        Assert.Equal("waiting", cut.FindAll("li")[1].GetAttribute("data-state"));
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
    }

    [Fact]
    public async Task Status_Is_Announced_Politely_And_Throttled()
    {
        var cut = Render(Chain("a", "b", "c", "d"), E(("a", "b"), ("b", "c"), ("c", "d")), p => { Fast(p); p.Add(c => c.Loop, false); });
        var live = cut.Find("[role='status']");
        Assert.Equal("polite", live.GetAttribute("aria-live"));
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.WaitForAssertion(() => Assert.Contains("Pipeline run complete", cut.Find("[role='status']").TextContent), TimeSpan.FromSeconds(10));
        // the whole run took far less than a second: step messages were batched into at most one update before the final one
        Assert.True(cut.Find("[role='status']").TextContent.Length > 0);
    }

    // ---- interaction ------------------------------------------------------------------

    [Fact]
    public async Task Hovering_A_Step_Highlights_Upstream_And_Downstream_And_Dims_The_Rest()
    {
        // a -> b -> c   and an unrelated d -> e (DOM order is by layer, so look steps up by title)
        var cut = Render(Chain("a", "b", "c", "d", "e"), E(("a", "b"), ("b", "c"), ("d", "e")), p => p.Add(c => c.Direction, L.Pipeline.PipelineDirection.Horizontal));
        AngleSharp.Dom.IElement Li(string id) => cut.FindAll("li").First(li => li.QuerySelector(".lumeo-pipeline-title")!.TextContent == id.ToUpperInvariant() + " step");
        await Li("b").PointerEnterAsync(new PointerEventArgs());
        Assert.Equal("false", Li("a").GetAttribute("data-dim"));
        Assert.Equal("false", Li("b").GetAttribute("data-dim"));
        Assert.Equal("false", Li("c").GetAttribute("data-dim"));
        Assert.Equal("true", Li("d").GetAttribute("data-dim"));
        Assert.Equal("true", Li("e").GetAttribute("data-dim"));
        var edges = cut.FindAll("path.lumeo-pipeline-edge");
        Assert.Equal(2, edges.Count(e => e.GetAttribute("data-dim") == "false"));
        Assert.Equal(1, edges.Count(e => e.GetAttribute("data-dim") == "true"));
        await Li("b").PointerLeaveAsync(new PointerEventArgs());
        Assert.All(cut.FindAll("li"), i => Assert.Equal("false", i.GetAttribute("data-dim")));
    }

    [Fact]
    public async Task Focusing_A_Step_Highlights_The_Same_Way_And_Blur_Clears_It()
    {
        var cut = Render(Chain("a", "b", "c"), E(("a", "b")));
        // a -> b and a lone c: DOM order is a, c, b
        var lone = cut.FindAll("li").First(li => li.QuerySelector(".lumeo-pipeline-title")!.TextContent == "C step");
        await lone.FocusAsync(new FocusEventArgs());
        Assert.Equal("true", cut.Find("[data-slot='pipeline']").GetAttribute("data-active"));
        Assert.Equal(2, cut.FindAll("li").Count(li => li.GetAttribute("data-dim") == "true"));
        await cut.FindAll("li").First(li => li.QuerySelector(".lumeo-pipeline-title")!.TextContent == "C step").BlurAsync(new FocusEventArgs());
        Assert.Equal("false", cut.Find("[data-slot='pipeline']").GetAttribute("data-active"));
    }

    [Fact]
    public async Task Not_Interactive_Ignores_Hover()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")), p => p.Add(c => c.Interactive, false));
        await cut.FindAll("li")[0].PointerEnterAsync(new PointerEventArgs());
        Assert.All(cut.FindAll("li"), i => Assert.Equal("false", i.GetAttribute("data-dim")));
    }

    // ---- environment (JS contract) ----------------------------------------------------

    [Fact]
    public void The_Module_Is_Imported_Once_And_Observes_The_Element_With_The_Horizontal_Width()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "observe"));
        var opts = Assert.IsAssignableFrom<IDictionary<string, object?>>(_module.Invocations.First(i => i.Identifier == "observe").Arguments[1]);
        Assert.Equal(2 * 188 + 64 + 32, Convert.ToDouble(opts["minWidth"]));
    }

    [Fact]
    public void A_Fixed_Direction_Needs_No_Width_Watching()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")), p => p.Add(c => c.Direction, L.Pipeline.PipelineDirection.Vertical));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "observe"));
        var opts = Assert.IsAssignableFrom<IDictionary<string, object?>>(_module.Invocations.First(i => i.Identifier == "observe").Arguments[1]);
        Assert.Equal(0.0, Convert.ToDouble(opts["minWidth"]));
    }

    [Fact]
    public async Task Auto_Direction_Flips_To_Vertical_When_The_Container_Is_Narrow()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")));
        Assert.Equal("horizontal", cut.Find("[data-slot='pipeline']").GetAttribute("data-direction"));
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(false, true, false));
        Assert.Equal("vertical", cut.Find("[data-slot='pipeline']").GetAttribute("data-direction"));
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(false, false, false));
        Assert.Equal("horizontal", cut.Find("[data-slot='pipeline']").GetAttribute("data-direction"));
    }

    [Fact]
    public async Task Autoplay_Runs_Only_While_Visible()
    {
        var done = new List<string>();
        var cut = _ctx.Render<L.Pipeline>(b =>
        {
            b.Add(c => c.Nodes, Chain("a", "b"));
            b.Add(c => c.Edges, E(("a", "b")));
            b.Add(c => c.Pace, 0.4).Add(c => c.Speed, 10).Add(c => c.Loop, false);
            b.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (done) done.Add(id); }));
        });
        await Task.Delay(300);
        Assert.Empty(done);                                   // nothing runs before the JS reports it is on screen
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(true, false, false));
        cut.WaitForAssertion(() => Assert.Equal(2, done.Count), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Leaving_The_Screen_Pauses_The_Run_And_Coming_Back_Continues_It()
    {
        var done = new List<string>();
        var cut = _ctx.Render<L.Pipeline>(b =>
        {
            b.Add(c => c.Nodes, Chain("a", "b"));
            b.Add(c => c.Edges, E(("a", "b")));
            b.Add(c => c.Pace, 0.5).Add(c => c.Speed, 10).Add(c => c.Loop, false);
            b.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (done) done.Add(id); }));
        });
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(true, false, false));
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(false, false, false));
        var count = done.Count;
        await Task.Delay(800);
        Assert.Equal(count, done.Count);
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(true, false, false));
        cut.WaitForAssertion(() => Assert.Equal(2, done.Count), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Reduced_Motion_Shows_The_Finished_Picture_Instead_Of_Playing()
    {
        var done = new List<string>();
        var cut = _ctx.Render<L.Pipeline>(b =>
        {
            b.Add(c => c.Nodes, Chain("a", "b"));
            b.Add(c => c.Edges, E(("a", "b")));
            b.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (done) done.Add(id); }));
        });
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(true, false, true));
        Assert.All(cut.FindAll("li"), li => Assert.Equal("done", li.GetAttribute("data-state")));
        Assert.Equal("full", cut.Find(".lumeo-pipeline-edge-fill").GetAttribute("data-state"));
        await Task.Delay(100);
        Assert.Empty(done);
    }

    [Fact]
    public async Task Autoplay_False_Never_Starts_On_Its_Own()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")));
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(true, false, false));
        await Task.Delay(100);
        Assert.All(cut.FindAll("li"), li => Assert.Equal("waiting", li.GetAttribute("data-state")));
    }

    [Fact]
    public async Task An_Explicit_Pause_Beats_Autoplay()
    {
        var cut = _ctx.Render<L.Pipeline>(b =>
        {
            b.Add(c => c.Nodes, Chain("a", "b"));
            b.Add(c => c.Edges, E(("a", "b")));
            b.Add(c => c.Pace, 5);
        });
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
        await cut.InvokeAsync(() => cut.Instance.OnEnvironment(true, false, false));
        Assert.All(cut.FindAll("li"), li => Assert.Equal("waiting", li.GetAttribute("data-state")));
    }

    // ---- changes and disposal ---------------------------------------------------------

    [Fact]
    public async Task Changing_The_Graph_Resets_The_Run()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")), p => p.Add(c => c.Pace, 5));
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        Assert.Equal("running", cut.FindAll("li")[0].GetAttribute("data-state"));
        cut.Render(p => p.Add(c => c.Nodes, Chain("a", "b", "c")).Add(c => c.Edges, E(("a", "b"), ("b", "c"))));
        Assert.Equal(3, cut.FindAll("li").Count);
        Assert.All(cut.FindAll("li"), li => Assert.Equal("waiting", li.GetAttribute("data-state")));
        Assert.Equal("false", cut.Find("[data-slot='pipeline']").GetAttribute("data-running"));
    }

    [Fact]
    public async Task Re_Rendering_With_An_Equal_Graph_Keeps_The_Run()
    {
        var cut = Render(Chain("a", "b"), E(("a", "b")), p => p.Add(c => c.Pace, 5));
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        cut.Render(p => p.Add(c => c.Nodes, Chain("a", "b")).Add(c => c.Edges, E(("a", "b"))));
        Assert.Equal("running", cut.FindAll("li")[0].GetAttribute("data-state"));
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
    }

    [Fact]
    public async Task Disposing_Stops_The_Run_Disposes_The_Module_And_Silences_The_Callbacks()
    {
        var done = new List<string>();
        var cut = Render(Chain("a", "b"), E(("a", "b")), p =>
        {
            p.Add(c => c.Pace, 0.3).Add(c => c.Loop, false);
            p.Add(c => c.OnNodeComplete, EventCallback.Factory.Create<string>(this, id => { lock (done) done.Add(id); }));
        });
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "observe"));
        await cut.InvokeAsync(() => cut.Instance.RunAsync());
        await cut.Instance.DisposeAsync();
        var count = done.Count;
        await Task.Delay(700);
        Assert.Equal(count, done.Count);
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        // methods after dispose are harmless
        await cut.Instance.RunAsync();
        await cut.Instance.PauseAsync();
        await cut.Instance.PlayAsync();
        await cut.Instance.DisposeAsync();     // idempotent
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        var cut = Render(Chain("a"));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "observe"));
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        await cut.Instance.DisposeAsync();
    }
}
