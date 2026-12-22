using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.MorphingDockTests;

/// <summary>
/// Measuring and the size animation live in morphing-dock.js (checked in a real browser). Here: the item
/// registry and toolbar markup, open/switch/close rules, callbacks, keyboard, the layout message sent to
/// the module, click-outside wiring, the spring easing and disposal.
/// </summary>
public class MorphingDockTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/morphing-dock.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public MorphingDockTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
        _module.Setup<bool>("layout", _ => true).SetResult(true);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static RenderFragment Items(params (string Id, string Label, string Content, bool Disabled)[] items) => b =>
    {
        var seq = 0;
        foreach (var it in items)
        {
            b.OpenComponent<L.MorphingDockItem>(seq++);
            b.AddComponentParameter(seq++, nameof(L.MorphingDockItem.Id), it.Id);
            b.AddComponentParameter(seq++, nameof(L.MorphingDockItem.Label), it.Label);
            b.AddComponentParameter(seq++, nameof(L.MorphingDockItem.Disabled), it.Disabled);
            b.AddComponentParameter(seq++, nameof(L.MorphingDockItem.Icon), (RenderFragment)(i => i.AddMarkupContent(0, "<svg class=\"ico\"></svg>")));
            b.AddComponentParameter(seq++, nameof(L.MorphingDockItem.ChildContent), (RenderFragment)(c => c.AddMarkupContent(0, $"<p class=\"content\">{it.Content}</p>")));
            b.CloseComponent();
        }
    };

    private static RenderFragment Three() => Items(("a", "Alpha", "first panel", false), ("b", "Beta", "second panel", false), ("c", "Gamma", "third panel", false));

    private IRenderedComponent<L.MorphingDock> Render(Action<ComponentParameterCollectionBuilder<L.MorphingDock>>? p = null, RenderFragment? items = null)
        => _ctx.Render<L.MorphingDock>(b =>
        {
            b.Add(c => c.ChildContent, items ?? Three());
            p?.Invoke(b);
        });

    private static IReadOnlyList<string?> ActiveFlags(IRenderedComponent<L.MorphingDock> cut)
        => cut.FindAll(".lumeo-mdock-btn").Select(b => b.GetAttribute("aria-expanded")).ToList();

    // ---- markup ----------------------------------------------------------------

    [Fact]
    public void An_Empty_Dock_Renders_An_Empty_Toolbar()
    {
        var cut = _ctx.Render<L.MorphingDock>();
        Assert.Empty(cut.FindAll(".lumeo-mdock-btn"));
        Assert.Equal("toolbar", cut.Find("[data-bar]").GetAttribute("role"));
    }

    [Fact]
    public void Each_Item_Becomes_A_Labelled_Collapsed_Button_In_A_Toolbar()
    {
        var cut = Render();
        var bar = cut.Find("[role='toolbar']");
        Assert.Equal("Dock", bar.GetAttribute("aria-label"));
        var btns = cut.FindAll(".lumeo-mdock-btn");
        Assert.Equal(3, btns.Count);
        Assert.Equal("Alpha", btns[0].GetAttribute("aria-label"));
        Assert.Equal("button", btns[0].GetAttribute("type"));
        Assert.Equal(new[] { "false", "false", "false" }, ActiveFlags(cut));
        Assert.All(btns, b => Assert.Null(b.GetAttribute("aria-controls")));
        Assert.NotNull(btns[0].QuerySelector("svg.ico"));
        Assert.Empty(cut.FindAll("[data-panel]"));
        Assert.Equal("closed", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(p => p.Add(c => c.AriaLabel, "Tools"));
        Assert.Equal("Tools", cut.Find("[role='toolbar']").GetAttribute("aria-label"));
    }

    [Fact]
    public void An_Item_Without_A_Label_Falls_Back_To_Its_Id()
    {
        var cut = Render(items: Items(("solo", "", "x", false)));
        Assert.Equal("solo", cut.Find(".lumeo-mdock-btn").GetAttribute("aria-label"));
    }

    [Fact]
    public void Class_Is_Merged_And_Style_Is_Merged_With_The_Components_Variables()
    {
        var cut = Render(p => p
            .Add(c => c.Class, "mx-auto")
            .AddUnmatched("data-testid", "md")
            .AddUnmatched("style", "--lumeo-mdock-surface: red"));
        var root = cut.Find("[data-slot='morphing-dock']");
        Assert.Contains("lumeo-mdock", root.ClassName);
        Assert.Contains("mx-auto", root.ClassName);
        Assert.Equal("md", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-mdock-btn:46px", style);
        Assert.Contains("--lumeo-mdock-radius:30px", style);
        Assert.Contains("--lumeo-mdock-ease:linear(", style);
        Assert.Contains("--lumeo-mdock-surface: red", style);
    }

    [Theory]
    [InlineData(5, 28)]
    [InlineData(500, 96)]
    [InlineData(50, 50)]
    public void ButtonSize_Is_Clamped(int size, int expected)
    {
        var cut = Render(p => p.Add(c => c.ButtonSize, size));
        Assert.Contains($"--lumeo-mdock-btn:{expected}px;", cut.Find("[data-slot='morphing-dock']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(99, 32)]
    public void Gap_Is_Clamped(int gap, int expected)
    {
        var cut = Render(p => p.Add(c => c.Gap, gap));
        Assert.Contains($"--lumeo-mdock-gap:{expected}px;", cut.Find("[data-slot='morphing-dock']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(400, 64)]
    public void Radius_Is_Clamped(int radius, int expected)
    {
        var cut = Render(p => p.Add(c => c.Radius, radius));
        Assert.Contains($"--lumeo-mdock-radius:{expected}px;", cut.Find("[data-slot='morphing-dock']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(100, 24)]
    public void Blur_Is_Clamped(int blur, int expected)
    {
        var cut = Render(p => p.Add(c => c.Blur, blur));
        Assert.Contains($"--lumeo-mdock-blur:{expected}px;", cut.Find("[data-slot='morphing-dock']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(L.MorphingDock.DockPosition.BottomCenter, "bottom-center")]
    [InlineData(L.MorphingDock.DockPosition.BottomLeft, "bottom-left")]
    [InlineData(L.MorphingDock.DockPosition.BottomRight, "bottom-right")]
    [InlineData(L.MorphingDock.DockPosition.TopCenter, "top-center")]
    [InlineData(L.MorphingDock.DockPosition.Inline, "inline")]
    public void Position_Is_A_Data_Attribute(L.MorphingDock.DockPosition position, string expected)
    {
        var cut = Render(p => p.Add(c => c.Position, position));
        Assert.Equal(expected, cut.Find("[data-slot='morphing-dock']").GetAttribute("data-position"));
    }

    // ---- open, switch, close -----------------------------------------------------

    [Fact]
    public void Clicking_An_Icon_Opens_Its_Panel_As_A_Labelled_Region()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        Assert.Equal(new[] { "false", "true", "false" }, ActiveFlags(cut));
        var btn = cut.FindAll(".lumeo-mdock-btn")[1];
        var panel = cut.Find("[data-panel]");
        Assert.Equal("region", panel.GetAttribute("role"));
        Assert.Equal(panel.Id, btn.GetAttribute("aria-controls"));
        Assert.Equal(btn.Id, panel.GetAttribute("aria-labelledby"));
        Assert.Equal("second panel", cut.Find(".content").TextContent);
        Assert.Equal("open", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
        Assert.Equal("-1", panel.GetAttribute("tabindex"));
    }

    [Fact]
    public void Clicking_The_Open_Icon_Collapses_The_Dock()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        Assert.Equal(new[] { "false", "false", "false" }, ActiveFlags(cut));
        Assert.Equal("closed", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
    }

    [Fact]
    public void Switching_Keeps_The_Old_Panel_As_A_Leaving_Layer_Until_The_Resize_Settles()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        cut.FindAll(".lumeo-mdock-btn")[2].Click();
        var panels = cut.FindAll("[data-panel]");
        Assert.Equal(2, panels.Count);
        var leaving = panels.Single(p => p.GetAttribute("data-state") == "leaving");
        Assert.Equal("true", leaving.GetAttribute("aria-hidden"));
        Assert.True(leaving.HasAttribute("inert"));
        Assert.Equal("first panel", leaving.TextContent);
        Assert.Equal("active", panels.Single(p => p.GetAttribute("data-state") != "leaving").GetAttribute("data-state"));
    }

    [Fact]
    public async Task Settling_The_Latest_Resize_Removes_The_Leaving_Panel_But_A_Stale_One_Does_Not()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        var version = LastLayoutVersion();
        await cut.InvokeAsync(() => cut.Instance.NotifySettled(version - 1));
        Assert.Equal(2, cut.FindAll("[data-panel]").Count);
        await cut.InvokeAsync(() => cut.Instance.NotifySettled(version));
        Assert.Single(cut.FindAll("[data-panel]"));
    }

    [Fact]
    public async Task Closing_Keeps_The_Panel_While_The_Dock_Shrinks_Then_Drops_It()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        Assert.Equal("leaving", cut.Find("[data-panel]").GetAttribute("data-state"));
        await cut.InvokeAsync(() => cut.Instance.NotifySettled(LastLayoutVersion()));
        Assert.Empty(cut.FindAll("[data-panel]"));
    }

    [Fact]
    public void A_Disabled_Item_Cannot_Be_Opened()
    {
        var cut = Render(items: Items(("a", "Alpha", "x", true), ("b", "Beta", "y", false)));
        Assert.True(cut.FindAll(".lumeo-mdock-btn")[0].HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[data-panel]"));
    }

    [Fact]
    public async Task OpenAsync_And_CloseAsync_Drive_The_Dock_And_Ignore_Unknown_Or_Disabled_Ids()
    {
        var cut = Render(items: Items(("a", "Alpha", "x", false), ("d", "Dis", "y", true)));
        await cut.InvokeAsync(() => cut.Instance.OpenAsync("zzz"));
        await cut.InvokeAsync(() => cut.Instance.OpenAsync("d"));
        Assert.Empty(cut.FindAll("[data-panel]"));
        await cut.InvokeAsync(() => cut.Instance.OpenAsync("a"));
        Assert.Equal("open", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
        await cut.InvokeAsync(() => cut.Instance.CloseAsync());
        Assert.Equal("closed", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
    }

    // ---- value and callbacks -----------------------------------------------------

    [Fact]
    public void DefaultActiveItem_Opens_That_Panel_At_First()
    {
        var cut = Render(p => p.Add(c => c.DefaultActiveItem, "c"));
        Assert.Equal(new[] { "false", "false", "true" }, ActiveFlags(cut));
        Assert.Equal("third panel", cut.Find(".content").TextContent);
    }

    [Fact]
    public void An_Unknown_Active_Id_Keeps_The_Dock_Collapsed()
    {
        var cut = Render(p => p.Add(c => c.ActiveItem, "nope"));
        Assert.Equal("closed", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
        Assert.Empty(cut.FindAll("[data-panel]"));
    }

    [Fact]
    public void ActiveItem_Is_Bindable_Both_Ways()
    {
        string? active = null;
        var cut = Render(p => p
            .Add(c => c.ActiveItem, active)
            .Add(c => c.ActiveItemChanged, EventCallback.Factory.Create<string?>(this, v => active = v)));
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        Assert.Equal("b", active);
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        Assert.Null(active);
        cut.Render(p => p.Add(c => c.ActiveItem, "c"));
        Assert.Equal(new[] { "false", "false", "true" }, ActiveFlags(cut));
        cut.Render(p => p.Add(c => c.ActiveItem, (string?)null));
        Assert.Equal(new[] { "false", "false", "false" }, ActiveFlags(cut));
    }

    [Fact]
    public void An_Unbound_Dock_Stays_Open_When_The_Parent_Renders_Again()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        cut.Render(p => p.Add(c => c.Gap, 12));
        Assert.Equal(new[] { "false", "true", "false" }, ActiveFlags(cut));
    }

    [Fact]
    public void OnOpenChange_Fires_On_Open_And_Close_But_Not_When_Switching()
    {
        var events = new List<bool>();
        var cut = Render(p => p.Add(c => c.OnOpenChanged, EventCallback.Factory.Create<bool>(this, events.Add)));
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        cut.FindAll(".lumeo-mdock-btn")[2].Click();
        Assert.Equal(new[] { true }, events);
        cut.FindAll(".lumeo-mdock-btn")[2].Click();
        Assert.Equal(new[] { true, false }, events);
    }

    // ---- keyboard --------------------------------------------------------------

    [Fact]
    public void Escape_Collapses_An_Open_Dock_And_Asks_For_Focus_Back_On_The_Icon()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        cut.Find("[data-slot='morphing-dock']").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("closed", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
        var last = LastLayout();
        Assert.Equal("button", last["focus"]);
        Assert.EndsWith("-btn-b", (string)last["focusButtonId"]!);
    }

    [Fact]
    public void Escape_On_A_Collapsed_Dock_Does_Nothing()
    {
        var events = 0;
        var cut = Render(p => p.Add(c => c.OnOpenChanged, EventCallback.Factory.Create<bool>(this, _ => events++)));
        cut.Find("[data-slot='morphing-dock']").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(0, events);
    }

    [Fact]
    public void Opening_Asks_For_Focus_To_Move_Into_The_Panel()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        Assert.Equal("panel", LastLayout()["focus"]);
    }

    // ---- layout message ----------------------------------------------------------

    [Fact]
    public void The_First_Layout_Is_Immediate_And_Carries_The_Panel_Size_Hints()
    {
        var cut = _ctx.Render<L.MorphingDock>(b => b
            .Add(c => c.PanelWidth, 300)
            .Add(c => c.DefaultActiveItem, "a")
            .Add(c => c.ChildContent, (RenderFragment)(r =>
            {
                r.OpenComponent<L.MorphingDockItem>(0);
                r.AddComponentParameter(1, nameof(L.MorphingDockItem.Id), "a");
                r.AddComponentParameter(2, nameof(L.MorphingDockItem.Width), (int?)410);
                r.AddComponentParameter(3, nameof(L.MorphingDockItem.Height), (int?)200);
                r.CloseComponent();
            })));
        var first = _module.Invocations.First(i => i.Identifier == "layout");
        var o = (IDictionary<string, object?>)first.Arguments[1]!;
        Assert.Equal(true, o["immediate"]);
        Assert.Equal(true, o["open"]);
        Assert.Equal(410, o["width"]);
        Assert.Equal(200, o["height"]);
        Assert.Equal(1, o["buttons"]);
        Assert.Equal("bottom-center", o["position"]);
        _ = cut;
    }

    [Fact]
    public void Later_Layouts_Animate_And_Use_The_Docks_PanelWidth_Without_A_Hint()
    {
        var cut = Render(p => p.Add(c => c.PanelWidth, 280));
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        var o = LastLayout();
        Assert.Equal(false, o["immediate"]);
        Assert.Equal(280, o["width"]);
        Assert.Null(o["height"]);
    }

    [Fact]
    public async Task A_Layout_The_Module_Declines_Is_Sent_Again_On_The_Next_Render()
    {
        await using var ctx = new BunitContext();
        ctx.AddLumeoServices();
        var module = ctx.JSInterop.SetupModule(ModulePath());
        module.Mode = JSRuntimeMode.Loose;            // layout is not set up, so it answers false: "not applied"
        var cut = ctx.Render<L.MorphingDock>(b => b.Add(c => c.ChildContent, Three()));
        var first = module.Invocations.Count(i => i.Identifier == "layout");
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        Assert.True(module.Invocations.Count(i => i.Identifier == "layout") > first);
        var last = (IDictionary<string, object?>)module.Invocations.Last(i => i.Identifier == "layout").Arguments[1]!;
        Assert.Equal(true, last["immediate"]);       // still never applied, so still the first layout
    }

    // ---- click outside -----------------------------------------------------------

    [Fact]
    public async Task A_Press_Outside_Collapses_An_Open_Dock_Without_Moving_Focus()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        var root = cut.Find("[data-slot='morphing-dock']");
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "registerClickOutside" && (string?)i.Arguments[0] == root.Id);
        var interop = _ctx.Services.GetRequiredService<ComponentInteropService>();
        await cut.InvokeAsync(() => interop.OnClickOutside(root.Id!));
        Assert.Equal("closed", cut.Find("[data-slot='morphing-dock']").GetAttribute("data-state"));
        Assert.Null(LastLayout()["focus"]);
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "unregisterClickOutside");
    }

    [Fact]
    public void CloseOnOutsideClick_False_Registers_Nothing()
    {
        var cut = Render(p => p.Add(c => c.CloseOnOutsideClick, false));
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "registerClickOutside");
    }

    // ---- spring ------------------------------------------------------------------

    [Fact]
    public void The_Spring_Easing_Starts_At_0_Ends_At_1_And_Has_33_Points()
    {
        var (css, ms) = L.MorphingDock.SpringEasing(380, 34);
        Assert.StartsWith("linear(0, ", css);
        Assert.EndsWith(", 1)", css);
        Assert.Equal(33, css["linear(".Length..^1].Split(',').Length);
        Assert.InRange(ms, 120, 1000);
    }

    [Fact]
    public void A_Lower_Damping_Overshoots_And_A_Stiffer_Spring_Is_Faster()
    {
        static double Max(string css) => css["linear(".Length..^1].Split(',').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).Max();
        Assert.True(Max(L.MorphingDock.SpringEasing(380, 10).Easing) > 1.05);
        Assert.True(Max(L.MorphingDock.SpringEasing(380, 60).Easing) <= 1.0001);
        Assert.True(L.MorphingDock.SpringEasing(900, 40).DurationMs < L.MorphingDock.SpringEasing(100, 20).DurationMs);
    }

    [Theory]
    [InlineData(double.NaN, double.NaN)]
    [InlineData(-5.0, 0.0)]
    [InlineData(1e9, 1e9)]
    public void Bad_Spring_Values_Still_Produce_A_Usable_Easing(double stiffness, double damping)
    {
        var cut = Render(p => p.Add(c => c.Stiffness, stiffness).Add(c => c.Damping, damping));
        var style = cut.Find("[data-slot='morphing-dock']").GetAttribute("style")!;
        Assert.Contains("--lumeo-mdock-ease:linear(", style);
        Assert.DoesNotContain("NaN", style);
        Assert.DoesNotContain("Infinity", style);
    }

    // ---- disposal ----------------------------------------------------------------

    [Fact]
    public async Task Dispose_Releases_The_Element_And_Unregisters_Click_Outside_Once()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        await cut.Instance.DisposeAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "unregisterClickOutside");
        await cut.Instance.DisposeAsync();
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

    [Fact]
    public async Task Notifications_After_Dispose_Are_Ignored()
    {
        var cut = Render();
        cut.FindAll(".lumeo-mdock-btn")[0].Click();
        cut.FindAll(".lumeo-mdock-btn")[1].Click();
        var v = LastLayoutVersion();
        await cut.Instance.DisposeAsync();
        var ex = await Record.ExceptionAsync(() => cut.InvokeAsync(() => cut.Instance.NotifySettled(v)));
        Assert.Null(ex);
    }

    // ---- helpers -----------------------------------------------------------------

    private IDictionary<string, object?> LastLayout()
    {
        var inv = _module.Invocations.Last(i => i.Identifier == "layout");
        return (IDictionary<string, object?>)inv.Arguments[1]!;
    }

    private int LastLayoutVersion() => (int)LastLayout()["version"]!;
}
