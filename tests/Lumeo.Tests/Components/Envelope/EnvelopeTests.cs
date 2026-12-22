using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Env = Lumeo.Envelope;

namespace Lumeo.Tests.Components.Envelope;

public class EnvelopeTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public EnvelopeTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Env> Render(Action<ComponentParameterCollectionBuilder<Env>>? configure = null) =>
        _ctx.Render<Env>(p =>
        {
            p.AddChildContent("<span>content</span>");
            configure?.Invoke(p);
        });

    private static string Stage(IRenderedComponent<Env> cut) => cut.Find("button").GetAttribute("data-stage")!;

    // ── Markup ────────────────────────────────────────────────────────────────

    [Fact]
    public void Renders_A_Button_With_Closed_Stage_And_Default_Mode()
    {
        var cut = Render();
        var button = cut.Find("button.lumeo-envelope");

        Assert.Equal("button", button.GetAttribute("type"));
        Assert.Equal("closed", button.GetAttribute("data-stage"));
        Assert.Equal("step-flip", button.GetAttribute("data-mode"));
        Assert.Equal("adaptive", button.GetAttribute("data-variant"));
        Assert.Equal("false", button.GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Accessible_Name_Is_Localised_Label_Plus_Caption()
    {
        var cut = Render();
        Assert.Equal("Envelope. Tap to open", cut.Find("button").GetAttribute("aria-label"));
        Assert.Equal("Tap to open", cut.Find(".lumeo-envelope-caption").TextContent);
    }

    [Fact]
    public void Custom_Label_Replaces_The_Default_Name()
    {
        var cut = Render(p => p.Add(x => x.Label, "Welcome pack"));
        Assert.Equal("Welcome pack. Tap to open", cut.Find("button").GetAttribute("aria-label"));
    }

    [Fact]
    public void ShowCaption_False_Hides_The_Caption()
    {
        var cut = Render(p => p.Add(x => x.ShowCaption, false));
        Assert.Empty(cut.FindAll(".lumeo-envelope-caption"));
    }

    [Fact]
    public void Class_And_SleeveClass_And_Unmatched_Attributes_Land_On_Their_Elements()
    {
        var cut = Render(p =>
        {
            p.Add(x => x.Class, "my-root");
            p.Add(x => x.SleeveClass, "my-sleeve");
            p.AddUnmatched("data-testid", "env");
        });
        var button = cut.Find("button");

        Assert.Contains("my-root", button.GetAttribute("class"));
        Assert.Equal("env", button.GetAttribute("data-testid"));
        Assert.Contains("my-sleeve", cut.Find(".lumeo-envelope-box").GetAttribute("class"));
    }

    [Fact]
    public void Peek_Parameters_Become_Clamped_Pixel_Variables()
    {
        var cut = Render(p =>
        {
            p.Add(x => x.InitialPeek, 20);
            p.Add(x => x.HoverPeek, 5000);
        });
        var style = cut.Find("button").GetAttribute("style")!;

        Assert.Contains("--lumeo-envelope-initial-peek: 20px", style);
        Assert.Contains("--lumeo-envelope-hover-peek: 600px", style);
    }

    [Fact]
    public void A_Caller_Style_Is_Appended_To_The_Peek_Variables_Not_Replacing_Them()
    {
        var cut = Render(p => p.AddUnmatched("style", "--lumeo-envelope-accent: oklch(0.6 0.1 40);").AddUnmatched("data-x", "1"));
        var button = cut.Find("button");
        var style = button.GetAttribute("style")!;

        Assert.Contains("--lumeo-envelope-initial-peek: 38px", style);
        Assert.Contains("--lumeo-envelope-accent: oklch(0.6 0.1 40);", style);
        Assert.Equal("1", button.GetAttribute("data-x"));
    }

    [Theory]
    [InlineData(Env.EnvelopePreset.Emerald, "lumeo-envelope-emerald")]
    [InlineData(Env.EnvelopePreset.Indigo, "lumeo-envelope-indigo")]
    [InlineData(Env.EnvelopePreset.Rose, "lumeo-envelope-rose")]
    [InlineData(Env.EnvelopePreset.Lavender, "lumeo-envelope-lavender")]
    [InlineData(Env.EnvelopePreset.Zinc, "lumeo-envelope-zinc")]
    public void Presets_Add_Their_Class(Env.EnvelopePreset preset, string cssClass)
    {
        var cut = Render(p => p.Add(x => x.Preset, preset));
        Assert.Contains(cssClass, cut.Find("button").GetAttribute("class"));
    }

    [Fact]
    public void No_Preset_Adds_No_Preset_Class()
    {
        var cut = Render();
        Assert.DoesNotContain("lumeo-envelope-emerald", cut.Find("button").GetAttribute("class"));
    }

    [Fact]
    public void Ivory_Card_Variant_Is_Marked()
    {
        var cut = Render(p => p.Add(x => x.CardVariant, Env.EnvelopeCardVariant.Ivory));
        Assert.Equal("ivory", cut.Find("button").GetAttribute("data-variant"));
    }

    // ── Stage transitions ─────────────────────────────────────────────────────

    [Fact]
    public void StepFlip_Takes_Three_Clicks_Open_Flip_Close()
    {
        var cut = Render();
        var button = cut.Find("button");

        button.Click();
        Assert.Equal("open", Stage(cut));
        Assert.Equal("true", cut.Find("button").GetAttribute("aria-expanded"));
        Assert.Equal("Tap to flip", cut.Find(".lumeo-envelope-caption").TextContent);

        cut.Find("button").Click();
        Assert.Equal("flipped", Stage(cut));
        Assert.Equal("Tap to close", cut.Find(".lumeo-envelope-caption").TextContent);

        cut.Find("button").Click();
        Assert.Equal("closed", Stage(cut));
        Assert.Equal("false", cut.Find("button").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void AutoFlip_Opens_And_Flips_On_The_First_Click_And_Closes_On_The_Second()
    {
        var cut = Render(p => p.Add(x => x.InteractionMode, Env.EnvelopeInteractionMode.AutoFlip));
        Assert.Equal("auto-flip", cut.Find("button").GetAttribute("data-mode"));

        cut.Find("button").Click();
        Assert.Equal("flipped", Stage(cut));

        cut.Find("button").Click();
        Assert.Equal("closed", Stage(cut));
    }

    [Fact]
    public void AutoFlip_With_The_Card_Already_Out_Closes_On_The_Next_Click()
    {
        var cut = Render(p =>
        {
            p.Add(x => x.InteractionMode, Env.EnvelopeInteractionMode.AutoFlip);
            p.Add(x => x.DefaultOpen, true);
        });
        Assert.Equal("open", Stage(cut));

        cut.Find("button").Click();
        Assert.Equal("closed", Stage(cut));
    }

    [Fact]
    public void DefaultOpen_Starts_With_The_Card_Out_Then_Steps_On()
    {
        var cut = Render(p => p.Add(x => x.DefaultOpen, true));
        Assert.Equal("open", Stage(cut));

        cut.Find("button").Click();
        Assert.Equal("flipped", Stage(cut));
    }

    // ── Keyboard ──────────────────────────────────────────────────────────────

    [Fact]
    public void Escape_Closes_From_Open_And_From_Flipped()
    {
        var cut = Render();
        cut.Find("button").Click();
        cut.Find("button").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("closed", Stage(cut));

        cut.Find("button").Click();
        cut.Find("button").Click();
        Assert.Equal("flipped", Stage(cut));
        cut.Find("button").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("closed", Stage(cut));
    }

    [Fact]
    public void Escape_When_Closed_Does_Nothing_And_Raises_No_Event()
    {
        var calls = 0;
        var cut = Render(p => p.Add(x => x.OnOpenChanged, EventCallback.Factory.Create<bool>(this, _ => calls++)));
        cut.Find("button").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("closed", Stage(cut));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Other_Keys_Do_Not_Move_The_Card()
    {
        var cut = Render();
        cut.Find("button").KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.Equal("closed", Stage(cut));
    }

    [Fact]
    public void Root_Is_A_Native_Button_So_Enter_And_Space_Click_It()
    {
        var cut = Render();
        var button = cut.Find("button");
        Assert.Equal("BUTTON", button.TagName);
        Assert.Null(button.GetAttribute("disabled"));
        Assert.Null(button.GetAttribute("tabindex"));
    }

    // ── Callbacks and binding ─────────────────────────────────────────────────

    [Fact]
    public void OnOpenChange_And_OpenChanged_Fire_Only_When_The_Card_Leaves_Or_Enters_The_Sleeve()
    {
        var changes = new List<bool>();
        var opened = new List<bool>();
        var cut = Render(p =>
        {
            p.Add(x => x.OnOpenChanged, EventCallback.Factory.Create<bool>(this, v => changes.Add(v)));
            p.Add(x => x.OpenChanged, EventCallback.Factory.Create<bool>(this, v => opened.Add(v)));
        });

        cut.Find("button").Click();   // closed -> open: true
        cut.Find("button").Click();   // open -> flipped: no change of openness
        cut.Find("button").Click();   // flipped -> closed: false

        Assert.Equal(new[] { true, false }, changes);
        Assert.Equal(new[] { true, false }, opened);
    }

    [Fact]
    public void Controlled_Open_Follows_The_Parameter()
    {
        var cut = Render(p =>
        {
            p.Add(x => x.Open, false);
            p.Add(x => x.OpenChanged, EventCallback.Factory.Create<bool>(this, _ => { }));
        });
        Assert.Equal("closed", Stage(cut));

        cut.Render(p =>
        {
            p.Add(x => x.Open, true);
            p.Add(x => x.OpenChanged, EventCallback.Factory.Create<bool>(this, _ => { }));
        });
        Assert.Equal("open", Stage(cut));

        cut.Render(p =>
        {
            p.Add(x => x.Open, false);
            p.Add(x => x.OpenChanged, EventCallback.Factory.Create<bool>(this, _ => { }));
        });
        Assert.Equal("closed", Stage(cut));
    }

    [Fact]
    public void Open_In_AutoFlip_Shows_The_Back()
    {
        var cut = Render(p =>
        {
            p.Add(x => x.Open, true);
            p.Add(x => x.InteractionMode, Env.EnvelopeInteractionMode.AutoFlip);
        });
        Assert.Equal("flipped", Stage(cut));
    }

    [Fact]
    public void A_Constant_Open_True_Does_Not_Reopen_The_Card_After_The_User_Closes_It()
    {
        var cut = Render(p => p.Add(x => x.Open, true));
        Assert.Equal("open", Stage(cut));

        cut.Find("button").Click();
        cut.Find("button").Click();
        Assert.Equal("closed", Stage(cut));

        cut.Render(p => p.Add(x => x.Open, true).AddChildContent("<span>content</span>"));
        Assert.Equal("closed", Stage(cut));
    }

    // ── Context and parts ─────────────────────────────────────────────────────

    [Fact]
    public void Parts_Read_The_Stage_From_The_Cascading_Context()
    {
        var cut = _ctx.Render<Env>(p => p.AddChildContent(b =>
        {
            b.OpenComponent<EnvelopeCard>(0);
            b.AddAttribute(1, "ChildContent", (RenderFragment)(inner =>
            {
                inner.OpenComponent<EnvelopeFront>(0);
                inner.CloseComponent();
                inner.OpenComponent<EnvelopeBack>(2);
                inner.CloseComponent();
            }));
            b.CloseComponent();
        }));

        Assert.Equal("closed", cut.Find("[data-slot=envelope-card]").GetAttribute("data-stage"));
        Assert.Equal("true", cut.Find("[data-slot=envelope-front]").GetAttribute("data-active"));
        Assert.Equal("false", cut.Find("[data-slot=envelope-back]").GetAttribute("data-active"));

        cut.Find("button").Click();
        cut.Find("button").Click();

        Assert.Equal("flipped", cut.Find("[data-slot=envelope-card]").GetAttribute("data-stage"));
        Assert.Equal("false", cut.Find("[data-slot=envelope-front]").GetAttribute("data-active"));
        Assert.Equal("true", cut.Find("[data-slot=envelope-back]").GetAttribute("data-active"));
    }

    [Fact]
    public async Task A_Custom_Part_Can_Toggle_Through_The_Context_And_Reads_Hover()
    {
        Env.EnvelopeContext? seen = null;
        var cut = _ctx.Render<Env>(p => p.AddChildContent(b =>
        {
            b.OpenComponent<CascadingValueProbe>(0);
            b.AddAttribute(1, "OnContext", (Action<Env.EnvelopeContext?>)(c => seen = c));
            b.CloseComponent();
        }));

        Assert.NotNull(seen);
        Assert.Equal(Env.EnvelopeStage.Closed, seen!.Stage);
        Assert.False(seen.Open);
        Assert.False(seen.Hovered);
        Assert.Equal(Env.EnvelopeInteractionMode.StepFlip, seen.InteractionMode);

        cut.Find("button").PointerEnter();
        Assert.True(seen!.Hovered);
        Assert.Equal("true", cut.Find("button").GetAttribute("data-hovered"));
        cut.Find("button").PointerLeave();
        Assert.False(seen!.Hovered);

        await cut.InvokeAsync(() => seen!.ToggleAsync());
        Assert.Equal("open", Stage(cut));
        Assert.True(seen!.Open);
    }

    [Fact]
    public async Task Public_ToggleAsync_And_CloseAsync_Drive_The_Same_Stages()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.ToggleAsync());
        Assert.Equal("open", Stage(cut));
        await cut.InvokeAsync(() => cut.Instance.CloseAsync());
        Assert.Equal("closed", Stage(cut));
    }

    private class CascadingValueProbe : ComponentBase
    {
        [CascadingParameter] public Env.EnvelopeContext? Context { get; set; }
        [Parameter] public Action<Env.EnvelopeContext?>? OnContext { get; set; }
        protected override void OnParametersSet() => OnContext?.Invoke(Context);
    }
}
