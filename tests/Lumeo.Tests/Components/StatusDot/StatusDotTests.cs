using Bunit;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.StatusDotTests;

public class StatusDotTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public StatusDotTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.StatusDot> Render(Action<ComponentParameterCollectionBuilder<L.StatusDot>> p) => _ctx.Render<L.StatusDot>(p);

    [Fact]
    public void Defaults_Success_Glow_No_Pulse_No_Role()
    {
        var root = Render(p => p.Add(x => x.Label, "Online")).Find("[data-slot='status-dot']");
        Assert.Equal("success", root.GetAttribute("data-variant"));
        Assert.Equal("md", root.GetAttribute("data-size"));
        Assert.Equal("true", root.GetAttribute("data-glow"));
        Assert.Equal("false", root.GetAttribute("data-pulse"));
        Assert.Null(root.GetAttribute("role"));
        Assert.Null(root.GetAttribute("aria-live"));
        Assert.Contains("lumeo-status-dot--success", root.ClassName);
    }

    [Fact]
    public void Renders_Label_Uppercase_By_Css_And_Dot_Is_Hidden_From_At()
    {
        var cut = Render(p => p.Add(x => x.Label, "Online"));
        var label = cut.Find("[data-slot='status-dot-label']");
        Assert.Equal("Online", label.TextContent);
        Assert.Contains("uppercase", label.ClassName);
        Assert.Equal("true", cut.Find("[data-slot='status-dot-indicator']").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Uppercase_False_Keeps_Label_As_Written()
    {
        var label = Render(p => p.Add(x => x.Label, "saving...").Add(x => x.Uppercase, false)).Find("[data-slot='status-dot-label']");
        Assert.DoesNotContain("uppercase", label.ClassName);
        Assert.Equal("saving...", label.TextContent);
    }

    [Fact]
    public void No_Label_Renders_No_Label_Element()
    {
        Assert.Empty(Render(p => { }).FindAll("[data-slot='status-dot-label']"));
    }

    [Theory]
    [InlineData(L.StatusDot.StatusDotVariant.Success, "success")]
    [InlineData(L.StatusDot.StatusDotVariant.Default, "default")]
    [InlineData(L.StatusDot.StatusDotVariant.Secondary, "secondary")]
    [InlineData(L.StatusDot.StatusDotVariant.Destructive, "destructive")]
    [InlineData(L.StatusDot.StatusDotVariant.Warning, "warning")]
    [InlineData(L.StatusDot.StatusDotVariant.Info, "info")]
    [InlineData(L.StatusDot.StatusDotVariant.Surface, "surface")]
    public void Variant_Maps_To_Class(L.StatusDot.StatusDotVariant v, string name)
    {
        var root = Render(p => p.Add(x => x.Variant, v)).Find("[data-slot='status-dot']");
        Assert.Contains($"lumeo-status-dot--{name}", root.ClassName);
        Assert.Equal(name, root.GetAttribute("data-variant"));
    }

    [Theory]
    [InlineData(Lumeo.Size.Xs, "xs")]
    [InlineData(Lumeo.Size.Sm, "sm")]
    [InlineData(Lumeo.Size.Md, "md")]
    [InlineData(Lumeo.Size.Lg, "lg")]
    [InlineData(Lumeo.Size.Xl, "md")]
    public void Size_Maps_To_Scale(Lumeo.Size size, string expected)
    {
        Assert.Equal(expected, Render(p => p.Add(x => x.Size, size)).Find("[data-slot='status-dot']").GetAttribute("data-size"));
    }

    [Fact]
    public void SizeValue_Sets_Variable_And_Rejects_Unsafe()
    {
        Assert.Equal("--lumeo-status-dot-size: 14px", Render(p => p.Add(x => x.SizeValue, "14px")).Find("[data-slot='status-dot']").GetAttribute("style"));
        Assert.Null(Render(p => p.Add(x => x.SizeValue, "14px; background:red")).Find("[data-slot='status-dot']").GetAttribute("style"));
    }

    [Fact]
    public void Caller_Style_Is_Appended_And_Class_Merged()
    {
        var root = Render(p => p
            .Add(x => x.SizeValue, "14px")
            .Add(x => x.Class, "ms-2")
            .AddUnmatched("style", "--lumeo-status-dot-color: hotpink")).Find("[data-slot='status-dot']");
        Assert.Equal("--lumeo-status-dot-size: 14px; --lumeo-status-dot-color: hotpink", root.GetAttribute("style"));
        Assert.Contains("ms-2", root.ClassName);
    }

    [Fact]
    public void Pulse_And_Glow_Flags_Reflect_Parameters()
    {
        var root = Render(p => p.Add(x => x.Pulse, true).Add(x => x.Glow, false)).Find("[data-slot='status-dot']");
        Assert.Equal("true", root.GetAttribute("data-pulse"));
        Assert.Equal("false", root.GetAttribute("data-glow"));
    }

    [Fact]
    public void Live_Is_A_Polite_Status_Region()
    {
        var root = Render(p => p.Add(x => x.Live, true).Add(x => x.Label, "Saving")).Find("[data-slot='status-dot']");
        Assert.Equal("status", root.GetAttribute("role"));
        Assert.Equal("polite", root.GetAttribute("aria-live"));
    }

    [Fact]
    public void Dot_Without_Label_Uses_AriaLabel_As_Image()
    {
        var root = Render(p => p.Add(x => x.AriaLabel, "Online")).Find("[data-slot='status-dot']");
        Assert.Equal("img", root.GetAttribute("role"));
        Assert.Equal("Online", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void AriaLabel_Is_Ignored_When_A_Label_Is_Shown()
    {
        var root = Render(p => p.Add(x => x.AriaLabel, "Ignored").Add(x => x.Label, "Online")).Find("[data-slot='status-dot']");
        Assert.Null(root.GetAttribute("aria-label"));
        Assert.Null(root.GetAttribute("role"));
    }

    [Fact]
    public void Additional_Attributes_Are_Splatted()
    {
        Assert.Equal("x", Render(p => p.AddUnmatched("data-test", "x")).Find("[data-slot='status-dot']").GetAttribute("data-test"));
    }
}
