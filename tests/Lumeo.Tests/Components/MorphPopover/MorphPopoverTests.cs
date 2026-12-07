using System.Linq;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.MorphPopoverTests;

public class MorphPopoverTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motion;
    private readonly BunitJSModuleInterop _components;

    public MorphPopoverTests()
    {
        _ctx.AddLumeoServices();
        _components = _ctx.SetupComponentsModule();
        _motion = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motion.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.MorphPopover> Render(Action<ComponentParameterCollectionBuilder<Lumeo.MorphPopover>>? p = null)
        => _ctx.Render<Lumeo.MorphPopover>(p ?? (_ => { }));

    private static void OpenIt(IRenderedComponent<Lumeo.MorphPopover> cut) => cut.Find("[data-slot=morph-popover-trigger]").Click();

    private static void TypeText(IRenderedComponent<Lumeo.MorphPopover> cut, string text)
        => cut.Find("textarea").Input(text);

    private static AngleSharp.Dom.IElement SendButton(IRenderedComponent<Lumeo.MorphPopover> cut)
        => cut.FindAll("[role=dialog] button").Last();

    private static string TextareaValue(IRenderedComponent<Lumeo.MorphPopover> cut)
    {
        var t = cut.Find("textarea");
        return t.GetAttribute("value") ?? t.TextContent;
    }

    // ----- rendering / defaults ------------------------------------------------------------

    [Fact]
    public void Closed_Renders_Trigger_With_Default_Label_And_Aria()
    {
        var cut = Render();
        var trigger = cut.Find("[data-slot=morph-popover-trigger]");
        Assert.Contains("Feedback", trigger.TextContent);
        Assert.Equal("false", trigger.GetAttribute("aria-expanded"));
        Assert.Equal("dialog", trigger.GetAttribute("aria-haspopup"));
        Assert.Empty(cut.FindAll("[role=dialog]"));
        Assert.Equal("closed", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state"));
    }

    [Fact]
    public void Default_Icon_Is_Rendered_And_Custom_Icon_Replaces_It()
    {
        var cut = Render();
        Assert.NotEmpty(cut.Find("[data-slot=morph-popover-trigger]").QuerySelectorAll("svg"));

        var custom = Render(p => p.Add(c => c.Icon, (RenderFragment)(b => b.AddMarkupContent(0, "<i data-testid=\"mine\"></i>"))));
        Assert.NotEmpty(custom.Find("[data-slot=morph-popover-trigger]").QuerySelectorAll("[data-testid=mine]"));
        Assert.Empty(custom.Find("[data-slot=morph-popover-trigger]").QuerySelectorAll("svg"));
    }

    [Fact]
    public void Custom_Label_Is_Used_On_Trigger_And_As_Title()
    {
        var cut = Render(p => p.Add(c => c.Label, "Report a bug"));
        Assert.Contains("Report a bug", cut.Find("[data-slot=morph-popover-trigger]").TextContent);
        OpenIt(cut);
        Assert.Contains("Report a bug", cut.Find("[data-morph-label=title]").TextContent);
        var dialog = cut.Find("[role=dialog]");
        Assert.Equal(cut.Find("[data-morph-label=title] span[id]").Id, dialog.GetAttribute("aria-labelledby"));
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Reach_Root()
    {
        var cut = Render(p => p
            .Add(c => c.Class, "my-class")
            .AddUnmatched("data-foo", "bar"));
        var root = cut.Find("[data-slot=morph-popover]");
        Assert.Contains("my-class", root.GetAttribute("class"));
        Assert.Equal("bar", root.GetAttribute("data-foo"));
    }

    [Fact]
    public void Align_End_Anchors_Surface_To_End_Edge()
    {
        var start = Render();
        Assert.Contains("start-0", start.Find("[data-morph-surface]").GetAttribute("class"));
        var end = Render(p => p.Add(c => c.Align, Lumeo.MorphPopover.MorphAlign.End));
        var cls = end.Find("[data-morph-surface]").GetAttribute("class")!;
        Assert.Contains("end-0", cls);
        Assert.DoesNotContain("start-0", cls);
    }

    // ----- opening -------------------------------------------------------------------------

    [Fact]
    public void Click_Opens_Panel_With_Default_Form_And_Placeholder()
    {
        var cut = Render();
        OpenIt(cut);

        Assert.Equal("open", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state"));
        Assert.Equal("true", cut.Find("[data-slot=morph-popover-trigger]").GetAttribute("aria-expanded"));
        Assert.Equal("What would make this better?", cut.Find("textarea").GetAttribute("placeholder"));
        Assert.Contains("Send", cut.Find("[role=dialog]").TextContent);
        Assert.Contains("Cancel", cut.Find("[role=dialog]").TextContent);
    }

    [Fact]
    public void Custom_Placeholder_And_Width_Apply()
    {
        var cut = Render(p => p.Add(c => c.Placeholder, "Tell us").Add(c => c.Width, 420));
        OpenIt(cut);
        Assert.Equal("Tell us", cut.Find("textarea").GetAttribute("placeholder"));
        Assert.Contains("420px", cut.Find("[data-morph-surface]").GetAttribute("style"));
    }

    [Fact]
    public void Open_Parameter_Opens_Initially()
    {
        var cut = Render(p => p.Add(c => c.Open, true));
        Assert.NotEmpty(cut.FindAll("[role=dialog]"));
    }

    [Fact]
    public void Open_Parameter_Change_Opens_And_Closes()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Open, true));
        Assert.NotEmpty(cut.FindAll("[role=dialog]"));
        cut.Render(p => p.Add(c => c.Open, false));
        Assert.Empty(cut.FindAll("[role=dialog]"));
    }

    [Fact]
    public void OpenChanged_Fires_On_Open_And_Close()
    {
        var seen = new List<bool>();
        var cut = Render(p => p.Add(c => c.OpenChanged, EventCallback.Factory.Create<bool>(this, v => seen.Add(v))));
        OpenIt(cut);
        cut.FindAll("button").First(b => b.TextContent.Contains("Cancel")).Click();
        Assert.Equal(new[] { true, false }, seen);
    }

    [Fact]
    public void Disabled_Trigger_Does_Not_Open()
    {
        var cut = Render(p => p.Add(c => c.Disabled, true));
        Assert.True(cut.Find("[data-slot=morph-popover-trigger]").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[role=dialog]"));
    }

    // ----- JS wiring / overlay behaviour ---------------------------------------------------

    [Fact]
    public void Morph_Interop_Is_Called_Per_Phase_Change_Not_Per_Render()
    {
        var cut = Render();
        OpenIt(cut);
        TypeText(cut, "a");
        TypeText(cut, "ab");
        var phases = _motion.Invocations.Where(i => i.Identifier == "motion.morphPopover").Select(i => i.Arguments[1]).ToList();
        Assert.Equal(new object?[] { "closed", "open" }, phases);
    }

    [Fact]
    public void Open_Registers_ClickOutside_And_FocusTrap_On_Panel()
    {
        var cut = Render();
        OpenIt(cut);
        var panelId = cut.Find("[role=dialog]").Id;

        var click = _components.Invocations.Single(i => i.Identifier == "registerClickOutside");
        Assert.Equal(panelId, click.Arguments[0]);
        var trap = _components.Invocations.Single(i => i.Identifier == "setupFocusTrap");
        Assert.Equal(panelId, trap.Arguments[0]);
    }

    [Fact]
    public void Escape_Closes_And_Releases_Overlay_And_Focuses_Trigger()
    {
        var cut = Render();
        OpenIt(cut);
        var panelId = cut.Find("[role=dialog]").Id;
        var triggerId = cut.Find("[data-slot=morph-popover-trigger]").Id;

        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(cut.FindAll("[role=dialog]"));
        Assert.Contains(_components.Invocations, i => i.Identifier == "unregisterClickOutside" && (string?)i.Arguments[0] == panelId);
        Assert.Contains(_components.Invocations, i => i.Identifier == "removeFocusTrap" && (string?)i.Arguments[0] == panelId);
        Assert.Contains(_components.Invocations, i => i.Identifier == "focusElementById" && (string?)i.Arguments[0] == triggerId);
    }

    [Fact]
    public async Task Click_Outside_Closes_Without_Explicit_Trigger_Focus()
    {
        var cut = Render();
        OpenIt(cut);
        var panelId = cut.Find("[role=dialog]").Id;
        var triggerId = cut.Find("[data-slot=morph-popover-trigger]").Id;

        var interop = _ctx.Services.GetRequiredService<ComponentInteropService>();
        await cut.InvokeAsync(() => interop.OnClickOutside(panelId!));

        Assert.Empty(cut.FindAll("[role=dialog]"));
        Assert.DoesNotContain(_components.Invocations, i => i.Identifier == "focusElementById" && (string?)i.Arguments[0] == triggerId);
    }

    [Fact]
    public async Task Dispose_While_Open_Releases_Overlay_And_Morph_State()
    {
        var cut = Render();
        OpenIt(cut);
        var panelId = cut.Find("[role=dialog]").Id;
        var rootId = cut.Find("[data-slot=morph-popover]").Id;

        await cut.Instance.DisposeAsync();

        Assert.Contains(_components.Invocations, i => i.Identifier == "unregisterClickOutside" && (string?)i.Arguments[0] == panelId);
        Assert.Contains(_components.Invocations, i => i.Identifier == "removeFocusTrap" && (string?)i.Arguments[0] == panelId);
        Assert.Contains(_motion.Invocations, i => i.Identifier == "motion.disposeMorphPopover" && (string?)i.Arguments[0] == rootId);
    }

    [Fact]
    public void Splatted_Id_Is_Used_For_Morph_Interop()
    {
        var cut = Render(p => p.AddUnmatched("id", "my-morph"));
        var invoke = _motion.Invocations.First(i => i.Identifier == "motion.morphPopover");
        Assert.Equal("my-morph", invoke.Arguments[0]);
    }

    // ----- submit flow ---------------------------------------------------------------------

    [Fact]
    public void Send_Is_Disabled_Until_Text_Is_Entered()
    {
        var cut = Render();
        OpenIt(cut);
        Assert.True(SendButton(cut).HasAttribute("disabled"));
        TypeText(cut, "hello");
        Assert.False(SendButton(cut).HasAttribute("disabled"));
    }

    [Fact]
    public void Submit_Calls_OnSubmit_Then_Shows_Sent_Pill_And_Closes()
    {
        string? got = null;
        var opens = new List<bool>();
        var cut = Render(p => p
            .Add(c => c.SentDuration, 60_000)
            .Add(c => c.OnSubmit, EventCallback.Factory.Create<string>(this, s => got = s))
            .Add(c => c.OpenChanged, EventCallback.Factory.Create<bool>(this, v => opens.Add(v))));
        OpenIt(cut);
        TypeText(cut, "love it");
        SendButton(cut).Click();

        Assert.Equal("love it", got);
        Assert.Equal("sent", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state"));
        Assert.Empty(cut.FindAll("[role=dialog]"));
        Assert.Contains("Thanks!", cut.Find("[data-slot=morph-popover-sent]").TextContent);
        Assert.Contains("Thanks!", cut.Find("[role=status]").TextContent);
        Assert.Equal(new[] { true, false }, opens);
        var phases = _motion.Invocations.Where(i => i.Identifier == "motion.morphPopover").Select(i => i.Arguments[1]).ToList();
        Assert.Equal(new object?[] { "closed", "open", "sent" }, phases);
    }

    [Fact]
    public void Sent_Pill_Returns_To_Button_After_SentDuration_And_Draft_Is_Cleared()
    {
        var cut = Render(p => p.Add(c => c.SentDuration, 30));
        OpenIt(cut);
        TypeText(cut, "text");
        SendButton(cut).Click();

        cut.WaitForAssertion(() => Assert.Equal("closed", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state")), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll("[data-slot=morph-popover-sent]"));

        // The pill closes on a real timer that renders off the test thread, so wait for the
        // reopened panel instead of asserting straight after the click (flaked under CI load).
        OpenIt(cut);
        cut.WaitForAssertion(() => Assert.Equal("", TextareaValue(cut)), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Custom_SentLabel_Is_Shown()
    {
        var cut = Render(p => p.Add(c => c.SentLabel, "Received").Add(c => c.SentDuration, 60_000));
        OpenIt(cut);
        TypeText(cut, "x");
        SendButton(cut).Click();
        Assert.Contains("Received", cut.Find("[data-slot=morph-popover-sent]").TextContent);
    }

    [Fact]
    public void While_Submitting_Shows_Sending_State_And_Ignores_Second_Submit()
    {
        var tcs = new TaskCompletionSource();
        var calls = 0;
        var cut = Render(p => p
            .Add(c => c.SentDuration, 60_000)
            .Add(c => c.OnSubmit, EventCallback.Factory.Create<string>(this, async _ => { calls++; await tcs.Task; })));
        OpenIt(cut);
        TypeText(cut, "slow");
        SendButton(cut).Click();

        Assert.Contains("Sending", cut.Find("[role=dialog]").TextContent);
        Assert.True(cut.Find("textarea").HasAttribute("disabled"));
        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Enter", CtrlKey = true });
        Assert.Equal(1, calls);
        // Escape cannot cancel an in-flight submit.
        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.NotEmpty(cut.FindAll("[role=dialog]"));

        tcs.SetResult();
        cut.WaitForAssertion(() => Assert.Equal("sent", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state")));
    }

    [Fact]
    public void Failing_OnSubmit_Returns_To_Form_With_Text_Kept()
    {
        var cut = Render(p => p.Add(c => c.OnSubmit, EventCallback.Factory.Create<string>(this, (Func<string, Task>)(_ => throw new InvalidOperationException("boom")))));
        OpenIt(cut);
        TypeText(cut, "keep me");
        SendButton(cut).Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[role=alert]")));
        Assert.Equal("open", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state"));
        Assert.Equal("keep me", TextareaValue(cut));
        Assert.False(cut.Find("textarea").HasAttribute("disabled"));
        Assert.False(SendButton(cut).HasAttribute("disabled"));
    }

    [Fact]
    public void Ctrl_Enter_Submits_Default_Form()
    {
        string? got = null;
        var cut = Render(p => p
            .Add(c => c.SentDuration, 60_000)
            .Add(c => c.OnSubmit, EventCallback.Factory.Create<string>(this, s => got = s)));
        OpenIt(cut);
        TypeText(cut, "quick");
        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Enter", CtrlKey = true });
        Assert.Equal("quick", got);
    }

    [Fact]
    public void Draft_Survives_Cancel_And_Reopen()
    {
        var cut = Render();
        OpenIt(cut);
        TypeText(cut, "draft");
        cut.FindAll("button").First(b => b.TextContent.Contains("Cancel")).Click();
        OpenIt(cut);
        Assert.Equal("draft", TextareaValue(cut));
    }

    // ----- ChildContent --------------------------------------------------------------------

    [Fact]
    public void ChildContent_Replaces_Default_Form_And_Exposes_Close_And_Submit()
    {
        string? got = null;
        var cut = Render(p => p
            .Add(c => c.SentDuration, 60_000)
            .Add(c => c.OnSubmit, EventCallback.Factory.Create<string>(this, s => got = s))
            .Add(c => c.ChildContent, (RenderFragment<Lumeo.MorphPopover.MorphContext>)(ctx => b =>
            {
                b.OpenElement(0, "button");
                b.AddAttribute(1, "id", "mine-submit");
                b.AddAttribute(2, "onclick", EventCallback.Factory.Create(this, () => ctx.Submit("custom")));
                b.AddContent(3, "Go");
                b.CloseElement();
                b.OpenElement(4, "button");
                b.AddAttribute(5, "id", "mine-close");
                b.AddAttribute(6, "onclick", EventCallback.Factory.Create(this, () => ctx.Close()));
                b.AddContent(7, "Nope");
                b.CloseElement();
            })));
        OpenIt(cut);
        Assert.Empty(cut.FindAll("textarea"));

        cut.Find("#mine-close").Click();
        Assert.Empty(cut.FindAll("[role=dialog]"));

        OpenIt(cut);
        cut.Find("#mine-submit").Click();
        Assert.Equal("custom", got);
        Assert.Equal("sent", cut.Find("[data-slot=morph-popover]").GetAttribute("data-state"));
    }
}
