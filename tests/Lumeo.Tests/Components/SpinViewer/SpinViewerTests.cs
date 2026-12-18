using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.SpinViewerTests;

/// <summary>
/// The WebGL renderer and glTF loader live in spin-viewer.js and are checked in a real browser; here the
/// .NET side is covered: markup, parameter clamping into the options bag, hotspot markup, the interop
/// contract of the public methods, callbacks and disposal.
/// </summary>
public class SpinViewerTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/spin-viewer.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public SpinViewerTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.SpinViewer> Render(Action<ComponentParameterCollectionBuilder<L.SpinViewer>>? p = null)
        => _ctx.Render<L.SpinViewer>(b =>
        {
            b.Add(c => c.Model, "models/test.glb");
            p?.Invoke(b);
        });

    private IDictionary<string, object?> InitOptions()
    {
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        return Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
    }

    // ---- markup ----------------------------------------------------------------

    [Fact]
    public void Without_A_Model_It_Renders_An_Empty_Stage_With_The_Localised_Placeholder_And_Starts_No_Renderer()
    {
        var cut = _ctx.Render<L.SpinViewer>();
        var root = cut.Find("[data-slot='spin-viewer']");
        Assert.Equal("empty", root.GetAttribute("data-state"));
        Assert.Contains("No model to show", cut.Find(".lumeo-spin-placeholder").TextContent);
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Root_Is_A_Focusable_Labelled_Group()
    {
        var cut = Render();
        var root = cut.Find("[data-slot='spin-viewer']");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        Assert.Contains("arrow keys", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(p => p.Add(c => c.AriaLabel, "Kettle"));
        Assert.Equal("Kettle", cut.Find("[data-slot='spin-viewer']").GetAttribute("aria-label"));
    }

    [Fact]
    public void Hint_Defaults_To_The_Localised_Text_And_Can_Be_Hidden_Or_Replaced()
    {
        Assert.Equal("Drag to spin", Render().Find(".lumeo-spin-hint").TextContent.Trim());
        Assert.Empty(Render(p => p.Add(c => c.Hint, "")).FindAll(".lumeo-spin-hint"));
        Assert.Equal("Turn it", Render(p => p.Add(c => c.Hint, "Turn it")).Find(".lumeo-spin-hint").TextContent.Trim());
    }

    [Fact]
    public void Class_Is_Merged_And_Additional_Attributes_And_Style_Reach_The_Root()
    {
        var cut = Render(p => p
            .Add(c => c.Class, "max-w-sm")
            .AddUnmatched("data-testid", "sv")
            .AddUnmatched("style", "--lumeo-spin-viewer-accent: red"));
        var root = cut.Find("[data-slot='spin-viewer']");
        Assert.Contains("lumeo-spin-viewer", root.ClassName);
        Assert.Contains("max-w-sm", root.ClassName);
        Assert.Equal("sv", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-spin-viewer-aspect:1.3333", style);
        Assert.Contains("--lumeo-spin-viewer-accent: red", style);
    }

    [Theory]
    [InlineData(2.0, "2")]
    [InlineData(0.0, "1.3333")]
    [InlineData(-3.0, "1.3333")]
    [InlineData(double.NaN, "1.3333")]
    [InlineData(100.0, "4")]
    [InlineData(0.01, "0.25")]
    public void Aspect_Is_Clamped(double aspect, string expected)
    {
        var cut = Render(p => p.Add(c => c.Aspect, aspect));
        Assert.Contains($"--lumeo-spin-viewer-aspect:{expected};", cut.Find("[data-slot='spin-viewer']").GetAttribute("style"));
    }

    // ---- hotspots --------------------------------------------------------------

    [Fact]
    public void Hotspots_Render_As_Buttons_With_Cards_And_Invariant_Numbers()
    {
        var cut = Render(p => p.Add(c => c.Hotspots, new List<L.SpinViewer.Hotspot>
        {
            new("Spout", new[] { 0.5, 1.25, -2.0 }, new[] { 0.0, 0.0, 1.0 }, "A narrow tip."),
            new("Knob", new[] { 0.0, 1.0, 0.0 }),
        }));
        var pins = cut.FindAll(".lumeo-spin-pin");
        Assert.Equal(2, pins.Count);
        Assert.Equal("0.5,1.25,-2", pins[0].GetAttribute("data-p"));
        Assert.Equal("0,0,1", pins[0].GetAttribute("data-n"));
        Assert.Null(pins[1].GetAttribute("data-n"));
        var btn = pins[0].QuerySelector("button")!;
        Assert.Equal("Spout", btn.GetAttribute("aria-label"));
        Assert.Equal("button", btn.GetAttribute("type"));
        Assert.True(pins[0].QuerySelector(".lumeo-spin-pin-card")!.HasAttribute("hidden"));
        Assert.Contains("A narrow tip.", pins[0].QuerySelector(".lumeo-spin-pin-card")!.TextContent);
        Assert.Null(pins[1].QuerySelector(".lumeo-spin-pin-desc"));
    }

    [Fact]
    public void Invalid_Hotspots_Are_Skipped_And_The_Count_Is_Capped()
    {
        var list = new List<L.SpinViewer.Hotspot>
        {
            new("short", new[] { 1.0, 2.0 }),
            new("nan", new[] { double.NaN, 0, 0 }),
        };
        for (var i = 0; i < 40; i++) list.Add(new($"p{i}", new[] { i, 0.0, 0.0 }));
        var cut = Render(p => p.Add(c => c.Hotspots, list));
        Assert.Equal(24, cut.FindAll(".lumeo-spin-pin").Count);
        Assert.DoesNotContain(cut.FindAll(".lumeo-spin-pin"), e => e.QuerySelector("button")!.GetAttribute("aria-label") is "short" or "nan");
    }

    [Fact]
    public void A_Hotspot_With_A_Bad_Normal_Is_Kept_Without_It()
    {
        var cut = Render(p => p.Add(c => c.Hotspots, new[] { new L.SpinViewer.Hotspot("x", new[] { 0.0, 0, 0 }, new[] { 1.0 }) }));
        Assert.Null(cut.Find(".lumeo-spin-pin").GetAttribute("data-n"));
    }

    // ---- interop contract ------------------------------------------------------

    [Fact]
    public void A_Model_Imports_The_Module_By_Versioned_Path_And_Runs_Init()
    {
        var cut = Render();
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "import" && i.Arguments.Any(a => a is string s && s.StartsWith(BarePath)));
        var init = _module.Invocations.First(i => i.Identifier == "init");
        Assert.IsType<ElementReference>(init.Arguments[0]);
        var o = InitOptions();
        Assert.Equal("models/test.glb", o["model"]);
        Assert.Equal(-32.0, o["start"]);
        Assert.Equal(1.0, o["sensitivity"]);
        Assert.Equal(22.0, o["autoplaySpeed"]);
        Assert.Equal(2600, o["resume"]);
        Assert.Equal(true, o["autoplay"]);
        Assert.Equal(true, o["inertia"]);
        Assert.Equal(false, o["reportAngle"]);
        Assert.Equal(false, o["reportEvents"]);
        var strings = Assert.IsType<Dictionary<string, string>>(o["strings"]);
        Assert.Equal("degrees", strings["degrees"]);
        Assert.Equal("Loading model…", strings["loading"]);
    }

    [Fact]
    public void Out_Of_Range_Values_Are_Clamped_Before_They_Reach_The_Renderer()
    {
        Render(p => p
            .Add(c => c.Sensitivity, 1000)
            .Add(c => c.AutoplaySpeed, -50)
            .Add(c => c.Resume, 9_999_999)
            .Add(c => c.Tilt, 400)
            .Add(c => c.Zoom, 0)
            .Add(c => c.Exposure, -2)
            .Add(c => c.KeyboardStep, 0)
            .Add(c => c.Start, double.NaN));
        var o = InitOptions();
        Assert.Equal(10.0, o["sensitivity"]);
        Assert.Equal(0.0, o["autoplaySpeed"]);
        Assert.Equal(60000, o["resume"]);
        Assert.Equal(80.0, o["tilt"]);
        Assert.Equal(0.25, o["zoom"]);
        Assert.Equal(0.0, o["exposure"]);
        Assert.Equal(1.0, o["step"]);
        Assert.Equal(-32.0, o["start"]);
    }

    [Fact]
    public void Lower_Bounds_Are_Clamped_Too()
    {
        Render(p => p.Add(c => c.Sensitivity, 0).Add(c => c.Tilt, -90).Add(c => c.Zoom, 99).Add(c => c.Exposure, 99).Add(c => c.Resume, -5).Add(c => c.AutoplaySpeed, 5000).Add(c => c.KeyboardStep, 1000));
        var o = InitOptions();
        Assert.Equal(0.05, o["sensitivity"]);
        Assert.Equal(-20.0, o["tilt"]);
        Assert.Equal(4.0, o["zoom"]);
        Assert.Equal(4.0, o["exposure"]);
        Assert.Equal(0, o["resume"]);
        Assert.Equal(720.0, o["autoplaySpeed"]);
        Assert.Equal(90.0, o["step"]);
    }

    [Fact]
    public void Callbacks_Switch_On_Reporting_In_The_Options()
    {
        Render(p => p.Add(c => c.OnAngle, EventCallback.Factory.Create<int>(this, _ => { }))
                     .Add(c => c.OnError, EventCallback.Factory.Create<string>(this, _ => { })));
        var o = InitOptions();
        Assert.Equal(true, o["reportAngle"]);
        Assert.Equal(true, o["reportEvents"]);
    }

    [Fact]
    public void Changing_A_Parameter_Pushes_Configure_And_A_Rerender_With_The_Same_Values_Does_Not()
    {
        var cut = Render();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Model, "models/test.glb"));           // same values
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Model, "models/test.glb").Add(c => c.Tilt, 30));
        var cfg = Assert.Single(_module.Invocations, i => i.Identifier == "configure");
        Assert.Equal(30.0, ((IDictionary<string, object?>)cfg.Arguments[1]!)["tilt"]);
    }

    [Fact]
    public void Changing_The_Hotspots_Pushes_Configure_So_The_Pins_Are_Rescanned()
    {
        var cut = Render(p => p.Add(c => c.Hotspots, new[] { new L.SpinViewer.Hotspot("a", new[] { 0.0, 0, 0 }) }));
        cut.Render(p => p.Add(c => c.Model, "models/test.glb")
            .Add(c => c.Hotspots, new[] { new L.SpinViewer.Hotspot("a", new[] { 0.0, 0, 0 }), new L.SpinViewer.Hotspot("b", new[] { 1.0, 0, 0 }) }));
        Assert.Single(_module.Invocations, i => i.Identifier == "configure");
        Assert.Equal(2, cut.FindAll(".lumeo-spin-pin").Count);
    }

    [Fact]
    public void Clearing_The_Model_After_Init_Tells_The_Module_And_Shows_The_Placeholder()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Model, (string?)null));
        var cfg = Assert.Single(_module.Invocations, i => i.Identifier == "configure");
        Assert.Null(((IDictionary<string, object?>)cfg.Arguments[1]!)["model"]);
        Assert.NotEmpty(cut.FindAll(".lumeo-spin-placeholder"));
    }

    [Fact]
    public async Task Setting_A_Model_Later_Starts_The_Renderer()
    {
        var cut = _ctx.Render<L.SpinViewer>();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "init");
        cut.Render(p => p.Add(c => c.Model, "models/late.glb"));
        Assert.Contains(_module.Invocations, i => i.Identifier == "init");
        await Task.CompletedTask;
    }

    // ---- public methods --------------------------------------------------------

    [Fact]
    public async Task Methods_Call_The_Module_With_The_Element_And_Arguments()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.SpinToAsync(135.5));
        await cut.InvokeAsync(() => cut.Instance.PlayAsync());
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
        await cut.InvokeAsync(() => cut.Instance.ResetAsync());
        var spin = Assert.Single(_module.Invocations, i => i.Identifier == "spinTo");
        Assert.IsType<ElementReference>(spin.Arguments[0]);
        Assert.Equal(135.5, spin.Arguments[1]);
        Assert.Single(_module.Invocations, i => i.Identifier == "play");
        Assert.Single(_module.Invocations, i => i.Identifier == "pause");
        Assert.Single(_module.Invocations, i => i.Identifier == "reset");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task SpinTo_Ignores_Non_Finite_Angles(double deg)
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.SpinToAsync(deg));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "spinTo");
    }

    [Fact]
    public async Task Methods_Are_No_Ops_Without_A_Model()
    {
        var cut = _ctx.Render<L.SpinViewer>();
        await cut.InvokeAsync(() => cut.Instance.SpinToAsync(10));
        await cut.InvokeAsync(() => cut.Instance.PlayAsync());
        await cut.InvokeAsync(() => cut.Instance.PauseAsync());
        await cut.InvokeAsync(() => cut.Instance.ResetAsync());
        Assert.Empty(_module.Invocations);
    }

    // ---- callbacks from JS -----------------------------------------------------

    [Fact]
    public async Task NotifyAngle_Raises_OnAngle_Clamped_To_0_359()
    {
        var seen = new List<int>();
        var cut = Render(p => p.Add(c => c.OnAngle, EventCallback.Factory.Create<int>(this, a => seen.Add(a))));
        await cut.InvokeAsync(() => cut.Instance.NotifyAngle(42));
        await cut.InvokeAsync(() => cut.Instance.NotifyAngle(400));
        await cut.InvokeAsync(() => cut.Instance.NotifyAngle(-3));
        Assert.Equal(new[] { 42, 359, 0 }, seen);
    }

    [Fact]
    public async Task NotifyLoaded_And_NotifyError_Raise_Their_Callbacks()
    {
        var loaded = 0; string? error = null;
        var cut = Render(p => p
            .Add(c => c.OnLoad, EventCallback.Factory.Create(this, () => loaded++))
            .Add(c => c.OnError, EventCallback.Factory.Create<string>(this, e => error = e)));
        await cut.InvokeAsync(() => cut.Instance.NotifyLoaded());
        await cut.InvokeAsync(() => cut.Instance.NotifyError("size"));
        Assert.Equal(1, loaded);
        Assert.Equal("size", error);
    }

    // ---- disposal --------------------------------------------------------------

    [Fact]
    public async Task Dispose_Tells_The_Module_To_Release_The_Element()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        await cut.Instance.DisposeAsync();                                  // idempotent
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task Dispose_Without_A_Model_Does_Not_Touch_The_Module()
    {
        var cut = _ctx.Render<L.SpinViewer>();
        await cut.Instance.DisposeAsync();
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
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
    public async Task Callbacks_After_Dispose_Are_Ignored()
    {
        var hits = 0;
        var cut = Render(p => p.Add(c => c.OnAngle, EventCallback.Factory.Create<int>(this, _ => hits++)));
        await cut.Instance.DisposeAsync();
        await cut.InvokeAsync(() => cut.Instance.NotifyAngle(10));
        Assert.Equal(0, hits);
    }
}
