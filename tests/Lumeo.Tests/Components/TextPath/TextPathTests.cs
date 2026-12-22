using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.TextPathTests;

public class TextPathSanitizeTests
{
    [Theory]
    [InlineData("M 20 120 A 100 100 0 1 1 220 120 Z")]
    [InlineData("M10,10 L20,20 h5 v-3 C1 2 3 4 5 6 S1 1 2 2 Q1 1 2 2 T3 3 a1 1 0 0 1 2 2 z")]
    [InlineData("m0 0 l1.5e-3 -2.5")]
    public void Valid_Path_Data_Passes(string d) => Assert.Equal(d.Trim(), Lumeo.TextPath.SanitizePath(d));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("L 10 10")]
    [InlineData("M 0 0 L 10 10\"><script>alert(1)</script>")]
    [InlineData("M 0 0 <b>")]
    [InlineData("M 0 0 L 10 10 url(#x)")]
    [InlineData("M 0 0 L 10 10 ;")]
    [InlineData("M 0 0 &lt;")]
    [InlineData("M 0 0 'onload=x")]
    public void Anything_Else_Is_Rejected(string? d) => Assert.Null(Lumeo.TextPath.SanitizePath(d));

    [Fact]
    public void Overlong_Path_Is_Rejected() => Assert.Null(Lumeo.TextPath.SanitizePath("M 0 0 " + new string('1', 4001)));

    [Theory]
    [InlineData("0 0 240 240", "0 0 240 240")]
    [InlineData(" 0,0,400,200 ", "0,0,400,200")]
    [InlineData("-10 -10 100.5 80", "-10 -10 100.5 80")]
    public void Valid_ViewBox_Passes(string v, string expected) => Assert.Equal(expected, Lumeo.TextPath.SanitizeViewBox(v));

    [Theory]
    [InlineData(null)]
    [InlineData("0 0 240")]
    [InlineData("0 0 240 240 5")]
    [InlineData("a b c d")]
    [InlineData("0 0 240 240\" onload=\"x")]
    public void Invalid_ViewBox_Is_Rejected(string? v) => Assert.Null(Lumeo.TextPath.SanitizeViewBox(v));
}

public class TextPathTests : IAsyncLifetime
{
    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"./_content/Lumeo.Motion/js/text-path.js?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public TextPathTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.TextPath> Render(Action<ComponentParameterCollectionBuilder<Lumeo.TextPath>>? configure = null, double? period = null, string text = "Hello")
    {
        if (period is double p) _module.Setup<double>("init", _ => true).SetResult(p);
        return _ctx.Render<Lumeo.TextPath>(pp =>
        {
            pp.Add(c => c.Text, text);
            configure?.Invoke(pp);
        });
    }

    private static string Run(IRenderedComponent<Lumeo.TextPath> cut) => cut.Find("textPath").TextContent.Replace(' ', ' ');

    [Fact]
    public void Text_Is_Exposed_Once_As_Real_Text_And_The_Drawing_Is_Hidden()
    {
        var cut = Render();
        Assert.Equal("Hello", cut.Find(".lumeo-text-path-sr").TextContent);
        Assert.Equal("true", cut.Find("svg").GetAttribute("aria-hidden"));
        Assert.Equal("false", cut.Find("svg").GetAttribute("focusable"));
    }

    [Fact]
    public void Without_Text_Nothing_Is_Drawn()
    {
        var cut = _ctx.Render<Lumeo.TextPath>();
        Assert.Empty(cut.FindAll(".lumeo-text-path-sr"));
        Assert.Empty(cut.FindAll("textPath"));
    }

    [Fact]
    public void Text_Is_Rendered_As_A_Real_Text_Path_Element()
    {
        var cut = Render();
        var tp = cut.Find("textPath");
        var href = tp.GetAttribute("href")!;
        Assert.StartsWith("#lumeo-text-path-", href);
        Assert.Equal(href[1..], cut.Find("path.lumeo-text-path-geometry").Id);
        Assert.Equal("0%", tp.GetAttribute("startOffset"));
    }

    [Theory]
    [InlineData(Lumeo.TextPath.TextPathPreset.Circle, "0 0 240 240", "A 100 100")]
    [InlineData(Lumeo.TextPath.TextPathPreset.Arc, "0 0 400 200", "A 180 180")]
    [InlineData(Lumeo.TextPath.TextPathPreset.Wave, "0 0 400 120", "C 58 0")]
    public void Presets_Bring_Their_Path_And_ViewBox(Lumeo.TextPath.TextPathPreset preset, string box, string fragment)
    {
        var cut = Render(p => p.Add(c => c.Preset, preset));
        Assert.Equal(box, cut.Find("svg").GetAttribute("viewBox"));
        Assert.Contains(fragment, cut.Find("path.lumeo-text-path-geometry").GetAttribute("d"));
    }

    [Fact]
    public void Custom_Path_Wins_Over_The_Preset_And_Uses_The_Default_ViewBox()
    {
        var cut = Render(p => p.Add(c => c.Path, "M 0 0 L 100 0"));
        Assert.Equal("M 0 0 L 100 0", cut.Find("path.lumeo-text-path-geometry").GetAttribute("d"));
        Assert.Equal("0 0 240 240", cut.Find("svg").GetAttribute("viewBox"));
        var boxed = Render(p => p.Add(c => c.Path, "M 0 0 L 100 0").Add(c => c.ViewBox, "0 0 100 40"));
        Assert.Equal("0 0 100 40", boxed.Find("svg").GetAttribute("viewBox"));
    }

    [Fact]
    public void An_Injection_Attempt_In_Path_Or_ViewBox_Never_Reaches_The_Markup()
    {
        var cut = Render(p => p
            .Add(c => c.Path, "M 0 0\"/><script>alert(1)</script>")
            .Add(c => c.ViewBox, "0 0 1 1\" onload=\"x"));
        Assert.DoesNotContain("<script", cut.Markup);
        Assert.DoesNotContain("onload", cut.Markup);
        Assert.Contains("A 100 100", cut.Find("path.lumeo-text-path-geometry").GetAttribute("d"));
        Assert.Equal("0 0 240 240", cut.Find("svg").GetAttribute("viewBox"));
    }

    [Fact]
    public void Static_Text_Is_One_Copy_And_Spaces_Are_Preserved()
    {
        var cut = Render(p => p.Add(c => c.Separator, " - "), text: "a b");
        Assert.Equal("a b - ", Run(cut));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 5)]
    [InlineData(500, 80)]
    public void Repeat_Is_Clamped(int given, int expected)
    {
        var cut = Render(p => p.Add(c => c.Separator, "").Add(c => c.Repeat, given), text: "x");
        Assert.Equal(expected, Run(cut).Length);
    }

    [Fact]
    public void Before_The_Measurement_Arrives_Animation_Is_Not_Drawn()
    {
        var cut = Render(p => p.Add(c => c.Animated, true), period: 0);
        Assert.Empty(cut.FindAll("animate"));
        Assert.Equal("true", cut.Find(".lumeo-text-path").GetAttribute("data-animated"));
    }

    [Fact]
    public void A_Measured_Period_Drives_The_Seamless_Loop_Forward()
    {
        var cut = Render(p => p.Add(c => c.Animated, true).Add(c => c.DurationSeconds, 20).Add(c => c.Separator, ""), period: 0.25, text: "x");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("animate")));
        var anim = cut.Find("animate");
        Assert.Equal("startOffset", anim.GetAttribute("attributeName"));
        Assert.Equal("-25%", anim.GetAttribute("from"));
        Assert.Equal("0%", anim.GetAttribute("to"));
        Assert.Equal("5s", anim.GetAttribute("dur")); // 20 s per path length x 0.25 of it per period
        Assert.Equal("indefinite", anim.GetAttribute("repeatCount"));
        // enough copies to cover the path plus one period: ceil(1.25 / 0.25) + 1
        Assert.Equal(6, Run(cut).Length);
    }

    [Fact]
    public void Reverse_Swaps_The_Ends_And_No_Loop_Freezes()
    {
        var cut = Render(p => p
            .Add(c => c.Animated, true)
            .Add(c => c.Direction, Lumeo.TextPath.TextPathDirection.Reverse)
            .Add(c => c.Loop, false)
            .Add(c => c.StartOffset, 10), period: 0.5);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("animate")));
        var anim = cut.Find("animate");
        Assert.Equal("10%", anim.GetAttribute("from"));
        Assert.Equal("-40%", anim.GetAttribute("to"));
        Assert.Equal("1", anim.GetAttribute("repeatCount"));
        Assert.Equal("freeze", anim.GetAttribute("fill"));
    }

    [Fact]
    public void Fill_Spreads_Copies_Over_The_Whole_Path_Even_When_Static()
    {
        var cut = Render(p => p.Add(c => c.Fill, true).Add(c => c.Separator, ""), period: 0.2, text: "x");
        cut.WaitForAssertion(() => Assert.Equal(6, Run(cut).Length)); // ceil(1 / 0.2) + 1
        Assert.Empty(cut.FindAll("animate"));
    }

    [Fact]
    public void Duration_Is_Clamped()
    {
        var cut = Render(p => p.Add(c => c.Animated, true).Add(c => c.DurationSeconds, 0), period: 1);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("animate")));
        Assert.Equal("1s", cut.Find("animate").GetAttribute("dur"));
    }

    [Fact]
    public void Side_And_Offset_Move_The_Baseline()
    {
        Assert.Equal("0em", Render().Find("text.lumeo-text-path-text").GetAttribute("dy"));
        Assert.Equal("0.8em", Render(p => p.Add(c => c.Side, Lumeo.TextPath.TextPathSide.Below)).Find("text.lumeo-text-path-text").GetAttribute("dy"));
        Assert.Equal("-0.5em", Render(p => p.Add(c => c.Offset, 0.5)).Find("text.lumeo-text-path-text").GetAttribute("dy"));
    }

    [Fact]
    public void Font_Settings_Are_Clamped_And_Letter_Spacing_Is_Validated()
    {
        var cut = Render(p => p.Add(c => c.FontSize, 9999).Add(c => c.FontWeight, 5).Add(c => c.LetterSpacing, "0.1em"));
        var style = cut.Find("svg").GetAttribute("style")!;
        Assert.Contains("font-size: 200px", style);
        Assert.Contains("font-weight: 100", style);
        Assert.Contains("letter-spacing: 0.1em", style);

        var bad = Render(p => p.Add(c => c.LetterSpacing, "1em; background:url(x)"));
        Assert.Contains("letter-spacing: normal", bad.Find("svg").GetAttribute("style"));
    }

    [Fact]
    public void ShowPath_Draws_The_Line()
    {
        Assert.Empty(Render().FindAll("path.lumeo-text-path-track"));
        Assert.Single(Render(p => p.Add(c => c.ShowPath, true)).FindAll("path.lumeo-text-path-track"));
    }

    [Fact]
    public void Mount_Initialises_The_Module_With_Pause_Options()
    {
        Render(p => p.Add(c => c.Paused, true).Add(c => c.PauseOnHover, true));
        var init = _module.Invocations.First(i => i.Identifier == "init");
        var opts = (Dictionary<string, object?>)init.Arguments[2]!;
        Assert.Equal(true, opts["paused"]);
        Assert.Equal(true, opts["pauseOnHover"]);
    }

    [Fact]
    public void Toggling_Paused_Pushes_An_Update_And_Changing_Text_Remeasures()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Text, "Hello").Add(c => c.Paused, true));
        Assert.Contains(_module.Invocations, i => i.Identifier == "update");
        cut.Render(p => p.Add(c => c.Text, "Changed").Add(c => c.Paused, true));
        Assert.Contains(_module.Invocations, i => i.Identifier == "remeasure");
    }

    [Fact]
    public void Class_Style_And_Attributes_Pass_Through()
    {
        var cut = Render(p => p.Add(c => c.Class, "extra").AddUnmatched("style", "--lumeo-text-path-color: red").AddUnmatched("data-x", "1"));
        var root = cut.Find(".lumeo-text-path");
        Assert.Contains("extra", root.GetAttribute("class"));
        Assert.Equal("1", root.GetAttribute("data-x"));
        Assert.Contains("--lumeo-text-path-color: red", root.GetAttribute("style"));
    }

    [Fact]
    public async Task Disposing_Disposes_The_JS_Side()
    {
        Render();
        await _ctx.DisposeComponentsAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task Disposing_After_The_Circuit_Is_Gone_Does_Not_Throw()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        await _ctx.DisposeComponentsAsync();
        Assert.NotNull(cut);
    }
}
