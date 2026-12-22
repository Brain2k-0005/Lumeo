using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.OrbitingIconsTests;

public class OrbitingIconsTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public OrbitingIconsTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.OrbitingIcons<string>> Render(Action<ComponentParameterCollectionBuilder<Lumeo.OrbitingIcons<string>>>? configure = null,
        params string[] items)
    {
        return _ctx.Render<Lumeo.OrbitingIcons<string>>(p =>
        {
            p.Add(c => c.Items, items.Length == 0 ? new[] { "a", "b", "c", "d" } : items);
            p.Add(c => c.ItemTemplate, (RenderFragment<string>)(s => b => b.AddMarkupContent(0, $"<i class=\"it\">{s}</i>")));
            configure?.Invoke(p);
        });
    }

    [Fact]
    public void Renders_One_Slot_Per_Item_Evenly_Spaced()
    {
        var cut = Render();
        var slots = cut.FindAll(".lumeo-orbit-slot");
        Assert.Equal(4, slots.Count);
        Assert.Contains("--lumeo-orbit-angle: 0deg", slots[0].GetAttribute("style"));
        Assert.Contains("--lumeo-orbit-angle: 90deg", slots[1].GetAttribute("style"));
        Assert.Contains("--lumeo-orbit-angle: 270deg", slots[3].GetAttribute("style"));
        Assert.Equal(4, cut.FindAll("i.it").Count);
    }

    [Fact]
    public void Items_Are_Capped_At_MaxItems()
    {
        var many = Enumerable.Range(0, 200).Select(i => i.ToString()).ToArray();
        var cut = Render(null, many);
        Assert.Equal(Lumeo.OrbitingIcons<string>.MaxItems, cut.FindAll(".lumeo-orbit-slot").Count);
    }

    [Fact]
    public void No_Items_Renders_An_Empty_Track()
    {
        var cut = _ctx.Render<Lumeo.OrbitingIcons<string>>();
        Assert.Empty(cut.FindAll(".lumeo-orbit-slot"));
        Assert.NotNull(cut.Find(".lumeo-orbit-track"));
    }

    [Fact]
    public void Render_Fragment_Items_Need_No_Template()
    {
        var fragments = new List<RenderFragment>
        {
            b => b.AddMarkupContent(0, "<b class=\"frag\">one</b>"),
            b => b.AddMarkupContent(0, "<b class=\"frag\">two</b>"),
        };
        var cut = _ctx.Render<Lumeo.OrbitingIcons<RenderFragment>>(p => p.Add(c => c.Items, fragments));
        Assert.Equal(2, cut.FindAll("b.frag").Count);
    }

    [Fact]
    public void Radius_ItemSize_And_Duration_Are_Clamped()
    {
        var cut = Render(p => p.Add(c => c.Radius, 5000).Add(c => c.ItemSize, 1).Add(c => c.DurationSeconds, -3));
        var style = cut.Find(".lumeo-orbit").GetAttribute("style")!;
        Assert.Contains("--lumeo-orbit-radius: 1000px", style);
        Assert.Contains("--lumeo-orbit-item-size: 8px", style);
        Assert.Contains("--lumeo-orbit-duration: 0.5s", style);
    }

    [Fact]
    public void Non_Finite_Duration_Falls_Back_To_Default()
    {
        var cut = Render(p => p.Add(c => c.DurationSeconds, double.NaN));
        Assert.Contains("--lumeo-orbit-duration: 20s", cut.Find(".lumeo-orbit").GetAttribute("style"));
    }

    [Fact]
    public void Size_Defaults_To_Ring_Diameter_Plus_One_Item_And_Can_Be_Overridden()
    {
        var def = Render(p => p.Add(c => c.Radius, 100).Add(c => c.ItemSize, 20));
        Assert.Contains("width: 220px; height: 220px", def.Find(".lumeo-orbit").GetAttribute("style"));

        var set = Render(p => p.Add(c => c.Size, 300));
        Assert.Contains("width: 300px; height: 300px", set.Find(".lumeo-orbit").GetAttribute("style"));

        var small = Render(p => p.Add(c => c.Size, 1));
        Assert.Contains("width: 16px", small.Find(".lumeo-orbit").GetAttribute("style"));
    }

    [Fact]
    public void Direction_Paused_And_Hover_Flags_Reach_Data_Attributes()
    {
        var cut = Render(p => p
            .Add(c => c.Direction, Lumeo.OrbitDirection.CounterClockwise)
            .Add(c => c.Paused, true)
            .Add(c => c.PauseOnHover, true));
        var root = cut.Find(".lumeo-orbit");
        Assert.Equal("ccw", root.GetAttribute("data-direction"));
        Assert.Equal("true", root.GetAttribute("data-paused"));
        Assert.Equal("true", root.GetAttribute("data-pause-hover"));

        var plain = Render();
        Assert.Equal("cw", plain.Find(".lumeo-orbit").GetAttribute("data-direction"));
        Assert.Equal("false", plain.Find(".lumeo-orbit").GetAttribute("data-paused"));
    }

    [Fact]
    public void Ring_Can_Be_Hidden()
    {
        Assert.Single(Render().FindAll(".lumeo-orbit-ring"));
        Assert.Empty(Render(p => p.Add(c => c.ShowRing, false)).FindAll(".lumeo-orbit-ring"));
    }

    [Fact]
    public void Centre_Content_Renders_And_Nested_Orbit_Makes_A_Second_Ring()
    {
        var cut = _ctx.Render<Lumeo.OrbitingIcons<string>>(p => p
            .Add(c => c.Items, new[] { "x", "y" })
            .Add(c => c.ChildContent, (RenderFragment)(b =>
            {
                b.OpenComponent<Lumeo.OrbitingIcons<string>>(0);
                b.AddAttribute(1, "Items", new[] { "p", "q", "r" });
                b.AddAttribute(2, "Radius", 40);
                b.CloseComponent();
            })));
        Assert.Equal(2, cut.FindAll(".lumeo-orbit").Count);
        Assert.Equal(2, cut.FindAll(".lumeo-orbit-ring").Count);
        Assert.Equal(5, cut.FindAll(".lumeo-orbit-slot").Count);
    }

    [Fact]
    public void Items_Are_Hidden_From_Assistive_Technology_Unless_Interactive()
    {
        Assert.Equal("true", Render().Find(".lumeo-orbit-track").GetAttribute("aria-hidden"));
        Assert.False(Render(p => p.Add(c => c.Interactive, true)).Find(".lumeo-orbit-track").HasAttribute("aria-hidden"));
    }

    [Fact]
    public void Label_Names_The_Group()
    {
        var cut = Render(p => p.Add(c => c.Label, "Connected apps"));
        var root = cut.Find(".lumeo-orbit");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("Connected apps", root.GetAttribute("aria-label"));
        Assert.False(Render().Find(".lumeo-orbit").HasAttribute("aria-label"));
    }

    [Fact]
    public void Class_And_Style_Are_Merged_Not_Replaced()
    {
        var cut = Render(p => p
            .Add(c => c.Class, "my-orbit")
            .AddUnmatched("style", "--lumeo-orbit-ring: red")
            .AddUnmatched("data-testid", "orbit"));
        var root = cut.Find(".lumeo-orbit");
        Assert.Contains("my-orbit", root.GetAttribute("class"));
        Assert.Equal("orbit", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-orbit-radius", style);
        Assert.Contains("--lumeo-orbit-ring: red", style);
    }
}
