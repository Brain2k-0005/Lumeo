using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.SpoilerText;

public class SpoilerTextTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motion;

    public SpoilerTextTests()
    {
        _ctx.AddLumeoServices();
        _motion = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motion.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.SpoilerText> Render(Action<ComponentParameterCollectionBuilder<Lumeo.SpoilerText>>? configure = null)
        => _ctx.Render<Lumeo.SpoilerText>(p =>
        {
            p.AddChildContent("secret");
            configure?.Invoke(p);
        });

    private List<JSRuntimeInvocation> Calls(string id) => _motion.Invocations.Where(i => i.Identifier == id).ToList();

    [Fact]
    public void Renders_Inline_Span_With_Text_And_Canvas()
    {
        var cut = Render();
        var root = cut.Find("span.lumeo-spoiler");
        Assert.Equal("SPAN", root.TagName);
        Assert.Contains("secret", cut.Find(".lumeo-spoiler-text").TextContent);
        Assert.Equal("true", cut.Find("canvas").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Hidden_State_Exposes_Button_Semantics()
    {
        var root = Render().Find(".lumeo-spoiler");
        Assert.Equal("button", root.GetAttribute("role"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        Assert.Equal("false", root.GetAttribute("aria-expanded"));
        Assert.Equal("false", root.GetAttribute("data-revealed"));
        Assert.Equal("Spoiler, activate to reveal", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void Custom_Label_Is_Used()
    {
        var root = Render(p => p.Add(s => s.Label, "Hidden answer")).Find(".lumeo-spoiler");
        Assert.Equal("Hidden answer", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void Initially_Revealed_Has_No_Label_And_Is_Expanded()
    {
        var root = Render(p => p.Add(s => s.Revealed, true)).Find(".lumeo-spoiler");
        Assert.Equal("true", root.GetAttribute("aria-expanded"));
        Assert.Equal("true", root.GetAttribute("data-revealed"));
        Assert.Null(root.GetAttribute("aria-label"));
    }

    [Fact]
    public void Class_And_Additional_Attributes_Reach_Root()
    {
        var root = Render(p => p
            .Add(s => s.Class, "font-bold")
            .AddUnmatched("data-testid", "sp")).Find(".lumeo-spoiler");
        Assert.Contains("font-bold", root.GetAttribute("class"));
        Assert.Equal("sp", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Click_Reveals_And_Raises_Callbacks_Once()
    {
        bool? changed = null; var revealCount = 0; var changedCount = 0;
        var cut = Render(p => p
            .Add(s => s.RevealedChanged, EventCallback.Factory.Create<bool>(this, v => { changed = v; changedCount++; }))
            .Add(s => s.OnReveal, EventCallback.Factory.Create(this, () => revealCount++)));

        cut.Find(".lumeo-spoiler").Click();
        cut.Find(".lumeo-spoiler").Click(); // already revealed: no second event

        Assert.True(changed);
        Assert.Equal(1, changedCount);
        Assert.Equal(1, revealCount);
        var root = cut.Find(".lumeo-spoiler");
        Assert.Equal("true", root.GetAttribute("aria-expanded"));
        Assert.Null(root.GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData(" ")]
    public void Enter_And_Space_Reveal(string key)
    {
        var cut = Render();
        cut.Find(".lumeo-spoiler").KeyDown(new KeyboardEventArgs { Key = key });
        Assert.Equal("true", cut.Find(".lumeo-spoiler").GetAttribute("data-revealed"));
    }

    [Fact]
    public void Other_Keys_Do_Not_Reveal()
    {
        var cut = Render();
        cut.Find(".lumeo-spoiler").KeyDown(new KeyboardEventArgs { Key = "a" });
        cut.Find(".lumeo-spoiler").KeyDown(new KeyboardEventArgs { Key = "Tab" });
        Assert.Equal("false", cut.Find(".lumeo-spoiler").GetAttribute("data-revealed"));
    }

    [Fact]
    public void Click_Passes_Pointer_Origin_To_Js()
    {
        var cut = Render();
        cut.Find(".lumeo-spoiler").Click(new MouseEventArgs { ClientX = 120, ClientY = 44 });

        var calls = Calls("motion.spoiler");
        Assert.Equal(2, calls.Count);                 // initial cover, then the reveal
        Assert.Equal(false, calls[0].Arguments[1]);
        Assert.Equal(true, calls[1].Arguments[1]);
        Assert.Equal(120d, calls[1].Arguments[2]);
        Assert.Equal(44d, calls[1].Arguments[3]);
    }

    [Fact]
    public void Keyboard_Reveal_Has_No_Pointer_Origin()
    {
        var cut = Render();
        cut.Find(".lumeo-spoiler").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        var last = Calls("motion.spoiler").Last();
        Assert.Equal(true, last.Arguments[1]);
        Assert.Null(last.Arguments[2]);
        Assert.Null(last.Arguments[3]);
    }

    [Fact]
    public void Controlled_Parameter_Flip_Reveals_And_Rehides()
    {
        var cut = Render();
        cut.Render(p => p.AddChildContent("secret").Add(s => s.Revealed, true));
        Assert.Equal("true", cut.Find(".lumeo-spoiler").GetAttribute("data-revealed"));
        Assert.Equal(true, Calls("motion.spoiler").Last().Arguments[1]);
        Assert.Null(Calls("motion.spoiler").Last().Arguments[2]); // no pointer: scatter from the middle

        cut.Render(p => p.AddChildContent("secret").Add(s => s.Revealed, false));
        Assert.Equal("false", cut.Find(".lumeo-spoiler").GetAttribute("data-revealed"));
        Assert.Equal(false, Calls("motion.spoiler").Last().Arguments[1]);
    }

    [Fact]
    public void Two_Way_Binding_Parent_Follows_Click()
    {
        var revealed = false;
        var cut = Render(p => p
            .Add(s => s.Revealed, revealed)
            .Add(s => s.RevealedChanged, EventCallback.Factory.Create<bool>(this, v => revealed = v)));
        cut.Find(".lumeo-spoiler").Click();
        Assert.True(revealed);

        cut.Render(p => p.AddChildContent("secret").Add(s => s.Revealed, revealed));
        Assert.Equal("true", cut.Find(".lumeo-spoiler").GetAttribute("data-revealed"));
    }

    [Fact]
    public void Unrelated_Rerender_Does_Not_Resync_Js()
    {
        var cut = Render();
        cut.Render(p => p.AddChildContent("secret").Add(s => s.Class, "x"));
        Assert.Single(Calls("motion.spoiler"));
    }

    [Fact]
    public async Task Dispose_Releases_Js_State()
    {
        var cut = Render();
        var id = cut.Find(".lumeo-spoiler").Id;
        await cut.Instance.DisposeAsync();
        var dispose = Assert.Single(Calls("motion.disposeSpoiler"));
        Assert.Equal(id, dispose.Arguments[0]);
    }
}
