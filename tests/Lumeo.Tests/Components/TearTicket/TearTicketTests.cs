using System.Reflection;
using System.Text.RegularExpressions;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.TearTicketTests;

/// <summary>
/// The gesture and the paper physics live in tear-ticket.js and are checked in a real browser; here the .NET side
/// is covered: the outline geometry (determinism, holes, notches, jitter), markup, the controlled/uncontrolled
/// Torn state, the interop contract, keyboard activation, callbacks and disposal.
/// </summary>
public class TearTicketTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/tear-ticket.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public TearTicketTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.TearTicket> Render(Action<ComponentParameterCollectionBuilder<L.TearTicket>>? p = null)
        => _ctx.Render<L.TearTicket>(b =>
        {
            b.Add(c => c.ChildContent, (RenderFragment)(t => t.AddContent(0, "Body text")));
            b.Add(c => c.Stub, (RenderFragment)(t => t.AddContent(0, "Stub text")));
            p?.Invoke(b);
        });

    private IDictionary<string, object?> InitOptions()
    {
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        return Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
    }

    private static int Count(string haystack, string needle) => Regex.Matches(haystack, Regex.Escape(needle)).Count;

    private static L.TearTicketGeometry.TicketShape Shape(double w = 460, double h = 250, double stub = 150, double radius = 16,
        int holes = 12, double holeSize = 6, double notch = 3, double roughness = 0, int seed = 7, bool vertical = false)
        => L.TearTicketGeometry.Compute(w, h, stub, radius, holes, holeSize, notch, roughness, seed, vertical);

    // ---- geometry --------------------------------------------------------------

    [Fact]
    public void The_Same_Parameters_Always_Draw_The_Same_Edge()
    {
        var a = Shape(roughness: 3, seed: 11);
        var b = Shape(roughness: 3, seed: 11);
        Assert.Equal(a.BodyPath, b.BodyPath);
        Assert.Equal(a.StubPath, b.StubPath);
        Assert.Equal(a.BodyCut, b.BodyCut);
        Assert.Equal(a.StubCut, b.StubCut);
    }

    [Fact]
    public void A_Different_Seed_Draws_A_Different_Jagged_Edge()
    {
        Assert.NotEqual(Shape(roughness: 3, seed: 1).BodyPath, Shape(roughness: 3, seed: 2).BodyPath);
    }

    [Fact]
    public void Without_Roughness_The_Seed_Changes_Nothing_And_The_Edge_Is_Straight()
    {
        var a = Shape(roughness: 0, seed: 1);
        var b = Shape(roughness: 0, seed: 999);
        Assert.Equal(a.BodyPath, b.BodyPath);
        Assert.Equal(a.StubPath, b.StubPath);
        // every vertex of the cut edge sits on the tear line (x = 310): no line segment leaves it
        var xs = Regex.Matches(a.BodyCut, @"L([\d.]+) ").Select(m => m.Groups[1].Value);
        Assert.All(xs, x => Assert.Equal("310", x));
    }

    [Fact]
    public void Roughness_Moves_Points_By_At_Most_The_Roughness_And_Both_Pieces_Share_Them()
    {
        var s = Shape(roughness: 4, seed: 5);
        var bodyX = Regex.Matches(s.BodyCut, @"L([\d.]+) ").Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Contains(bodyX, x => x != 310);
        Assert.All(bodyX, x => Assert.InRange(x, 306, 314));
        // the stub's cut edge is in the stub's local space (offset by TearU - Margin): the same offsets, shifted
        var shift = s.TearU - s.Margin;
        var stubX = Regex.Matches(s.StubCut, @"L([\d.]+) ").Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + shift).OrderBy(x => x).ToList();
        Assert.Equal(bodyX.OrderBy(x => x).Select(x => Math.Round(x, 1)), stubX.Select(x => Math.Round(x, 1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(30)]
    public void Each_Hole_Is_One_Arc_On_Each_Piece_Plus_Two_Notches(int holes)
    {
        var s = Shape(holes: holes, holeSize: 4, notch: 1);         // hole radius 2, notch radius 1
        Assert.Equal(holes, Count(s.BodyCut, "A2 2 "));
        Assert.Equal(holes, Count(s.StubCut, "A2 2 "));
        Assert.Equal(2, Count(s.BodyCut, "A1 1 "));
        Assert.Equal(2, Count(s.StubCut, "A1 1 "));
        Assert.Equal(holes + 1, s.Bridges.Count);
    }

    [Fact]
    public void The_Bridges_Plus_The_Bites_Add_Up_To_The_Tear_Line()
    {
        var s = Shape(holes: 10, holeSize: 5, notch: 3);
        var bridges = s.Bridges.Sum(b => b.V1 - b.V0);
        Assert.Equal(s.LineLength, bridges + 10 * 5 + 2 * 3, 6);
        Assert.Equal(250, s.LineLength);
    }

    [Fact]
    public void Holes_Notches_And_Sizes_Are_Limited_So_The_Outline_Stays_Valid()
    {
        var s = Shape(holes: 500, holeSize: 900, notch: 900, radius: 9999, stub: 99999, w: 20, h: double.NaN);
        Assert.Equal(60, s.Holes);
        Assert.Equal(40, s.Width);                       // MinSide
        Assert.Equal(250, s.Height);                     // NaN falls back to the default
        Assert.True(s.HoleSize <= s.Height / 60 * 0.84 + 1e-9);
        Assert.True(s.Notch <= 24);
        Assert.True(s.Radius <= 20);
        Assert.StartsWith("M", s.BodyPath);
        Assert.EndsWith("Z", s.BodyPath);
        Assert.DoesNotContain("NaN", s.BodyPath + s.StubPath);
        Assert.DoesNotContain("Infinity", s.BodyPath + s.StubPath);
    }

    [Fact]
    public void The_Vertical_Ticket_Is_The_Same_Outline_Turned_Around_With_Mirrored_Arcs()
    {
        var h = Shape(w: 300, h: 200, stub: 80, vertical: false, holes: 6);
        var v = Shape(w: 200, h: 300, stub: 80, vertical: true, holes: 6);
        Assert.Equal(h.TearU, v.TearU);
        Assert.Equal(h.Bridges.Count, v.Bridges.Count);
        Assert.Equal(Count(h.BodyCut, "A3 3 0 0 0 "), Count(v.BodyCut, "A3 3 0 0 1 "));   // arcs flip with the transpose
        Assert.Equal(0, Count(v.BodyCut, "A3 3 0 0 0 "));
        // the vertical cut edge runs along y = TearU
        var ys = Regex.Matches(v.BodyCut, @"[ML][\d.]+ ([\d.]+)").Select(m => m.Groups[1].Value);
        Assert.Contains("220", ys);
    }

    [Fact]
    public void The_Piece_Boxes_Cover_The_Ticket_Without_Overlapping_More_Than_The_Margin()
    {
        var s = Shape(roughness: 2, w: 460, stub: 150);
        Assert.Equal(0, s.BodyBox.X);
        Assert.Equal(s.TearU + s.Margin, s.BodyBox.W);
        Assert.Equal(s.TearU - s.Margin, s.StubBox.X);
        Assert.Equal(460, s.StubBox.X + s.StubBox.W);
        var vs = Shape(vertical: true, roughness: 2, h: 400, w: 260, stub: 110);
        Assert.Equal(400, vs.StubBox.Y + vs.StubBox.H);
        Assert.Equal(260, vs.BodyBox.W);
    }

    // ---- markup ----------------------------------------------------------------

    [Fact]
    public void Renders_The_Body_And_The_Stub_With_Their_Content()
    {
        var cut = Render();
        var root = cut.Find("[data-slot='tear-ticket']");
        Assert.Equal("idle", root.GetAttribute("data-state"));
        Assert.Equal("horizontal", root.GetAttribute("data-orientation"));
        Assert.Contains("Body text", cut.Find(".lumeo-tt-body-content").TextContent);
        Assert.Contains("Stub text", cut.Find(".lumeo-tt-stub-content").TextContent);
        var stub = cut.Find(".lumeo-tt-stub");
        Assert.Equal("button", stub.GetAttribute("role"));
        Assert.Equal("0", stub.GetAttribute("tabindex"));
        Assert.Equal("Tear off the stub", stub.GetAttribute("aria-label"));
        Assert.Empty(cut.FindAll(".lumeo-tt-art"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Localised_Default()
    {
        var cut = Render(p => p.Add(c => c.AriaLabel, "Use this ticket"));
        Assert.Equal("Use this ticket", cut.Find(".lumeo-tt-stub").GetAttribute("aria-label"));
    }

    [Fact]
    public void Vertical_Orientation_Is_Reflected_On_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Orientation, L.TearTicket.TicketOrientation.Vertical));
        Assert.Equal("vertical", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-orientation"));
        Assert.Equal(true, InitOptions()["vertical"]);
    }

    [Fact]
    public void Artwork_Renders_With_Alt_Text_And_An_Optional_Scrim()
    {
        var cut = Render(p => p.Add(c => c.Image, "art.jpg").Add(c => c.ImageAlt, "A harbour"));
        var img = cut.Find(".lumeo-tt-img");
        Assert.Equal("art.jpg", img.GetAttribute("src"));
        Assert.Equal("A harbour", img.GetAttribute("alt"));
        Assert.Equal("true", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-image"));
        Assert.NotEmpty(cut.FindAll(".lumeo-tt-scrim"));
        var noScrim = Render(p => p.Add(c => c.Image, "art.jpg").Add(c => c.Scrim, false));
        Assert.Empty(noScrim.FindAll(".lumeo-tt-scrim"));
        Assert.Equal("", noScrim.Find(".lumeo-tt-img").GetAttribute("alt"));
    }

    [Fact]
    public void Border_Draws_A_Hairline_Along_Each_Cut_Edge_And_Can_Be_Switched_Off()
    {
        var cut = Render(p => p.Add(c => c.BorderWidth, 2));
        var paths = cut.FindAll(".lumeo-tt-edge path");
        Assert.Equal(2, paths.Count);
        Assert.Equal("4", paths[0].GetAttribute("stroke-width"));           // the clip halves the stroke, so it is drawn at twice the width
        Assert.Empty(Render(p => p.Add(c => c.Border, false)).FindAll(".lumeo-tt-edge"));
    }

    [Fact]
    public void The_Outline_Is_Handed_To_Css_As_Clip_Path_Variables_And_The_Callers_Style_Is_Merged()
    {
        var cut = Render(p => p
            .Add(c => c.Class, "mx-auto")
            .AddUnmatched("data-testid", "tt")
            .AddUnmatched("style", "--lumeo-tear-ticket-background: red"));
        var root = cut.Find("[data-slot='tear-ticket']");
        Assert.Contains("lumeo-tear-ticket", root.ClassName);
        Assert.Contains("mx-auto", root.ClassName);
        Assert.Equal("tt", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-tear-ticket-w:460px;", style);
        Assert.Contains("--lumeo-tear-ticket-h:250px;", style);
        Assert.Contains("--lumeo-tear-ticket-body-clip:path('M", style);
        Assert.Contains("--lumeo-tear-ticket-stub-clip:path('M", style);
        Assert.Contains("--lumeo-tear-ticket-shift-x:75px;", style);
        Assert.EndsWith("--lumeo-tear-ticket-background: red", style);          // the caller's value comes last and wins
    }

    [Fact]
    public void Disabled_Is_Inert_And_Marked()
    {
        var cut = Render(p => p.Add(c => c.Disabled, true));
        Assert.Equal("true", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-disabled"));
        var stub = cut.Find(".lumeo-tt-stub");
        Assert.Equal("-1", stub.GetAttribute("tabindex"));
        Assert.Equal("true", stub.GetAttribute("aria-disabled"));
    }

    // ---- torn state ------------------------------------------------------------

    [Fact]
    public void DefaultTorn_Starts_With_The_Stub_Gone_And_Out_Of_The_Tab_Order()
    {
        var cut = Render(p => p.Add(c => c.DefaultTorn, true));
        Assert.Equal("torn", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
        var stub = cut.Find(".lumeo-tt-stub");
        Assert.Equal("-1", stub.GetAttribute("tabindex"));
        Assert.Equal("true", stub.GetAttribute("aria-hidden"));
        Assert.Equal("Stub torn off", cut.Find(".lumeo-tt-live").TextContent);
        Assert.Equal(true, InitOptions()["torn"]);
    }

    [Fact]
    public async Task A_Rerender_With_The_Same_Parent_Value_Does_Not_Rewind_A_Tear()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.NotifyTorn());
        Assert.Equal("torn", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
        // the parent re-renders and still passes Torn = false (an uncontrolled parent)
        cut.Render(p => p.Add(c => c.Torn, false).Add(c => c.Width, 460));
        Assert.Equal("torn", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
        cut.Render(p => p.Add(c => c.Torn, false).Add(c => c.Width, 470));
        Assert.Equal("torn", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
    }

    [Fact]
    public void A_Changed_Parent_Value_Is_Adopted_Both_Ways_And_The_Module_Is_Told()
    {
        var cut = Render(p => p.Add(c => c.Torn, false));
        cut.Render(p => p.Add(c => c.Torn, true));
        Assert.Equal("torn", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
        Assert.Contains(_module.Invocations, i => i.Identifier == "setTorn" && Equals(i.Arguments[1], true));
        cut.Render(p => p.Add(c => c.Torn, false));
        Assert.Equal("idle", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
        Assert.Contains(_module.Invocations, i => i.Identifier == "setTorn" && Equals(i.Arguments[1], false));
    }

    [Fact]
    public async Task NotifyTorn_Raises_TornChanged_And_OnTear_Once()
    {
        var changes = new List<bool>();
        var tears = 0;
        var cut = Render(p => p
            .Add(c => c.TornChanged, EventCallback.Factory.Create<bool>(this, v => changes.Add(v)))
            .Add(c => c.OnTear, EventCallback.Factory.Create(this, () => tears++)));
        await cut.InvokeAsync(() => cut.Instance.NotifyTorn());
        Assert.Equal(new[] { true }, changes);
        Assert.Equal(1, tears);
        Assert.Equal("Stub torn off", cut.Find(".lumeo-tt-live").TextContent);
        // JS already shows the torn state, so the render that follows must not send setTorn
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "setTorn");
    }

    [Fact]
    public async Task RestoreAsync_Puts_The_Stub_Back_And_Raises_TornChanged_False()
    {
        var changes = new List<bool>();
        var cut = Render(p => p.Add(c => c.DefaultTorn, true)
            .Add(c => c.TornChanged, EventCallback.Factory.Create<bool>(this, v => changes.Add(v))));
        await cut.InvokeAsync(() => cut.Instance.RestoreAsync());
        Assert.Equal(new[] { false }, changes);
        Assert.Equal("idle", cut.Find("[data-slot='tear-ticket']").GetAttribute("data-state"));
        Assert.Contains(_module.Invocations, i => i.Identifier == "setTorn" && Equals(i.Arguments[1], false));
        await cut.InvokeAsync(() => cut.Instance.RestoreAsync());               // already restored: nothing more
        Assert.Single(changes);
    }

    // ---- keyboard --------------------------------------------------------------

    [Theory]
    [InlineData("Enter")]
    [InlineData(" ")]
    public async Task Enter_And_Space_Tear_The_Stub_With_The_Animated_Sequence(string key)
    {
        var cut = Render();
        await cut.Find(".lumeo-tt-stub").KeyDownAsync(new KeyboardEventArgs { Key = key });
        var tear = Assert.Single(_module.Invocations, i => i.Identifier == "tear");
        Assert.IsType<ElementReference>(tear.Arguments[0]);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("Tab")]
    [InlineData("Escape")]
    [InlineData("ArrowRight")]
    public async Task Other_Keys_Do_Nothing(string key)
    {
        var cut = Render();
        await cut.Find(".lumeo-tt-stub").KeyDownAsync(new KeyboardEventArgs { Key = key });
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "tear");
    }

    [Fact]
    public async Task A_Disabled_Or_Already_Torn_Ticket_Ignores_The_Keyboard_And_TearAsync()
    {
        var disabled = Render(p => p.Add(c => c.Disabled, true));
        await disabled.Find(".lumeo-tt-stub").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });
        await disabled.InvokeAsync(() => disabled.Instance.TearAsync());
        var torn = Render(p => p.Add(c => c.DefaultTorn, true));
        await torn.Find(".lumeo-tt-stub").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });
        await torn.InvokeAsync(() => torn.Instance.TearAsync());
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "tear");
    }

    // ---- interop contract ------------------------------------------------------

    [Fact]
    public void Init_Imports_The_Module_By_Versioned_Path_And_Passes_The_Geometry_And_Defaults()
    {
        Render();
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "import" && i.Arguments.Any(a => a is string s && s.StartsWith(BarePath)));
        var o = InitOptions();
        Assert.Equal(460.0, o["width"]);
        Assert.Equal(250.0, o["height"]);
        Assert.Equal(310.0, o["tearU"]);
        Assert.Equal(30.0, o["tearAngle"]);
        Assert.Equal(30.0, o["stretch"]);
        Assert.Equal(0.45, o["resistance"]);
        Assert.Equal(4.0, o["rotate"]);
        Assert.Equal(9.0, o["tiltMax"]);
        Assert.Equal(260.0, o["tiltReach"]);
        Assert.Equal(6.0, o["parallax"]);
        Assert.Equal(1000.0, o["perspective"]);
        Assert.Equal(true, o["tilt"]);
        Assert.Equal(false, o["disabled"]);
        Assert.Equal(false, o["torn"]);
        var bridges = Assert.IsType<double[][]>(o["bridges"]);
        Assert.Equal(13, bridges.Length);
    }

    [Fact]
    public void Out_Of_Range_Values_Are_Clamped_Before_They_Reach_The_Module()
    {
        Render(p => p
            .Add(c => c.TearAngle, 500).Add(c => c.Stretch, -3).Add(c => c.Resistance, 9)
            .Add(c => c.Rotate, 400).Add(c => c.TiltMax, 400).Add(c => c.TiltReach, -1)
            .Add(c => c.Parallax, 999).Add(c => c.Perspective, 1));
        var o = InitOptions();
        Assert.Equal(80.0, o["tearAngle"]);
        Assert.Equal(2.0, o["stretch"]);
        Assert.Equal(1.0, o["resistance"]);
        Assert.Equal(45.0, o["rotate"]);
        Assert.Equal(45.0, o["tiltMax"]);
        Assert.Equal(0.0, o["tiltReach"]);
        Assert.Equal(40.0, o["parallax"]);
        Assert.Equal(200.0, o["perspective"]);
    }

    [Fact]
    public void Non_Finite_Numbers_Fall_Back_To_Their_Defaults()
    {
        Render(p => p.Add(c => c.TearAngle, double.NaN).Add(c => c.Resistance, double.PositiveInfinity).Add(c => c.Rotate, double.NaN));
        var o = InitOptions();
        Assert.Equal(30.0, o["tearAngle"]);
        Assert.Equal(0.45, o["resistance"]);
        Assert.Equal(4.0, o["rotate"]);
    }

    [Fact]
    public void Changing_A_Parameter_Pushes_Configure_And_A_Rerender_With_The_Same_Values_Does_Not()
    {
        var cut = Render();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Width, 460));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.TearAngle, 45));
        var cfg = Assert.Single(_module.Invocations, i => i.Identifier == "configure");
        Assert.Equal(45.0, ((IDictionary<string, object?>)cfg.Arguments[1]!)["tearAngle"]);
    }

    [Fact]
    public void Changing_The_Holes_Redraws_The_Outline_And_Sends_The_New_Bridges()
    {
        var cut = Render();
        var before = cut.Find("[data-slot='tear-ticket']").GetAttribute("style");
        cut.Render(p => p.Add(c => c.Holes, 4));
        Assert.NotEqual(before, cut.Find("[data-slot='tear-ticket']").GetAttribute("style"));
        var cfg = Assert.Single(_module.Invocations, i => i.Identifier == "configure");
        Assert.Equal(5, ((double[][])((IDictionary<string, object?>)cfg.Arguments[1]!)["bridges"]!).Length);
    }

    [Fact]
    public async Task TearAsync_Calls_The_Module()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.TearAsync());
        Assert.Single(_module.Invocations, i => i.Identifier == "tear");
    }

    // ---- disposal --------------------------------------------------------------

    [Fact]
    public async Task Disposal_Tells_The_Module_Disposes_It_And_Ignores_Late_Callbacks()
    {
        var tears = 0;
        var cut = Render(p => p.Add(c => c.OnTear, EventCallback.Factory.Create(this, () => tears++)));
        var instance = cut.Instance;
        await instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
        await instance.DisposeAsync();                                   // idempotent
        await cut.InvokeAsync(() => instance.NotifyTorn());              // late call from JS: ignored
        Assert.Equal(0, tears);
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        var ex = await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask());
        Assert.Null(ex);
    }
}
