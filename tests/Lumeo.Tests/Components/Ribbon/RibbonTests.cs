using Bunit;
using Xunit;
using Lumeo;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.RibbonTests;

public class RibbonTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public RibbonTests()
    {
        _ctx.AddLumeoServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    [Fact]
    public void Renders_Text_On_The_Band_And_Uppercases_It_Via_Css()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p.Add(x => x.Text, "Sale"));

        var band = cut.Find("[data-slot='ribbon-band']");
        Assert.Equal("Sale", band.TextContent.Trim());
        Assert.Contains("uppercase", band.ClassName);
    }

    [Fact]
    public void Default_Position_Is_TopRight_And_Variant_Is_Default()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p.Add(x => x.Text, "New"));

        Assert.Equal("top-right", cut.Find("[data-slot='ribbon-band']").GetAttribute("data-position"));
        var classes = cut.Find("[data-slot='ribbon']").ClassName!.Split(' ');
        Assert.Contains("lumeo-ribbon", classes);
        Assert.Contains("lumeo-ribbon--default", classes);
    }

    [Theory]
    [InlineData(Lumeo.Ribbon.RibbonPosition.TopRight, "top-right")]
    [InlineData(Lumeo.Ribbon.RibbonPosition.TopLeft, "top-left")]
    [InlineData(Lumeo.Ribbon.RibbonPosition.BottomRight, "bottom-right")]
    [InlineData(Lumeo.Ribbon.RibbonPosition.BottomLeft, "bottom-left")]
    public void Position_Maps_To_Corner(Lumeo.Ribbon.RibbonPosition position, string expected)
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p
            .Add(x => x.Text, "New")
            .Add(x => x.Position, position));

        Assert.Equal(expected, cut.Find("[data-slot='ribbon-band']").GetAttribute("data-position"));
    }

    [Theory]
    [InlineData(Lumeo.Ribbon.RibbonVariant.Default, "lumeo-ribbon--default")]
    [InlineData(Lumeo.Ribbon.RibbonVariant.Secondary, "lumeo-ribbon--secondary")]
    [InlineData(Lumeo.Ribbon.RibbonVariant.Destructive, "lumeo-ribbon--destructive")]
    [InlineData(Lumeo.Ribbon.RibbonVariant.Success, "lumeo-ribbon--success")]
    [InlineData(Lumeo.Ribbon.RibbonVariant.Warning, "lumeo-ribbon--warning")]
    [InlineData(Lumeo.Ribbon.RibbonVariant.Surface, "lumeo-ribbon--surface")]
    public void Variant_Maps_To_Variant_Class_On_The_Wrapper(Lumeo.Ribbon.RibbonVariant variant, string expected)
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p
            .Add(x => x.Text, "New")
            .Add(x => x.Variant, variant));

        Assert.Contains(expected, cut.Find("[data-slot='ribbon']").ClassName!.Split(' '));
    }

    [Fact]
    public void Inline_Colour_Override_Reaches_The_Wrapper_Alongside_The_Variant_Class()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p
            .Add(x => x.Text, "New")
            .Add(x => x.Variant, Lumeo.Ribbon.RibbonVariant.Success)
            .AddUnmatched("style", "--lumeo-ribbon-bg: hotpink"));

        var wrapper = cut.Find("[data-slot='ribbon']");
        Assert.Contains("lumeo-ribbon--success", wrapper.ClassName!.Split(' '));
        Assert.Equal("--lumeo-ribbon-bg: hotpink", wrapper.GetAttribute("style"));
    }

    [Fact]
    public void Wrapper_Clips_And_Class_Is_Merged_Last()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p
            .Add(x => x.Text, "New")
            .Add(x => x.Class, "rounded-xl overflow-visible p-4"));

        var wrapper = cut.Find("[data-slot='ribbon']");
        var classes = wrapper.ClassName!.Split(' ');
        Assert.Contains("relative", classes);
        Assert.Contains("rounded-xl", classes);
        Assert.Contains("p-4", classes);
        // Class comes last, so a caller's overflow-visible wins over the base overflow-hidden.
        Assert.DoesNotContain("overflow-hidden", classes);
        Assert.Contains("overflow-visible", classes);
    }

    [Fact]
    public void Wrapper_Keeps_Overflow_Hidden_By_Default()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p.Add(x => x.Text, "New"));

        Assert.Contains("overflow-hidden", cut.Find("[data-slot='ribbon']").ClassName);
    }

    [Fact]
    public void Renders_Child_Content_Before_The_Band()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p
            .Add(x => x.Text, "New")
            .AddChildContent("<p id=\"inner\">Hello</p>"));

        var wrapper = cut.Find("[data-slot='ribbon']");
        Assert.Equal("Hello", cut.Find("#inner").TextContent);
        Assert.Equal("ribbon-band", wrapper.LastElementChild!.GetAttribute("data-slot"));
    }

    [Fact]
    public void Band_Is_Not_Interactive_Or_Hidden_From_Assistive_Tech()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p.Add(x => x.Text, "New"));

        var band = cut.Find("[data-slot='ribbon-band']");
        Assert.Contains("pointer-events-none", band.ClassName);
        Assert.Null(band.GetAttribute("aria-hidden"));
        Assert.Null(band.GetAttribute("tabindex"));
    }

    [Fact]
    public void AdditionalAttributes_Land_On_The_Wrapper()
    {
        var cut = _ctx.Render<Lumeo.Ribbon>(p => p
            .Add(x => x.Text, "New")
            .AddUnmatched("data-testid", "promo")
            .AddUnmatched("style", "margin: 4px"));

        var wrapper = cut.Find("[data-slot='ribbon']");
        Assert.Equal("promo", wrapper.GetAttribute("data-testid"));
        Assert.Equal("margin: 4px", wrapper.GetAttribute("style"));
    }
}
