using System.Globalization;
using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.TrimRangeTests;

public class TrimRangeTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public TrimRangeTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        _ctx.AddLumeoServices();
        var v = typeof(ComponentInteropService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(ComponentInteropService).Assembly.GetName().Version?.ToString() ?? "0";
        _module = _ctx.JSInterop.SetupModule($"./_content/Lumeo/js/trim-range.js?v={v}");
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.TrimRange> Render(Action<ComponentParameterCollectionBuilder<Lumeo.TrimRange>>? more = null) =>
        _ctx.Render<Lumeo.TrimRange>(p => more?.Invoke(p));

    private static string Attr(IRenderedComponent<Lumeo.TrimRange> cut, string grip, string name) =>
        cut.Find($"[data-trim-grip='{grip}']").GetAttribute(name)!;

    private static Lumeo.TrimRange.TrimPoints P(double s, double e) => new(s, e);

    private async Task Key(IRenderedComponent<Lumeo.TrimRange> cut, string grip, string key, bool shift = false) =>
        await cut.Find($"[data-trim-grip='{grip}']").KeyDownAsync(new KeyboardEventArgs { Key = key, ShiftKey = shift });

    // --- rendering ---------------------------------------------------------------------------

    [Fact]
    public void Renders_Group_With_Localised_Default_Label()
    {
        var cut = Render();
        var root = cut.Find("[data-slot='trim-range']");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("Trim audio", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(p => p.Add(c => c.AriaLabel, "Cut the intro"));
        Assert.Equal("Cut the intro", cut.Find("[data-slot='trim-range']").GetAttribute("aria-label"));
    }

    [Fact]
    public void Default_Selection_Is_Twenty_To_Seventy_Five_Percent()
    {
        var cut = Render(); // duration 30
        Assert.Equal("6", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("22.5", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Grips_Are_Sliders_With_Time_Value_Text()
    {
        var cut = Render();
        foreach (var grip in new[] { "start", "end" })
        {
            Assert.Equal("slider", cut.Find($"[data-trim-grip='{grip}']").GetAttribute("role"));
            Assert.Equal("0", cut.Find($"[data-trim-grip='start']").GetAttribute("aria-valuemin"));
        }
        Assert.Equal("0:06.0", Attr(cut, "start", "aria-valuetext"));
        Assert.Equal("0:22.5", Attr(cut, "end", "aria-valuetext"));
        Assert.Equal("30", Attr(cut, "end", "aria-valuemax"));
    }

    [Fact]
    public void Grip_Limits_Follow_The_Other_Grip_And_MinLength()
    {
        var cut = Render(p => p.Add(c => c.MinLength, 2).Add(c => c.DefaultValue, P(10, 20)));
        Assert.Equal("18", Attr(cut, "start", "aria-valuemax"));
        Assert.Equal("12", Attr(cut, "end", "aria-valuemin"));
    }

    [Fact]
    public void Times_Show_Start_Length_And_End()
    {
        var cut = Render(p => p.Add(c => c.Duration, 120).Add(c => c.DefaultValue, P(5, 65.5)));
        Assert.Equal("0:05.0", cut.Find("[data-trim-time='start']").TextContent);
        Assert.Equal("1:00.5", cut.Find("[data-trim-time='length']").TextContent);
        Assert.Equal("1:05.5", cut.Find("[data-trim-time='end']").TextContent);
    }

    [Fact]
    public void Whole_Second_Step_Shows_No_Fraction()
    {
        var cut = Render(p => p.Add(c => c.Duration, 120).Add(c => c.Step, 1).Add(c => c.DefaultValue, P(5, 65)));
        Assert.Equal("0:05", cut.Find("[data-trim-time='start']").TextContent);
        Assert.Equal("1:05", cut.Find("[data-trim-time='end']").TextContent);
    }

    [Fact]
    public void ShowTimes_False_And_ShowRuler_False_Remove_Their_Parts()
    {
        var cut = Render(p => p.Add(c => c.ShowTimes, false).Add(c => c.ShowRuler, false));
        Assert.Empty(cut.FindAll("[data-trim-time]"));
        Assert.Empty(cut.FindAll(".lumeo-trim-range-ruler"));
        Assert.NotEmpty(Render().FindAll(".lumeo-trim-range-tick"));
    }

    [Fact]
    public void Ruler_Has_At_Most_Eleven_Ticks_Whatever_The_Duration()
    {
        foreach (var d in new[] { 3.0, 30, 3725, 86400 })
        {
            var cut = Render(p => p.Add(c => c.Duration, d));
            var n = cut.FindAll(".lumeo-trim-range-tick").Count;
            Assert.InRange(n, 2, 24);
            Assert.True(n <= 11 || d > 40000, $"duration {d} drew {n} ticks");
        }
    }

    [Fact]
    public void Bars_Are_Rendered_Twice_One_Muted_One_Accent_Layer()
    {
        var cut = Render(p => p.Add(c => c.Bars, 40));
        Assert.Equal(40, cut.FindAll(".lumeo-trim-range-bars-muted > i").Count);
        Assert.Equal(40, cut.FindAll(".lumeo-trim-range-bars-accent > i").Count);
    }

    [Fact]
    public void Bars_Are_Clamped_To_A_Safe_Range()
    {
        Assert.Single(Render(p => p.Add(c => c.Bars, 0)).FindAll(".lumeo-trim-range-bars-muted > i"));
        Assert.Equal(1024, Render(p => p.Add(c => c.Bars, 5_000_000)).FindAll(".lumeo-trim-range-bars-muted > i").Count);
    }

    [Fact]
    public void Without_Samples_The_Track_Is_Flat()
    {
        var cut = Render(p => p.Add(c => c.Bars, 8));
        var heights = cut.FindAll(".lumeo-trim-range-bars-muted > i").Select(i => i.GetAttribute("style")).Distinct().ToList();
        Assert.Single(heights);
        Assert.Contains("height:4%", heights[0]);
    }

    [Fact]
    public void Samples_Are_Reduced_To_Peaks_Scaled_To_The_Tallest_Bar()
    {
        // Four groups of two samples: peaks 0.2, 0.5, 1.0, 0.1 -> tallest bar is 100%.
        var samples = new double[] { 0.1, -0.2, 0.5, 0.3, -1.0, 0.9, 0.05, 0.1 };
        var cut = Render(p => p.Add(c => c.Samples, samples).Add(c => c.Bars, 4));
        var styles = cut.FindAll(".lumeo-trim-range-bars-muted > i").Select(i => i.GetAttribute("style")!).ToList();
        Assert.Equal(new[] { "height:20%", "height:50%", "height:100%", "height:10%" }, styles.Select(s => s.TrimEnd(';')).ToArray());
    }

    [Fact]
    public void Float_Samples_Work_And_Samples_Wins_When_Both_Are_Set()
    {
        var floats = new float[] { 0.5f, 1f };
        var cut = Render(p => p.Add(c => c.SamplesFloat, floats).Add(c => c.Bars, 2));
        Assert.Contains("height:50%", cut.FindAll(".lumeo-trim-range-bars-muted > i")[0].GetAttribute("style"));

        var both = Render(p => p.Add(c => c.SamplesFloat, floats).Add(c => c.Samples, new double[] { 1, 0.25 }).Add(c => c.Bars, 2));
        Assert.Contains("height:25%", both.FindAll(".lumeo-trim-range-bars-muted > i")[1].GetAttribute("style"));
    }

    [Fact]
    public void Geometry_Parameters_Become_Css_Variables()
    {
        var cut = Render(p => p.Add(c => c.Height, 100).Add(c => c.HandleWidth, 20).Add(c => c.BarRadius, 5));
        var style = cut.Find("[data-slot='trim-range']").GetAttribute("style")!;
        Assert.Contains("--lumeo-trim-h:100px", style);
        Assert.Contains("--lumeo-trim-hw:20px", style);
        Assert.Contains("--lumeo-trim-r:5px", style);
        Assert.Contains("--lumeo-trim-s:20%", style);
        Assert.Contains("--lumeo-trim-e:75%", style);
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Reach_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Class, "my-trim").AddUnmatched("data-testid", "t1"));
        var root = cut.Find("[data-slot='trim-range']");
        Assert.Contains("my-trim", root.ClassName);
        Assert.Contains("lumeo-trim-range", root.ClassName);
        Assert.Equal("t1", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void A_Style_Attribute_Adds_To_The_Geometry_Variables_Instead_Of_Replacing_Them()
    {
        var cut = Render(p => p.AddUnmatched("style", "--lumeo-trim-range-accent: red"));
        var style = cut.Find("[data-slot='trim-range']").GetAttribute("style")!;
        Assert.Contains("--lumeo-trim-h:78px", style);
        Assert.Contains("--lumeo-trim-s:20%", style);
        Assert.Contains("--lumeo-trim-range-accent: red", style);
    }

    // --- preview ----------------------------------------------------------------------------

    [Fact]
    public void Preview_Button_Is_Hidden_Without_An_Audio_Source()
    {
        Assert.Empty(Render().FindAll("[data-trim-play]"));
        Assert.Empty(Render(p => p.Add(c => c.AudioSource, "  ")).FindAll("[data-trim-play]"));
    }

    [Fact]
    public void Preview_Button_Shows_With_A_Source_And_Carries_Localised_Labels()
    {
        var cut = Render(p => p.Add(c => c.AudioSource, "clip.wav"));
        var btn = cut.Find("[data-trim-play]");
        Assert.Equal("Play selection", btn.GetAttribute("aria-label"));
        Assert.Equal("false", btn.GetAttribute("aria-pressed"));
        var root = cut.Find("[data-slot='trim-range']");
        Assert.Equal("clip.wav", root.GetAttribute("data-source"));
        Assert.Equal("Pause", root.GetAttribute("data-label-pause"));
    }

    [Fact]
    public void ShowPreview_False_Hides_The_Button_Even_With_A_Source()
    {
        var cut = Render(p => p.Add(c => c.AudioSource, "clip.wav").Add(c => c.ShowPreview, false));
        Assert.Empty(cut.FindAll("[data-trim-play]"));
    }

    // --- value handling ---------------------------------------------------------------------

    [Fact]
    public void DefaultValue_Seeds_An_Uncontrolled_Selection()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(3, 9)));
        Assert.Equal("3", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("9", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Value_Wins_Over_DefaultValue_And_Is_Clamped_To_The_Clip()
    {
        var cut = Render(p => p.Add(c => c.Value, P(-5, 99)).Add(c => c.DefaultValue, P(3, 9)));
        Assert.Equal("0", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("30", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Value_Shorter_Than_MinLength_Grows_At_The_End()
    {
        var cut = Render(p => p.Add(c => c.Value, P(10, 10.2)).Add(c => c.MinLength, 3));
        Assert.Equal("10", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("13", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Value_At_The_End_Of_The_Clip_Grows_Backwards()
    {
        var cut = Render(p => p.Add(c => c.Value, P(29.9, 30)).Add(c => c.MinLength, 3));
        Assert.Equal("27", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("30", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Reversed_Value_Is_Swapped()
    {
        var cut = Render(p => p.Add(c => c.Value, P(20, 10)));
        Assert.Equal("10", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("20", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void MinLength_Longer_Than_The_Clip_Selects_The_Whole_Clip()
    {
        var cut = Render(p => p.Add(c => c.Duration, 4).Add(c => c.MinLength, 10));
        Assert.Equal("0", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("4", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Shrinking_Duration_Pulls_The_Selection_In()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(10, 25)));
        cut.Render(); // same parameters
        cut.Render(p => p.Add(c => c.Duration, 20).Add(c => c.DefaultValue, P(10, 25)));
        Assert.Equal("20", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public void Duration_Zero_Or_Invalid_Renders_Without_Throwing()
    {
        foreach (var d in new[] { 0.0, -3, double.NaN, double.PositiveInfinity })
        {
            var cut = Render(p => p.Add(c => c.Duration, d));
            Assert.Equal("0", Attr(cut, "start", "aria-valuenow"));
            Assert.Empty(cut.FindAll(".lumeo-trim-range-tick"));
        }
    }

    // --- keyboard ----------------------------------------------------------------------------

    [Fact]
    public async Task ArrowRight_On_Start_Grip_Moves_By_Step_And_Fires_All_Callbacks()
    {
        var change = new List<Lumeo.TrimRange.TrimPoints>();
        var commit = new List<Lumeo.TrimRange.TrimPoints>();
        var bound = new List<Lumeo.TrimRange.TrimPoints?>();
        var cut = Render(p => p
            .Add(c => c.DefaultValue, P(5, 20))
            .Add(c => c.OnChange, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, v => change.Add(v)))
            .Add(c => c.OnCommit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, v => commit.Add(v)))
            .Add(c => c.ValueChanged, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints?>(this, v => bound.Add(v))));

        await Key(cut, "start", "ArrowRight");

        Assert.Equal("5.1", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal(P(5.1, 20), Assert.Single(change));
        Assert.Equal(P(5.1, 20), Assert.Single(commit));
        Assert.Equal(P(5.1, 20), Assert.Single(bound));
    }

    [Fact]
    public async Task Arrow_Steps_Do_Not_Accumulate_Floating_Point_Error()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(0, 20)));
        for (var i = 0; i < 3; i++) await Key(cut, "start", "ArrowRight");
        Assert.Equal("0.3", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("0:00.3", Attr(cut, "start", "aria-valuetext"));
    }

    [Fact]
    public async Task ArrowLeft_And_ArrowRight_On_End_Grip()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(5, 20)));
        await Key(cut, "end", "ArrowLeft");
        Assert.Equal("19.9", Attr(cut, "end", "aria-valuenow"));
        await Key(cut, "end", "ArrowUp");
        await Key(cut, "end", "ArrowUp");
        Assert.Equal("20.1", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Start_Grip_Stops_At_Zero()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(0, 20)));
        await Key(cut, "start", "ArrowLeft");
        Assert.Equal("0", Attr(cut, "start", "aria-valuenow"));
    }

    [Fact]
    public async Task Start_Grip_Cannot_Pass_End_Minus_MinLength()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(8, 10)).Add(c => c.MinLength, 2).Add(c => c.Step, 1));
        await Key(cut, "start", "ArrowRight");
        Assert.Equal("8", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("10", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task End_Grip_Cannot_Pass_Start_Plus_MinLength_Or_The_Clip_End()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(8, 10)).Add(c => c.MinLength, 2).Add(c => c.Step, 1));
        await Key(cut, "end", "ArrowLeft");
        Assert.Equal("10", Attr(cut, "end", "aria-valuenow"));

        var atEnd = Render(p => p.Add(c => c.DefaultValue, P(8, 30)));
        await Key(atEnd, "end", "ArrowRight");
        Assert.Equal("30", Attr(atEnd, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Unchanged_Key_Press_Raises_No_Callback()
    {
        var calls = 0;
        var cut = Render(p => p
            .Add(c => c.DefaultValue, P(0, 20))
            .Add(c => c.OnCommit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, _ => calls++)));
        await Key(cut, "start", "ArrowLeft");
        await Key(cut, "start", "a");
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Shift_Arrow_Moves_Both_Ends_When_MoveSelection()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(5, 10)));
        await Key(cut, "start", "ArrowRight", shift: true);
        Assert.Equal("5.1", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("10.1", Attr(cut, "end", "aria-valuenow"));
        await Key(cut, "end", "ArrowLeft", shift: true);
        Assert.Equal("5", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("10", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Shift_Arrow_Keeps_The_Length_At_The_Clip_Edges()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(0, 5)));
        await Key(cut, "start", "ArrowLeft", shift: true);
        Assert.Equal("0", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("5", Attr(cut, "end", "aria-valuenow"));

        var right = Render(p => p.Add(c => c.DefaultValue, P(25, 30)));
        await Key(right, "end", "ArrowRight", shift: true);
        Assert.Equal("25", Attr(right, "start", "aria-valuenow"));
        Assert.Equal("30", Attr(right, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Shift_Arrow_Moves_One_End_When_MoveSelection_Is_Off()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(5, 10)).Add(c => c.MoveSelection, false));
        await Key(cut, "start", "ArrowRight", shift: true);
        Assert.Equal("5.1", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("10", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task PageUp_And_PageDown_Move_Ten_Steps()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(5, 20)));
        await Key(cut, "start", "PageUp");
        Assert.Equal("6", Attr(cut, "start", "aria-valuenow"));
        await Key(cut, "end", "PageDown");
        Assert.Equal("19", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Home_And_End_Jump_To_The_Limits()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(5, 20)).Add(c => c.MinLength, 2));
        await Key(cut, "start", "Home");
        Assert.Equal("0", Attr(cut, "start", "aria-valuenow"));
        await Key(cut, "start", "End");
        Assert.Equal("18", Attr(cut, "start", "aria-valuenow"));
        await Key(cut, "end", "Home");
        Assert.Equal("20", Attr(cut, "end", "aria-valuenow")); // start 18 + MinLength 2
        await Key(cut, "end", "End");
        Assert.Equal("30", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Disabled_Ignores_Keys_And_Leaves_The_Tab_Order()
    {
        var calls = 0;
        var cut = Render(p => p
            .Add(c => c.Disabled, true)
            .Add(c => c.DefaultValue, P(5, 20))
            .Add(c => c.OnChange, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, _ => calls++)));
        Assert.Equal("-1", cut.Find("[data-trim-grip='start']").GetAttribute("tabindex"));
        Assert.Equal("true", Attr(cut, "end", "aria-disabled"));
        Assert.Equal("true", cut.Find("[data-slot='trim-range']").GetAttribute("data-disabled"));
        await Key(cut, "start", "ArrowRight");
        Assert.Equal("5", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Enabled_Grips_Are_In_The_Tab_Order()
    {
        var cut = Render();
        Assert.Equal("0", cut.Find("[data-trim-grip='start']").GetAttribute("tabindex"));
        Assert.Null(cut.Find("[data-trim-grip='end']").GetAttribute("aria-disabled"));
    }

    // --- controlled ---------------------------------------------------------------------------

    [Fact]
    public async Task Controlled_Value_Follows_The_Parent_After_A_Key_Press()
    {
        Lumeo.TrimRange.TrimPoints? state = P(5, 20);
        var cut = Render(p => p
            .Add(c => c.Value, state)
            .Add(c => c.ValueChanged, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints?>(this, v => state = v)));
        await Key(cut, "start", "ArrowRight");
        Assert.Equal(P(5.1, 20), state);
        cut.Render(p => p.Add(c => c.Value, state));
        Assert.Equal("5.1", Attr(cut, "start", "aria-valuenow"));
    }

    [Fact]
    public void A_Parent_That_Passes_A_New_Value_Moves_The_Selection()
    {
        var cut = Render(p => p.Add(c => c.Value, P(5, 20)));
        cut.Render(p => p.Add(c => c.Value, P(1, 2)).Add(c => c.MinLength, 0.5));
        Assert.Equal("1", Attr(cut, "start", "aria-valuenow"));
        Assert.Equal("2", Attr(cut, "end", "aria-valuenow"));
    }

    // --- JS drag reports -----------------------------------------------------------------------

    [Fact]
    public async Task Drag_Report_Raises_Change_Without_Rendering_Then_Commit_Renders()
    {
        var change = new List<Lumeo.TrimRange.TrimPoints>();
        var commit = new List<Lumeo.TrimRange.TrimPoints>();
        var cut = Render(p => p
            .Add(c => c.DefaultValue, P(5, 20))
            .Add(c => c.OnChange, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, v => change.Add(v)))
            .Add(c => c.OnCommit, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, v => commit.Add(v))));
        var before = cut.Markup;

        await cut.InvokeAsync(() => cut.Instance.OnDragFromJs("start", 7.3, 20));
        Assert.Equal(P(7.3, 20), Assert.Single(change));
        Assert.Empty(commit);
        Assert.Equal(before, cut.Markup); // no Blazor render while dragging

        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs("start", 7.3, 20));
        Assert.Equal(P(7.3, 20), Assert.Single(commit));
        Assert.Equal("7.3", Attr(cut, "start", "aria-valuenow"));
    }

    [Fact]
    public async Task A_Parent_Value_During_A_Drag_Does_Not_Pull_The_Selection_Back()
    {
        var cut = Render(p => p.Add(c => c.Value, P(5, 20)));
        await cut.InvokeAsync(() => cut.Instance.OnDragFromJs("end", 5, 25));
        cut.Render(p => p.Add(c => c.Value, P(5, 20))); // parent re-renders with its old value mid-drag
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs("end", 5, 25));
        Assert.Equal("25", Attr(cut, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Js_Reports_Are_Clamped_And_Respect_MinLength()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, P(5, 10)).Add(c => c.MinLength, 2));
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs("start", 9.5, 10));
        Assert.Equal("8", Attr(cut, "start", "aria-valuenow"));
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs("end", 0, 999));
        Assert.Equal("30", Attr(cut, "end", "aria-valuenow"));

        var moved = Render(p => p.Add(c => c.DefaultValue, P(5, 10)));
        await moved.InvokeAsync(() => moved.Instance.OnCommitFromJs("move", 29, 34));
        Assert.Equal("25", Attr(moved, "start", "aria-valuenow"));
        Assert.Equal("30", Attr(moved, "end", "aria-valuenow"));
    }

    [Fact]
    public async Task Disabled_Ignores_Drag_Reports()
    {
        var calls = 0;
        var cut = Render(p => p
            .Add(c => c.Disabled, true)
            .Add(c => c.DefaultValue, P(5, 20))
            .Add(c => c.OnChange, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.OnDragFromJs("start", 9, 20));
        Assert.Equal(0, calls);
    }

    // --- lifecycle -----------------------------------------------------------------------------

    [Fact]
    public void Module_Is_Initialised_On_First_Render()
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "init"));
    }

    [Fact]
    public async Task Dispose_Tears_The_Script_Down_Once_And_Late_Reports_Are_Ignored()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnChange, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.TrimRange.TrimPoints>(this, _ => calls++)));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "init"));
        var instance = cut.Instance;

        await instance.DisposeAsync();
        await instance.DisposeAsync(); // idempotent enough: no throw

        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        await instance.OnDragFromJs("start", 9, 20);
        await instance.OnCommitFromJs("start", 9, 20);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Dispose_Before_The_Module_Loaded_Does_Not_Throw()
    {
        var cut = _ctx.Render<Lumeo.TrimRange>();
        await cut.Instance.DisposeAsync();
    }
}
