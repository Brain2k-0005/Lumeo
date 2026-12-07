using System.Linq;
using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.SlideToConfirm;

public class SlideToConfirmTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motionModule;

    public SlideToConfirmTests()
    {
        _ctx.AddLumeoServices();
        _motionModule = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motionModule.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.SlideToConfirm> RenderIt(Action<ComponentParameterCollectionBuilder<Lumeo.SlideToConfirm>>? configure = null)
        => _ctx.Render<Lumeo.SlideToConfirm>(p => configure?.Invoke(p));

    private static AngleSharp.Dom.IElement Thumb(IRenderedComponent<Lumeo.SlideToConfirm> cut) => cut.Find("[data-part=thumb]");
    private static string State(IRenderedComponent<Lumeo.SlideToConfirm> cut) => cut.Find("[data-slot=slide-to-confirm]").GetAttribute("data-state")!;
    private static string LabelText(IRenderedComponent<Lumeo.SlideToConfirm> cut) => cut.Find("[data-part=label]").TextContent.Trim();

    // --- rendering ---------------------------------------------------------

    [Fact]
    public void Renders_Defaults()
    {
        var cut = RenderIt();

        Assert.Equal("idle", State(cut));
        Assert.Equal("Slide to confirm", LabelText(cut));
        Assert.Equal("button", Thumb(cut).TagName.ToLowerInvariant());
        Assert.Equal("Slide to confirm", Thumb(cut).GetAttribute("aria-label"));
        Assert.Contains("touch-pan-y", Thumb(cut).GetAttribute("class"));
        Assert.Null(cut.Find("[data-slot=slide-to-confirm]").GetAttribute("data-disabled"));
    }

    [Fact]
    public void Custom_Label_Is_Used_For_Text_And_AccessibleName()
    {
        var cut = RenderIt(p => p.Add(c => c.Label, "Slide to pay $48.00"));

        Assert.Equal("Slide to pay $48.00", LabelText(cut));
        Assert.Equal("Slide to pay $48.00", Thumb(cut).GetAttribute("aria-label"));
    }

    [Theory]
    [InlineData(Lumeo.Size.Xxs, "h-8", "size-6")]
    [InlineData(Lumeo.Size.Xs, "h-9", "size-7")]
    [InlineData(Lumeo.Size.Sm, "h-10", "size-8")]
    [InlineData(Lumeo.Size.Md, "h-12", "size-10")]
    [InlineData(Lumeo.Size.Lg, "h-14", "size-12")]
    [InlineData(Lumeo.Size.Xl, "h-16", "size-14")]
    [InlineData(Lumeo.Size.Xxl, "h-20", "size-18")]
    public void Size_Drives_Track_And_Thumb(Lumeo.Size size, string track, string thumb)
    {
        var cut = RenderIt(p => p.Add(c => c.Size, size));

        var rootClass = cut.Find("[data-slot=slide-to-confirm]").GetAttribute("class")!.Split(' ');
        Assert.Contains(track, rootClass);
        Assert.Contains(thumb, Thumb(cut).GetAttribute("class")!.Split(' '));
    }

    [Fact]
    public void Class_Is_Merged_Last_And_Wins_Conflicts()
    {
        var cut = RenderIt(p => p.Add(c => c.Class, "max-w-xs custom-x"));

        var cls = cut.Find("[data-slot=slide-to-confirm]").GetAttribute("class")!.Split(' ');
        Assert.Contains("custom-x", cls);
        Assert.Contains("max-w-xs", cls);
        Assert.DoesNotContain("max-w-sm", cls);
    }

    [Fact]
    public void AdditionalAttributes_Land_On_Root()
    {
        var cut = _ctx.Render<Lumeo.SlideToConfirm>(p => p.AddUnmatched("data-testid", "pay"));

        Assert.NotNull(cut.Find("[data-slot=slide-to-confirm][data-testid=pay]"));
    }

    [Fact]
    public void Disabled_Disables_Thumb_And_Marks_Root()
    {
        var cut = RenderIt(p => p.Add(c => c.Disabled, true));

        Assert.True(Thumb(cut).HasAttribute("disabled"));
        Assert.Equal("true", cut.Find("[data-slot=slide-to-confirm]").GetAttribute("data-disabled"));
        Assert.Equal("true", cut.Find("[data-slot=slide-to-confirm]").GetAttribute("aria-disabled"));
    }

    // --- JS wiring ---------------------------------------------------------

    [Fact]
    public void Registers_Drag_Engine_With_Root_Id()
    {
        var cut = RenderIt();

        var inv = _motionModule.Invocations["motion.slideToConfirm"].Single();
        Assert.Equal(cut.Find("[data-slot=slide-to-confirm]").Id, inv.Arguments[0]);
    }

    [Fact]
    public void Consumer_Id_Is_The_Registered_Id()
    {
        _ctx.Render<Lumeo.SlideToConfirm>(p => p.AddUnmatched("id", "my-slider"));

        var inv = _motionModule.Invocations["motion.slideToConfirm"].Single();
        Assert.Equal("my-slider", inv.Arguments[0]);
    }

    [Fact]
    public async Task Dispose_Tears_Down_Drag_Engine()
    {
        var cut = RenderIt();
        var id = cut.Find("[data-slot=slide-to-confirm]").Id;

        await cut.Instance.DisposeAsync();

        var inv = _motionModule.Invocations["motion.disposeSlideToConfirm"].Single();
        Assert.Equal(id, inv.Arguments[0]);
    }

    // --- confirm paths -----------------------------------------------------

    private async Task JsConfirm(IRenderedComponent<Lumeo.SlideToConfirm> cut)
    {
        var inv = _motionModule.Invocations["motion.slideToConfirm"].Last();
        var reference = (DotNetObjectReference<Lumeo.SlideToConfirm>)inv.Arguments[1]!;
        await cut.InvokeAsync(() => reference.Value.OnSlideConfirmed());
    }

    [Fact]
    public async Task JsConfirm_Runs_OnConfirm_Once_And_Ends_Done()
    {
        var calls = 0;
        var cut = RenderIt(p => p
            .Add(c => c.ResetAfter, (int?)null)
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; })));

        await JsConfirm(cut);
        await JsConfirm(cut); // already done: ignored

        Assert.Equal(1, calls);
        Assert.Equal("done", State(cut));
        Assert.Equal("Done", LabelText(cut));
    }

    [Fact]
    public async Task Confirming_State_Shows_Spinner_And_Label_Until_Task_Settles()
    {
        var gate = new TaskCompletionSource();
        var cut = RenderIt(p => p
            .Add(c => c.ResetAfter, (int?)null)
            .Add(c => c.ConfirmingLabel, "Paying")
            .Add(c => c.DoneLabel, "Paid")
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => gate.Task)));

        var pending = JsConfirm(cut);

        Assert.Equal("confirming", State(cut));
        Assert.Equal("Paying", LabelText(cut));
        Assert.Equal("true", Thumb(cut).GetAttribute("aria-busy"));
        Assert.NotNull(cut.Find("[data-part=thumb] svg.animate-spin"));

        gate.SetResult();
        await pending;

        Assert.Equal("done", State(cut));
        Assert.Equal("Paid", LabelText(cut));
        Assert.Null(Thumb(cut).GetAttribute("aria-busy"));
    }

    [Fact]
    public async Task Second_Activation_While_Running_Is_Ignored()
    {
        var gate = new TaskCompletionSource();
        var calls = 0;
        var cut = RenderIt(p => p
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; return gate.Task; })));

        var first = JsConfirm(cut);
        await Thumb(cut).KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        await JsConfirm(cut);

        Assert.Equal(1, calls);
        gate.SetResult();
        await first;
    }

    [Fact]
    public async Task ResetAfter_Returns_To_Idle()
    {
        var cut = RenderIt(p => p
            .Add(c => c.ResetAfter, 40)
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { })));

        await JsConfirm(cut);

        cut.WaitForAssertion(() => Assert.Equal("idle", State(cut)), TimeSpan.FromSeconds(5));
        Assert.Equal("Slide to confirm", LabelText(cut));
    }

    [Fact]
    public async Task ResetAfter_Null_Stays_Done_Until_Reset_Is_Called()
    {
        var cut = RenderIt(p => p.Add(c => c.ResetAfter, (int?)null));

        await JsConfirm(cut);
        await Task.Delay(60);
        Assert.Equal("done", State(cut));

        await cut.InvokeAsync(() => cut.Instance.Reset());
        Assert.Equal("idle", State(cut));
    }

    [Fact]
    public async Task Throwing_OnConfirm_Returns_To_Idle_And_Reports_To_OnError()
    {
        Exception? seen = null;
        var cut = RenderIt(p => p
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => throw new InvalidOperationException("declined")))
            .Add(c => c.OnError, EventCallback.Factory.Create<Exception>(this, ex => seen = ex)));

        await JsConfirm(cut);

        Assert.Equal("idle", State(cut));
        Assert.IsType<InvalidOperationException>(seen);
        Assert.Equal("declined", seen!.Message);
    }

    [Fact]
    public async Task Throwing_OnConfirm_Without_OnError_Resets_Quietly_And_Can_Retry()
    {
        var attempts = 0;
        var cut = RenderIt(p => p
            .Add(c => c.ResetAfter, (int?)null)
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, async () =>
            {
                attempts++;
                await Task.Yield();
                if (attempts == 1) throw new InvalidOperationException("first try fails");
            })));

        await JsConfirm(cut);
        Assert.Equal("idle", State(cut));

        await JsConfirm(cut);
        Assert.Equal(2, attempts);
        Assert.Equal("done", State(cut));
    }

    [Fact]
    public async Task Disposing_During_Reset_Delay_Is_Clean()
    {
        var cut = RenderIt(p => p.Add(c => c.ResetAfter, 60_000));
        var pending = JsConfirm(cut);

        await cut.Instance.DisposeAsync();
        await pending; // the cancelled delay must not throw or hang
    }

    // --- keyboard ----------------------------------------------------------

    [Fact]
    public async Task Keyboard_Activation_Click_Confirms()
    {
        var calls = 0;
        var cut = RenderIt(p => p.Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; })));

        // Enter / Space on a button raises click with Detail == 0.
        await Thumb(cut).ClickAsync(new MouseEventArgs { Detail = 0 });

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Pointer_Click_Alone_Does_Not_Confirm()
    {
        var calls = 0;
        var cut = RenderIt(p => p.Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; })));

        await Thumb(cut).ClickAsync(new MouseEventArgs { Detail = 1 });

        Assert.Equal(0, calls);
        Assert.Equal("idle", State(cut));
    }

    [Theory]
    [InlineData("ArrowRight")]
    [InlineData("ArrowLeft")]
    public async Task Arrow_Keys_Confirm(string key)
    {
        var calls = 0;
        var cut = RenderIt(p => p.Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; })));

        await Thumb(cut).KeyDownAsync(new KeyboardEventArgs { Key = key });

        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData("ArrowUp")]
    [InlineData("a")]
    [InlineData("Tab")]
    public async Task Other_Keys_Do_Nothing(string key)
    {
        var calls = 0;
        var cut = RenderIt(p => p.Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; })));

        await Thumb(cut).KeyDownAsync(new KeyboardEventArgs { Key = key });

        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Disabled_Blocks_Keyboard_And_Js_Confirm()
    {
        var calls = 0;
        var cut = RenderIt(p => p
            .Add(c => c.Disabled, true)
            .Add(c => c.OnConfirm, EventCallback.Factory.Create(this, () => { calls++; })));

        await Thumb(cut).KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        await JsConfirm(cut);

        Assert.Equal(0, calls);
        Assert.Equal("idle", State(cut));
    }
}
