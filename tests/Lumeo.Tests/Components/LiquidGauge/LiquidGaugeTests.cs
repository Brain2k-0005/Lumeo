using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.LiquidGauge;

public class LiquidGaugeTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motion;

    public LiquidGaugeTests()
    {
        _ctx.AddLumeoServices();
        _motion = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motion.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.LiquidGauge> Render(Action<ComponentParameterCollectionBuilder<L.LiquidGauge>>? configure = null)
        => _ctx.Render<L.LiquidGauge>(p => configure?.Invoke(p));

    private static AngleSharp.Dom.IElement Root(IRenderedComponent<L.LiquidGauge> cut) => cut.Find("[data-slot='liquid-gauge']");

    private IEnumerable<string> Calls(string identifier) => _motion.Invocations
        .Where(i => i.Identifier == identifier).Select(i => (string)i.Arguments[0]!);

    [Fact]
    public void Defaults_To_Slider_Role_With_Aria_Values()
    {
        var cut = Render();
        var root = Root(cut);
        Assert.Equal("slider", root.GetAttribute("role"));
        Assert.Equal("0", root.GetAttribute("aria-valuemin"));
        Assert.Equal("100", root.GetAttribute("aria-valuemax"));
        Assert.Equal("0", root.GetAttribute("aria-valuenow"));
        Assert.Equal("Storage", root.GetAttribute("aria-label"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        Assert.Equal("vertical", root.GetAttribute("aria-orientation"));
    }

    [Fact]
    public void ReadOnly_Renders_Meter_Role_Without_Tabstop()
    {
        var cut = Render(p => p.Add(g => g.ReadOnly, true));
        var root = Root(cut);
        Assert.Equal("meter", root.GetAttribute("role"));
        Assert.Null(root.GetAttribute("tabindex"));
        Assert.Null(root.GetAttribute("aria-orientation"));
        Assert.Equal("true", root.GetAttribute("data-readonly"));
    }

    [Fact]
    public void Subline_Shows_Used_Of_Total_And_Unit()
    {
        var cut = Render(p => p
            .Add(g => g.Value, 50)
            .Add(g => g.Total, 200)
            .Add(g => g.Unit, "TB")
            .Add(g => g.Culture, CultureInfo.InvariantCulture));
        Assert.Contains("100 of 200 TB", cut.Markup);
        Assert.Contains("100 of 200 TB", Root(cut).GetAttribute("aria-valuetext"));
    }

    [Fact]
    public void Numbers_Follow_The_Culture()
    {
        var cut = Render(p => p
            .Add(g => g.Value, 58.5)
            .Add(g => g.Total, 1250.5)
            .Add(g => g.Culture, new CultureInfo("de-DE")));
        // de-DE: decimal comma, dot grouping
        Assert.Contains("731,5 of 1.250,5 GB", cut.Markup);
    }

    [Fact]
    public void SublineFormat_Is_Overridable()
    {
        var cut = Render(p => p
            .Add(g => g.Value, 50)
            .Add(g => g.Total, 10)
            .Add(g => g.Culture, CultureInfo.InvariantCulture)
            .Add(g => g.SublineFormat, "{0} / {1} {2}"));
        Assert.Contains("5 / 10 GB", cut.Markup);
    }

    [Fact]
    public void Label_Defaults_And_Overrides()
    {
        Assert.Contains("Storage", Render().Markup);
        var cut = Render(p => p.Add(g => g.Label, "Quota"));
        Assert.Equal("Quota", Root(cut).GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData(89, "normal", "text-primary")]
    [InlineData(90, "warn", "text-destructive")]
    [InlineData(100, "warn", "text-destructive")]
    public void Warn_State_Starts_At_WarnAt(double value, string state, string colorClass)
    {
        var cut = Render(p => p.Add(g => g.Value, value));
        var root = Root(cut);
        Assert.Equal(state, root.GetAttribute("data-state"));
        Assert.Contains(colorClass, root.GetAttribute("class"));
    }

    [Fact]
    public void WarnAt_Is_Configurable()
    {
        var cut = Render(p => p.Add(g => g.Value, 60).Add(g => g.WarnAt, 50));
        Assert.Equal("warn", Root(cut).GetAttribute("data-state"));
    }

    [Fact]
    public void Value_Is_Clamped_For_Display()
    {
        Assert.Equal("100", Root(Render(p => p.Add(g => g.Value, 250))).GetAttribute("aria-valuenow"));
        Assert.Equal("0", Root(Render(p => p.Add(g => g.Value, -4))).GetAttribute("aria-valuenow"));
        Assert.Equal("0", Root(Render(p => p.Add(g => g.Value, double.NaN))).GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Shape_Circle_And_Rounded()
    {
        var circle = Root(Render());
        Assert.Equal("circle", circle.GetAttribute("data-shape"));
        Assert.Contains("rounded-full", circle.GetAttribute("class"));
        var rounded = Root(Render(p => p.Add(g => g.Shape, L.LiquidGauge.LiquidGaugeShape.Rounded)));
        Assert.Equal("rounded", rounded.GetAttribute("data-shape"));
        Assert.Contains("rounded-3xl", rounded.GetAttribute("class"));
    }

    [Theory]
    [InlineData(L.Size.Xxs, 72)]
    [InlineData(L.Size.Xs, 96)]
    [InlineData(L.Size.Sm, 128)]
    [InlineData(L.Size.Md, 176)]
    [InlineData(L.Size.Lg, 224)]
    [InlineData(L.Size.Xl, 288)]
    [InlineData(L.Size.Xxl, 352)]
    public void Size_Scales_The_Width(L.Size size, int px)
    {
        var cut = Render(p => p.Add(g => g.Size, size));
        Assert.Contains($"width:{px}px", Root(cut).GetAttribute("style"));
    }

    [Fact]
    public void Smallest_Sizes_Drop_Caption_And_Subline()
    {
        Assert.DoesNotContain("of 128 GB", Render(p => p.Add(g => g.Size, L.Size.Xs)).Find("[data-slot='liquid-gauge-text']").TextContent);
        Assert.Contains("of 128 GB", Render(p => p.Add(g => g.Size, L.Size.Sm)).Find("[data-slot='liquid-gauge-text']").TextContent);
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Reach_The_Root()
    {
        var cut = Render(p => p
            .Add(g => g.Class, "my-gauge")
            .Add(g => g.AdditionalAttributes, new Dictionary<string, object> { ["data-testid"] = "g1" }));
        var root = Root(cut);
        Assert.Contains("my-gauge", root.GetAttribute("class"));
        Assert.Equal("g1", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Light_Text_Layer_Is_Present_For_The_Liquid_Clip()
    {
        var cut = Render();
        Assert.NotNull(cut.Find("[data-slot='liquid-gauge-fg']"));
        Assert.NotNull(cut.Find("canvas[data-slot='liquid-gauge-canvas']"));
    }

    // ---- keyboard ----

    [Theory]
    [InlineData("ArrowUp", 73)]
    [InlineData("ArrowRight", 73)]
    [InlineData("ArrowDown", 71)]
    [InlineData("ArrowLeft", 71)]
    [InlineData("PageUp", 82)]
    [InlineData("PageDown", 62)]
    [InlineData("Home", 0)]
    [InlineData("End", 100)]
    public async Task Keys_Change_The_Value_And_Raise_ValueChanged(string key, double expected)
    {
        double? raised = null;
        var cut = Render(p => p.Add(g => g.Value, 72).Add(g => g.ValueChanged, (double v) => { raised = v; }));
        await Root(cut).KeyDownAsync(new KeyboardEventArgs { Key = key });
        Assert.Equal(expected, raised);
        Assert.Equal(expected.ToString(CultureInfo.InvariantCulture), Root(cut).GetAttribute("aria-valuenow"));
    }

    [Fact]
    public async Task Keys_Clamp_At_The_Ends_And_Do_Not_Re_Raise()
    {
        var calls = 0;
        var cut = Render(p => p
            .Add(g => g.Value, 100)
            .Add(g => g.ValueChanged, (double _) => { calls++; }));
        await Root(cut).KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
        await Root(cut).KeyDownAsync(new KeyboardEventArgs { Key = "End" });
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Unrelated_Keys_Are_Ignored()
    {
        var calls = 0;
        var cut = Render(p => p.Add(g => g.ValueChanged, (double _) => { calls++; }));
        await Root(cut).KeyDownAsync(new KeyboardEventArgs { Key = "a" });
        await Root(cut).KeyDownAsync(new KeyboardEventArgs { Key = "Tab" });
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task ReadOnly_Ignores_The_Keyboard()
    {
        var calls = 0;
        var cut = Render(p => p
            .Add(g => g.ReadOnly, true)
            .Add(g => g.ValueChanged, (double _) => { calls++; }));
        await Root(cut).KeyDownAsync(new KeyboardEventArgs { Key = "ArrowUp" });
        Assert.Equal(0, calls);
        Assert.Equal("0", Root(cut).GetAttribute("aria-valuenow"));
    }

    // ---- JS pointer callback ----

    [Fact]
    public async Task OnGaugePointer_Updates_Value_And_Raises_ValueChanged()
    {
        double? raised = null;
        var cut = Render(p => p.Add(g => g.ValueChanged, (double v) => { raised = v; }));
        await cut.InvokeAsync(() => cut.Instance.OnGaugePointer(31.4));
        Assert.Equal(31, raised);
        Assert.Equal("31", Root(cut).GetAttribute("aria-valuenow"));
    }

    [Fact]
    public async Task OnGaugePointer_Clamps_And_Ignores_ReadOnly()
    {
        var raised = new List<double>();
        var cut = Render(p => p.Add(g => g.ValueChanged, (double v) => { raised.Add(v); }));
        await cut.InvokeAsync(() => cut.Instance.OnGaugePointer(180));
        Assert.Equal(new[] { 100d }, raised);

        var ro = Render(p => p.Add(g => g.ReadOnly, true).Add(g => g.ValueChanged, (double v) => { raised.Add(v); }));
        await ro.InvokeAsync(() => ro.Instance.OnGaugePointer(5));
        Assert.Single(raised);
    }

    // ---- interop lifecycle ----

    [Fact]
    public void Starts_The_Simulation_Once_With_The_Element_Id()
    {
        var cut = Render();
        var id = Root(cut).GetAttribute("id")!;
        Assert.Equal(new[] { id }, Calls("motion.liquidGauge"));
    }

    [Fact]
    public void Value_Change_Pushes_An_Update_Not_A_Restart()
    {
        var cut = Render(p => p.Add(g => g.Value, 40));
        cut.Render(p => p.Add(g => g.Value, 80));
        Assert.Single(Calls("motion.liquidGauge"));
        Assert.Single(Calls("motion.liquidGaugeUpdate"));
    }

    [Fact]
    public void Unchanged_Value_Does_Not_Push_An_Update()
    {
        var cut = Render(p => p.Add(g => g.Value, 40));
        cut.Render(p => p.Add(g => g.Value, 40).Add(g => g.Label, "Other"));
        Assert.Empty(Calls("motion.liquidGaugeUpdate"));
    }

    [Fact]
    public void Splatted_Id_Is_The_Interop_Target()
    {
        var cut = Render(p => p.Add(g => g.AdditionalAttributes, new Dictionary<string, object> { ["id"] = "my-gauge" }));
        Assert.Equal("my-gauge", Root(cut).GetAttribute("id"));
        Assert.Equal(new[] { "my-gauge" }, Calls("motion.liquidGauge"));
    }

    [Fact]
    public void Registers_Prevent_Default_Keys_Only_When_Interactive()
    {
        Render();
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "registerPreventDefaultKeys");
        var before = _ctx.JSInterop.Invocations.Count(i => i.Identifier == "registerPreventDefaultKeys");
        Render(p => p.Add(g => g.ReadOnly, true));
        Assert.Equal(before, _ctx.JSInterop.Invocations.Count(i => i.Identifier == "registerPreventDefaultKeys"));
    }

    [Fact]
    public async Task Dispose_Stops_The_Simulation()
    {
        var cut = Render();
        var id = Root(cut).GetAttribute("id")!;
        await cut.Instance.DisposeAsync();
        Assert.Equal(new[] { id }, Calls("motion.disposeLiquidGauge"));
    }

    [Fact]
    public async Task Dispose_Before_Interop_Never_Throws()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
    }
}
