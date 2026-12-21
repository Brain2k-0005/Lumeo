using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.PatternLockTests;

/// <summary>Skipped-dot logic, pattern checking, attempts and results, keyboard, forged calls, disposal. Pointer hit-testing lives in pattern-lock.js and is checked in a real browser.</summary>
public class PatternLockTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/pattern-lock.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public PatternLockTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.PatternLock> Render(Action<ComponentParameterCollectionBuilder<L.PatternLock>>? p = null)
        => _ctx.Render<L.PatternLock>(b => p?.Invoke(b));

    private static string State(IRenderedComponent<L.PatternLock> cut) => cut.Find("[data-slot=pattern-lock]").GetAttribute("data-state")!;

    private static async Task Stroke(IRenderedComponent<L.PatternLock> cut, params int[] dots)
    {
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("start", -1));
        foreach (var d in dots) await cut.InvokeAsync(() => cut.Instance.NotifyPointer("dot", d));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("end", -1));
    }

    // ---- skipped dots ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(new[] { 0 }, 2, 3, new[] { 0, 1, 2 })]
    [InlineData(new[] { 0 }, 8, 3, new[] { 0, 4, 8 })]
    [InlineData(new[] { 1 }, 7, 3, new[] { 1, 4, 7 })]
    [InlineData(new[] { 6 }, 0, 3, new[] { 6, 3, 0 })]
    [InlineData(new[] { 0 }, 12, 4, new[] { 0, 4, 8, 12 })]
    [InlineData(new[] { 0 }, 5, 3, new[] { 0, 5 })]            // a knight's move passes no dot
    [InlineData(new[] { 4 }, 2, 3, new[] { 4, 2 })]            // neighbours on a diagonal
    [InlineData(new[] { 1, 0 }, 2, 3, new[] { 1, 0, 2 })]      // the dot in between is already used
    [InlineData(new int[0], 4, 3, new[] { 4 })]
    public void Dots_On_A_Straight_Line_Are_Added(int[] path, int next, int size, int[] expected)
        => Assert.Equal(expected, PatternPath.WithSkipped(path, next, size));

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(9)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void A_Used_Or_Out_Of_Range_Dot_Leaves_The_Path_Alone(int next)
        => Assert.Equal(new[] { 0, 1 }, PatternPath.WithSkipped(new[] { 0, 1 }, next, 3));

    [Fact]
    public void Normalize_Fills_Skipped_Dots_And_Drops_Repeats_And_Invalid_Dots()
    {
        Assert.Equal(new[] { 0, 1, 2, 5, 8 }, PatternPath.Normalize(new[] { 0, 2, 8 }, 3));
        Assert.Equal(new[] { 0, 1, 2 }, PatternPath.Normalize(new[] { 0, 2, 2, 99, -4 }, 3));
        Assert.Empty(PatternPath.Normalize(null, 3));
    }

    [Theory]
    [InlineData(12, 18, 6)]
    [InlineData(-4, 6, 2)]
    [InlineData(0, 5, 5)]
    [InlineData(0, 0, 0)]
    public void Gcd(int a, int b, int expected) => Assert.Equal(expected, PatternPath.Gcd(a, b));

    [Theory]
    [InlineData(-3, 2)]
    [InlineData(0, 2)]
    [InlineData(4, 4)]
    [InlineData(99, 6)]
    public void Size_Is_Clamped(int input, int expected) => Assert.Equal(expected, PatternPath.ClampSize(input));

    [Theory]
    [InlineData(4, "ArrowRight", 3, 5)]
    [InlineData(5, "ArrowRight", 3, 5)]
    [InlineData(4, "ArrowLeft", 3, 3)]
    [InlineData(0, "ArrowLeft", 3, 0)]
    [InlineData(0, "ArrowUp", 3, 0)]
    [InlineData(4, "ArrowDown", 3, 7)]
    [InlineData(7, "ArrowDown", 3, 7)]
    [InlineData(4, "Home", 3, 3)]
    [InlineData(4, "End", 3, 5)]
    [InlineData(4, "x", 3, 4)]
    public void Arrow_Moves_Stay_On_The_Pad(int from, string key, int size, int expected)
        => Assert.Equal(expected, PatternPath.Move(from, key, size));

    // ---- markup ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_Pad_Has_Size_Squared_Dot_Buttons_And_A_Titled_Group()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.Hint, "Use your usual pattern."));
        Assert.Equal(9, cut.FindAll("button.lumeo-pl-dot").Count);
        var group = cut.Find("[role=group]");
        Assert.Equal("Draw your unlock pattern", cut.Find(".lumeo-pl-title").TextContent);
        Assert.Contains(cut.Find(".lumeo-pl-title").Id!, group.GetAttribute("aria-labelledby") ?? "");
        Assert.Equal("Use your usual pattern.", cut.Find(".lumeo-pl-hint").TextContent);
        Assert.Equal("Dot 1, row 1, column 1", cut.FindAll("button.lumeo-pl-dot")[0].GetAttribute("aria-label"));
        Assert.Equal("Dot 6, row 2, column 3", cut.FindAll("button.lumeo-pl-dot")[5].GetAttribute("aria-label"));
        Assert.Equal("idle", State(cut));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 4)]
    [InlineData(4, 16)]
    [InlineData(99, 36)]
    public void The_Size_Parameter_Is_Clamped_To_2_To_6(int size, int dots)
        => Assert.Equal(dots, Render(p => p.Add(c => c.Size, size)).FindAll("button.lumeo-pl-dot").Count);

    [Fact]
    public void A_Custom_Title_Replaces_The_Localised_Default()
        => Assert.Equal("Vault", Render(p => p.Add(c => c.Title, "Vault")).Find(".lumeo-pl-title").TextContent);

    [Fact]
    public void Exactly_One_Dot_Is_In_The_Tab_Order()
    {
        var cut = Render();
        Assert.Equal(1, cut.FindAll("button.lumeo-pl-dot").Count(b => b.GetAttribute("tabindex") == "0"));
    }

    // ---- attempts and results ----------------------------------------------------------------------------------------

    [Fact]
    public async Task The_Correct_Pattern_Succeeds_And_Reports_The_Attempt_With_Skipped_Dots()
    {
        L.PatternLock.PatternResult? result = null;
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 2, 8 })
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, r => result = r)));
        await Stroke(cut, 0, 2, 8);
        Assert.Equal("success", State(cut));
        Assert.NotNull(result);
        Assert.True(result!.Success);
        Assert.Equal(new[] { 0, 1, 2, 5, 8 }, result.Attempt);
        Assert.Equal(0, cut.Instance.Failures);
    }

    [Fact]
    public async Task A_Wrong_Pattern_Fails_Counts_And_Shows_The_Error()
    {
        L.PatternLock.PatternResult? result = null;
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.ResultDuration, 0)
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, r => result = r)));
        await Stroke(cut, 0, 3, 6, 7);
        Assert.Equal("error", State(cut));
        Assert.False(result!.Success);
        Assert.Equal(new[] { 0, 3, 6, 7 }, result.Attempt);
        Assert.Equal(1, cut.Instance.Failures);
        Assert.Contains("Failed attempts: 1", cut.Find("[data-part=failures]").TextContent);
        Assert.Equal("Wrong pattern, try again", cut.Find("[data-part=status]").TextContent);
        await Stroke(cut, 0, 1, 4, 5);
        Assert.Equal(2, cut.Instance.Failures);
    }

    [Fact]
    public async Task The_Same_Dots_In_The_Reverse_Order_Do_Not_Match()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.ResultDuration, 0));
        await Stroke(cut, 5, 2, 1, 0);
        Assert.Equal("error", State(cut));
    }

    [Fact]
    public async Task A_Short_Attempt_Shows_The_Short_State_And_Is_Not_Reported()
    {
        var completed = 0;
        var attempts = 0;
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.ResultDuration, 0)
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, _ => completed++))
            .Add(c => c.OnAttempt, EventCallback.Factory.Create<IReadOnlyList<int>>(this, _ => attempts++)));
        await Stroke(cut, 0, 1);
        Assert.Equal("short", State(cut));
        Assert.Equal("Use at least 4 dots", cut.Find("[data-part=status]").TextContent);
        Assert.Equal(0, completed);
        Assert.Equal(0, attempts);
        Assert.Equal(0, cut.Instance.Failures);
    }

    [Fact]
    public async Task MinLength_Is_Respected_And_Clamped_To_The_Number_Of_Dots()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1 }).Add(c => c.MinLength, 2));
        await Stroke(cut, 0, 1);
        Assert.Equal("success", State(cut));
        var big = Render(p => p.Add(c => c.Pattern, new[] { 0, 1 }).Add(c => c.MinLength, 500).Add(c => c.Size, 2));
        await Stroke(big, 0, 1, 3, 2);
        Assert.Equal("error", State(big)); // needs all four dots, a pattern of two cannot match
    }

    [Fact]
    public async Task A_Stroke_With_No_Dots_Resets_The_Pad()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }));
        await Stroke(cut);
        Assert.Equal("idle", State(cut));
    }

    [Fact]
    public async Task The_Error_State_Clears_Itself_After_ResultDuration()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.ResultDuration, 30));
        await Stroke(cut, 0, 3, 6, 7);
        Assert.Equal("error", State(cut));
        cut.WaitForAssertion(() => Assert.Equal("idle", State(cut)), TimeSpan.FromSeconds(3));
        Assert.Empty(cut.FindAll("[data-on]"));
    }

    [Fact]
    public async Task Without_A_Pattern_The_Attempt_Is_Reported_And_Waits_For_SetResult()
    {
        IReadOnlyList<int>? attempt = null;
        L.PatternLock.PatternResult? result = null;
        var cut = Render(p => p
            .Add(c => c.OnAttempt, EventCallback.Factory.Create<IReadOnlyList<int>>(this, a => attempt = a))
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, r => result = r)));
        await Stroke(cut, 0, 2, 5, 8);
        Assert.Equal(new[] { 0, 1, 2, 5, 8 }, attempt);
        Assert.Equal("pending", State(cut));
        Assert.Null(result);
        await cut.InvokeAsync(() => cut.Instance.SetResultAsync(true));
        Assert.Equal("success", State(cut));
        Assert.True(result!.Success);
        Assert.Equal(attempt, result.Attempt);
    }

    [Theory]
    [InlineData(true, "success")]
    [InlineData(false, "error")]
    public async Task SetResult_Inside_An_Awaited_OnAttempt_Is_Heard(bool ok, string expected)
    {
        IRenderedComponent<L.PatternLock>? cut = null;
        var completed = 0;
        cut = Render(p => p.Add(c => c.ResultDuration, 0)
            .Add(c => c.OnAttempt, EventCallback.Factory.Create<IReadOnlyList<int>>(this, async _ =>
            {
                await Task.Yield();
                await cut!.Instance.SetResultAsync(ok);
            }))
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, _ => completed++)));
        await Stroke(cut, 0, 1, 2, 5);
        Assert.Equal(expected, State(cut));
        Assert.Equal(1, completed);
    }

    [Fact]
    public async Task SetResult_False_Counts_A_Failure_And_SetResult_Without_An_Attempt_Does_Nothing()
    {
        var completed = 0;
        var cut = Render(p => p.Add(c => c.ResultDuration, 0)
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, _ => completed++)));
        await cut.InvokeAsync(() => cut.Instance.SetResultAsync(true));
        Assert.Equal(0, completed);
        Assert.Equal("idle", State(cut));
        await Stroke(cut, 0, 1, 2, 5);
        await cut.InvokeAsync(() => cut.Instance.SetResultAsync(false));
        Assert.Equal("error", State(cut));
        Assert.Equal(1, cut.Instance.Failures);
        await cut.InvokeAsync(() => cut.Instance.SetResultAsync(true)); // no attempt waiting any more
        Assert.Equal(1, completed);
    }

    [Fact]
    public async Task The_Pattern_Is_Not_Written_To_The_Markup_Or_The_Js_Options()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }));
        await Stroke(cut, 0, 1);
        Assert.DoesNotContain("0,1,2,5", cut.Markup);
        var opts = Assert.IsAssignableFrom<IDictionary<string, object?>>(_module.Invocations.First(i => i.Identifier == "init").Arguments[1]);
        Assert.Equal(new[] { "size" }, opts.Keys);
    }

    [Fact]
    public async Task ResetAsync_Clears_The_Pad_And_Optionally_The_Failures()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.ResultDuration, 0));
        await Stroke(cut, 0, 3, 6, 7);
        await cut.Instance.ResetAsync();
        Assert.Equal("idle", State(cut));
        Assert.Equal(1, cut.Instance.Failures);
        await cut.Instance.ResetAsync(true);
        Assert.Equal(0, cut.Instance.Failures);
        Assert.Empty(cut.FindAll("[data-part=failures]"));
    }

    // ---- keyboard --------------------------------------------------------------------------------------------------

    private static void Key(IRenderedComponent<L.PatternLock> cut, int dot, string key)
        => cut.FindAll("button.lumeo-pl-dot")[dot].KeyDown(new KeyboardEventArgs { Key = key });

    [Fact]
    public void Enter_Adds_Dots_Backspace_Undoes_And_Escape_Clears()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }));
        Key(cut, 0, "Enter");
        Key(cut, 2, " ");
        Assert.Equal(new[] { 0, 1, 2 }, cut.Instance.CurrentPath);
        Assert.Equal("drawing", State(cut));
        Assert.Equal("3 dots selected", cut.Find("[data-part=status]").TextContent);
        Assert.Equal("true", cut.FindAll("button.lumeo-pl-dot")[1].GetAttribute("aria-pressed"));
        Key(cut, 2, "Backspace");
        Assert.Equal(new[] { 0, 1 }, cut.Instance.CurrentPath);
        Key(cut, 1, "Escape");
        Assert.Empty(cut.Instance.CurrentPath);
        Assert.Equal("idle", State(cut));
    }

    [Fact]
    public void Backspace_On_An_Empty_Pad_Is_Harmless()
    {
        var cut = Render();
        Key(cut, 0, "Backspace");
        Assert.Equal("idle", State(cut));
    }

    [Fact]
    public void Enter_On_A_Selected_Dot_Checks_The_Pattern()
    {
        L.PatternLock.PatternResult? result = null;
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 })
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, r => result = r)));
        Key(cut, 0, "Enter");
        Key(cut, 2, "Enter");
        Key(cut, 5, "Enter");
        Assert.Null(result);
        Key(cut, 5, "Enter"); // the last dot again: submit
        Assert.True(result!.Success);
        Assert.Equal("success", State(cut));
    }

    [Fact]
    public void Arrow_Keys_Move_The_Roving_Tab_Stop_And_The_Keyboard_Flag()
    {
        var cut = Render();
        Key(cut, 4, "ArrowRight");
        var dots = cut.FindAll("button.lumeo-pl-dot");
        Assert.Equal("0", dots[5].GetAttribute("tabindex"));
        Assert.Equal("-1", dots[0].GetAttribute("tabindex"));
        Assert.NotNull(cut.Find("[data-slot=pattern-lock]").GetAttribute("data-keyboard"));
        Assert.Contains(_module.Invocations, i => i.Identifier == "focusDot" && (int)i.Arguments[1]! == 5);
    }

    [Fact]
    public async Task Blur_Drops_An_Unfinished_Pattern()
    {
        var cut = Render();
        Key(cut, 0, "Enter");
        await cut.InvokeAsync(() => cut.Instance.NotifyBlur());
        Assert.Empty(cut.Instance.CurrentPath);
        Assert.Null(cut.Find("[data-slot=pattern-lock]").GetAttribute("data-keyboard"));
    }

    [Fact]
    public void Disabled_Disables_The_Dots_And_Ignores_Keys()
    {
        var cut = Render(p => p.Add(c => c.Disabled, true));
        Assert.All(cut.FindAll("button.lumeo-pl-dot"), b => Assert.NotNull(b.GetAttribute("disabled")));
        Assert.NotNull(cut.Find("[data-slot=pattern-lock]").GetAttribute("data-disabled"));
        cut.Instance.NotifyPointer("start", -1);
        Key(cut, 0, "Enter");
        Assert.Empty(cut.Instance.CurrentPath);
    }

    // ---- forged calls ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(-1)]
    [InlineData(9)]
    [InlineData(1000)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public async Task Forged_Dot_Indices_Outside_The_Pad_Are_Ignored(int dot)
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("start", -1));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("dot", dot));
        Assert.Empty(cut.Instance.CurrentPath);
        Assert.Equal("idle", State(cut));
    }

    [Fact]
    public async Task Forged_Duplicates_And_Unknown_Phases_Change_Nothing()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("start", -1));
        for (var i = 0; i < 5; i++) await cut.InvokeAsync(() => cut.Instance.NotifyPointer("dot", 4));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("explode", 3));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("", 3));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer(null!, 3));
        Assert.Equal(new[] { 4 }, cut.Instance.CurrentPath);
    }

    [Fact]
    public async Task A_Forged_Path_Can_Never_Hold_More_Than_Size_Squared_Distinct_Dots()
    {
        var cut = Render(p => p.Add(c => c.Size, 3));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("start", -1));
        for (var i = 0; i < 200; i++) await cut.InvokeAsync(() => cut.Instance.NotifyPointer("dot", i % 25));
        Assert.True(cut.Instance.CurrentPath.Count <= 9);
        Assert.Equal(cut.Instance.CurrentPath.Count, cut.Instance.CurrentPath.Distinct().Count());
        Assert.All(cut.Instance.CurrentPath, d => Assert.InRange(d, 0, 8));
    }

    [Fact]
    public async Task Forged_Pointer_Calls_Are_Ignored_When_Disabled_Or_Disposed()
    {
        var disabled = Render(p => p.Add(c => c.Disabled, true));
        await disabled.InvokeAsync(() => disabled.Instance.NotifyPointer("dot", 1));
        Assert.Empty(disabled.Instance.CurrentPath);

        var cut = Render();
        await cut.Instance.DisposeAsync();
        await cut.Instance.NotifyPointer("dot", 1);
        await cut.Instance.NotifyBlur();
        Assert.Empty(cut.Instance.CurrentPath);
    }

    [Fact]
    public async Task A_Forged_End_Without_A_Stroke_Does_Not_Raise_Callbacks()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 })
            .Add(c => c.OnComplete, EventCallback.Factory.Create<L.PatternLock.PatternResult>(this, _ => calls++))
            .Add(c => c.OnAttempt, EventCallback.Factory.Create<IReadOnlyList<int>>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("end", -1));
        Assert.Equal(0, calls);
        Assert.Equal(0, cut.Instance.Failures);
    }

    [Fact]
    public async Task A_Pad_That_Shrinks_Drops_Dots_That_No_Longer_Exist()
    {
        var cut = Render(p => p.Add(c => c.Size, 4));
        await cut.InvokeAsync(() => cut.Instance.NotifyPointer("dot", 15));
        cut.Render(p => p.Add(c => c.Size, 3));
        Assert.Empty(cut.Instance.CurrentPath);
        Assert.Equal(9, cut.FindAll("button.lumeo-pl-dot").Count);
        Assert.Contains(_module.Invocations, i => i.Identifier == "configure");
    }

    // ---- JS contract, disposal -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Dispose_Releases_The_Element_Once_And_Cancels_The_Revert_Timer()
    {
        var cut = Render(p => p.Add(c => c.Pattern, new[] { 0, 1, 2, 5 }).Add(c => c.ResultDuration, 20));
        await Stroke(cut, 0, 3, 6, 7);
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
        await Task.Delay(80);
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        Assert.Null(await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask()));
    }

    [Fact]
    public void Caller_Class_And_Style_Are_Merged_With_The_Components_Own()
    {
        var cut = Render(p => p.Add(c => c.Class, "mx-auto").AddUnmatched("style", "--lumeo-pattern-lock-active: red"));
        var root = cut.Find("[data-slot=pattern-lock]");
        Assert.Contains("mx-auto", root.ClassName);
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-pl-n:3;", style);
        Assert.Contains("--lumeo-pattern-lock-active: red", style);
    }
}
