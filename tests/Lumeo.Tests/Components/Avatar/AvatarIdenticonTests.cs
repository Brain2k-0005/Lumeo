using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.Avatar;

public class AvatarIdenticonTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public AvatarIdenticonTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    [Fact]
    public void No_IdenticonValue_Renders_No_Identicon()
    {
        var cut = _ctx.Render<L.Avatar>(p => p.AddChildContent("x"));
        Assert.Empty(cut.FindAll("[data-slot='avatar-identicon']"));
    }

    [Fact]
    public void IdenticonValue_Renders_Decorative_Identicon_Filling_The_Avatar()
    {
        var cut = _ctx.Render<L.Avatar>(p => p.Add(a => a.IdenticonValue, "ada@example.com"));
        var wrap = cut.Find("[data-slot='avatar-identicon']");
        Assert.Equal("true", wrap.GetAttribute("aria-hidden"));
        Assert.Contains("--lumeo-identicon-size: 100%", wrap.QuerySelector("svg")!.GetAttribute("style"));
    }

    [Fact]
    public void Identicon_Follows_The_Fallback_In_The_Dom_So_Css_Can_Hide_It()
    {
        var cut = _ctx.Render<L.Avatar>(p => p
            .Add(a => a.IdenticonValue, "ada")
            .AddChildContent<L.AvatarFallback>(f => f.AddChildContent("AL")));
        var inner = cut.Find("[data-slot='avatar'] > div");
        var slots = inner.Children.Select(c => c.GetAttribute("data-slot")).ToArray();
        Assert.Equal(new[] { "avatar-fallback", "avatar-identicon" }, slots);
    }

    [Fact]
    public void Loaded_Image_Removes_The_Identicon()
    {
        var cut = _ctx.Render<L.Avatar>(p => p
            .Add(a => a.IdenticonValue, "ada")
            .AddChildContent<L.AvatarImage>(i => i.Add(x => x.Src, "/a.png")));
        Assert.NotEmpty(cut.FindAll("[data-slot='avatar-identicon']"));

        cut.Find("img").TriggerEvent("onload", new EventArgs());
        Assert.Empty(cut.FindAll("[data-slot='avatar-identicon']"));
    }

    [Fact]
    public void Failed_Image_Keeps_The_Identicon()
    {
        var cut = _ctx.Render<L.Avatar>(p => p
            .Add(a => a.IdenticonValue, "ada")
            .AddChildContent<L.AvatarImage>(i => i.Add(x => x.Src, "/a.png")));
        cut.Find("img").TriggerEvent("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());
        Assert.NotEmpty(cut.FindAll("[data-slot='avatar-identicon']"));
    }
}
