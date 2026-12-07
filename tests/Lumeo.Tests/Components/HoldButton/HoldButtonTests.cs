using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Lumeo.Tests.Components.HoldButton;

public class HoldButtonTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motionModule;

    public HoldButtonTests()
    {
        _ctx.AddLumeoServices();
        _motionModule = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motionModule.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.HoldButton> Render(Action<ComponentParameterCollectionBuilder<Lumeo.HoldButton>>? configure = null) =>
        _ctx.Render<Lumeo.HoldButton>(p =>
        {
            p.AddChildContent("Hold to delete");
            configure?.Invoke(p);
        });

    // ── Markup ────────────────────────────────────────────────────────────────

    [Fact]
    public void Renders_Plain_Button_That_Does_Not_Submit()
    {
        var cut = Render();
        var button = cut.Find("button");

        Assert.Equal("button", button.GetAttribute("type"));
        Assert.Contains("lumeo-hold-button", button.GetAttribute("class"));
    }

    [Fact]
    public void Renders_Idle_Holding_And_Complete_Slots()
    {
        var cut = Render();

        Assert.Contains("Hold to delete", cut.Find("[data-hold-slot=idle]").TextContent);
        Assert.Equal("Keep holding", cut.Find("[data-hold-slot=holding]").TextContent.Trim());
        // Default complete slot: the idle label plus a check mark.
        var complete = cut.Find("[data-hold-slot=complete]");
        Assert.Contains("Hold to delete", complete.TextContent);
        Assert.NotNull(complete.QuerySelector("svg.lumeo-hold-check"));
    }

    [Fact]
    public void Default_Complete_Content_Announces_Done_While_Custom_Content_Is_Announced_As_Written()
    {
        Assert.Equal("Done", Render().Find("[data-hold-slot=complete]").GetAttribute("data-hold-announce"));

        var custom = Render(p => p.Add(b => b.CompleteContent, (RenderFragment)(b => b.AddContent(0, "Deleted"))));
        Assert.Null(custom.Find("[data-hold-slot=complete]").GetAttribute("data-hold-announce"));
    }

    [Fact]
    public void Custom_Holding_And_Complete_Content_Replace_The_Defaults()
    {
        var cut = Render(p => p
            .Add(b => b.HoldingContent, (RenderFragment)(b => b.AddContent(0, "Still going")))
            .Add(b => b.CompleteContent, (RenderFragment)(b => b.AddContent(0, "Deleted"))));

        Assert.Equal("Still going", cut.Find("[data-hold-slot=holding]").TextContent.Trim());
        var complete = cut.Find("[data-hold-slot=complete]");
        Assert.Equal("Deleted", complete.TextContent.Trim());
        Assert.Null(complete.QuerySelector("svg"));
    }

    [Fact]
    public void Fill_Is_Decorative()
    {
        var cut = Render();
        Assert.Equal("true", cut.Find(".lumeo-hold-fill").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void HoldDuration_Is_Exposed_As_A_Css_Variable()
    {
        var cut = Render(p => p.Add(b => b.HoldDuration, 2500));
        Assert.Contains("--lumeo-hold-duration: 2500ms", cut.Find("button").GetAttribute("style"));
    }

    [Fact]
    public void Default_HoldDuration_Is_1200ms()
    {
        var cut = Render();
        Assert.Contains("--lumeo-hold-duration: 1200ms", cut.Find("button").GetAttribute("style"));
    }

    [Fact]
    public void Destructive_Variant_Uses_Destructive_Tokens()
    {
        var cut = Render(p => p.Add(b => b.Variant, Lumeo.Button.ButtonVariant.Destructive));
        Assert.Contains("bg-destructive", cut.Find("button").GetAttribute("class"));
    }

    [Fact]
    public void Default_Variant_Uses_Primary_Tokens()
    {
        var cut = Render();
        Assert.Contains("bg-primary", cut.Find("button").GetAttribute("class"));
    }

    [Theory]
    [InlineData(Lumeo.Button.ButtonSize.Xs, "h-6")]
    [InlineData(Lumeo.Button.ButtonSize.Sm, "h-7")]
    [InlineData(Lumeo.Button.ButtonSize.Default, "h-8")]
    [InlineData(Lumeo.Button.ButtonSize.Lg, "h-9")]
    public void Size_Maps_To_Button_Geometry(Lumeo.Button.ButtonSize size, string expected)
    {
        var cut = Render(p => p.Add(b => b.Size, size));
        Assert.Contains(expected, cut.Find("button").GetAttribute("class")!.Split(' '));
    }

    [Fact]
    public void Class_Is_Merged_Last_And_Wins_Conflicts()
    {
        var cut = Render(p => p.Add(b => b.Class, "h-12 my-extra"));
        var classes = cut.Find("button").GetAttribute("class")!.Split(' ');

        Assert.Contains("my-extra", classes);
        Assert.Contains("h-12", classes);
        Assert.DoesNotContain("h-8", classes);
    }

    [Fact]
    public void AdditionalAttributes_Land_On_The_Button()
    {
        var cut = Render(p => p.AddUnmatched("data-testid", "hb").AddUnmatched("aria-describedby", "why"));
        var button = cut.Find("button");

        Assert.Equal("hb", button.GetAttribute("data-testid"));
        Assert.Equal("why", button.GetAttribute("aria-describedby"));
    }

    [Fact]
    public void Disabled_Sets_The_Attribute()
    {
        Assert.True(Render().Find("button").GetAttribute("disabled") is null);
        Assert.NotNull(Render(p => p.Add(b => b.Disabled, true)).Find("button").GetAttribute("disabled"));
    }

    // ── Gesture wiring (the gesture itself runs in motion.js) ─────────────────

    [Fact]
    public void Registers_The_Button_Element_With_Duration_And_Reset_Options()
    {
        var cut = Render(p => p
            .Add(b => b.HoldDuration, 900)
            .Add(b => b.ResetAfter, 0));

        var invoke = _motionModule.VerifyInvoke("motion.holdButton");
        var options = (Dictionary<string, object?>)invoke.Arguments[2]!;

        Assert.IsType<ElementReference>(invoke.Arguments[0]);
        Assert.Equal(900, (int)options["holdMs"]!);
        Assert.Equal(0, (int)options["resetAfterMs"]!);
    }

    [Fact]
    public void Default_Options_Are_1200_And_1800()
    {
        Render();

        var options = (Dictionary<string, object?>)_motionModule.VerifyInvoke("motion.holdButton").Arguments[2]!;
        Assert.Equal(1200, (int)options["holdMs"]!);
        Assert.Equal(1800, (int)options["resetAfterMs"]!);
    }

    [Fact]
    public void Changing_Duration_Pushes_New_Options_To_The_Same_Registration()
    {
        var cut = Render(p => p.Add(b => b.HoldDuration, 1000));

        cut.Render(p => p.Add(b => b.HoldDuration, 3000));

        var calls = _motionModule.Invocations["motion.holdButton"].ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal(3000, (int)((Dictionary<string, object?>)calls[1].Arguments[2]!)["holdMs"]!);
    }

    [Fact]
    public void Unrelated_Rerender_Does_Not_Reregister()
    {
        var cut = Render();

        cut.Render(p => p.Add(b => b.Class, "other"));

        Assert.Single(_motionModule.Invocations["motion.holdButton"]);
    }

    [Fact]
    public async Task Hold_Complete_From_Js_Raises_The_Callback_Once_Per_Notification()
    {
        var count = 0;
        var cut = Render(p => p.Add(b => b.OnHoldComplete, EventCallback.Factory.Create(this, () => count++)));

        await cut.InvokeAsync(() => cut.Instance.NotifyHoldComplete());

        Assert.Equal(1, count);
    }

    [Fact]
    public void A_Plain_Click_Has_No_Blazor_Handler()
    {
        // Only the JS-driven completed hold reaches .NET (NotifyHoldComplete); the button
        // registers no click/pointer handler of its own, so a short click or an early
        // release can never raise OnHoldComplete.
        var cut = Render(p => p.Add(b => b.OnHoldComplete, EventCallback.Factory.Create(this, () => { })));

        Assert.DoesNotContain("blazor:onclick", cut.Markup);
        Assert.DoesNotContain("blazor:onpointer", cut.Markup);
        Assert.DoesNotContain("blazor:onkey", cut.Markup);
    }

    [Fact]
    public async Task Async_Handler_Exception_Surfaces_To_The_Caller()
    {
        var cut = Render(p => p.Add(b => b.OnHoldComplete,
            EventCallback.Factory.Create(this, (Func<Task>)(() => throw new InvalidOperationException("rejected")))));

        await Assert.ThrowsAsync<InvalidOperationException>(() => cut.InvokeAsync(() => cut.Instance.NotifyHoldComplete()));
    }

    [Fact]
    public async Task ResetAsync_Asks_Js_To_Return_To_Idle()
    {
        var cut = Render(p => p.Add(b => b.ResetAfter, 0));

        await cut.InvokeAsync(() => cut.Instance.ResetAsync());

        _motionModule.VerifyInvoke("motion.resetHoldButton");
    }

    // ── Disposal ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Dispose_Detaches_The_Gesture()
    {
        var cut = Render();

        await cut.Instance.DisposeAsync();

        _motionModule.VerifyInvoke("motion.disposeHoldButton");
    }

    [Fact]
    public async Task Dispose_Twice_Detaches_Once()
    {
        var cut = Render();

        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();

        Assert.Single(_motionModule.Invocations["motion.disposeHoldButton"]);
    }

    [Fact]
    public async Task Notification_After_Dispose_Is_Ignored()
    {
        var count = 0;
        var cut = Render(p => p.Add(b => b.OnHoldComplete, EventCallback.Factory.Create(this, () => count++)));
        var instance = cut.Instance;

        await instance.DisposeAsync();
        await instance.NotifyHoldComplete();

        Assert.Equal(0, count);
    }
}
