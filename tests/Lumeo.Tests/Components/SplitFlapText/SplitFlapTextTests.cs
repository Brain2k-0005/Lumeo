using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.SplitFlapTextTests;

/// <summary>
/// The flip sequencing lives in split-flap-text.js and is checked in a real browser; here the .NET side is covered: grid layout
/// (pad, truncate, align, rows), markup, accessibility, the options bag, callbacks and disposal.
/// </summary>
public class SplitFlapTextTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/split-flap-text.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public SplitFlapTextTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.SplitFlapText> Render(Action<ComponentParameterCollectionBuilder<L.SplitFlapText>>? p = null)
        => _ctx.Render<L.SplitFlapText>(b => p?.Invoke(b));

    private IDictionary<string, object?> InitOptions()
    {
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        return Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
    }

    // ---- layout ------------------------------------------------------------------

    [Fact]
    public void Layout_Pads_Short_Lines_And_Truncates_Long_Ones()
    {
        Assert.Equal("AB   ", L.SplitFlapText.Layout("AB", 5, 1, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
        Assert.Equal("ABCDE", L.SplitFlapText.Layout("ABCDEFG", 5, 1, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
    }

    [Theory]
    [InlineData(L.SplitFlapText.SplitFlapAlign.Left, "AB   ")]
    [InlineData(L.SplitFlapText.SplitFlapAlign.Center, " AB  ")]
    [InlineData(L.SplitFlapText.SplitFlapAlign.Right, "   AB")]
    public void Layout_Aligns_Short_Lines(L.SplitFlapText.SplitFlapAlign align, string expected)
        => Assert.Equal(expected, L.SplitFlapText.Layout("AB", 5, 1, align, L.SplitFlapText.DefaultCharacters));

    [Fact]
    public void Layout_Splits_New_Lines_Into_Rows_Cuts_Extra_Rows_And_Blanks_Missing_Ones()
    {
        Assert.Equal("AB" + "CD", L.SplitFlapText.Layout("AB\nCD", 2, 2, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
        Assert.Equal("AB", L.SplitFlapText.Layout("AB\nCD", 2, 1, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
        Assert.Equal("AB  ", L.SplitFlapText.Layout("AB", 2, 2, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
    }

    [Fact]
    public void Layout_Switches_Case_To_The_One_On_The_Drum_And_Blanks_Control_Characters()
    {
        Assert.Equal("HI", L.SplitFlapText.Layout("hi", 2, 1, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
        Assert.Equal("hi", L.SplitFlapText.Layout("HI", 2, 1, L.SplitFlapText.SplitFlapAlign.Left, " abc..hi"));
        Assert.Equal("A B", L.SplitFlapText.Layout("A\tB", 3, 1, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
    }

    [Fact]
    public void Layout_Of_An_Empty_Grid_Is_Empty()
    {
        Assert.Equal(string.Empty, L.SplitFlapText.Layout("AB", 0, 1, L.SplitFlapText.SplitFlapAlign.Left, L.SplitFlapText.DefaultCharacters));
    }

    [Fact]
    public void Dimensions_Fit_The_Longest_Line_And_Most_Lines_And_Are_Clamped()
    {
        Assert.Equal((5, 2), L.SplitFlapText.Dimensions(new[] { "AB", "ABCDE\nXY" }, 0, 0));
        Assert.Equal((8, 3), L.SplitFlapText.Dimensions(new[] { "AB" }, 8, 3));
        Assert.Equal((L.SplitFlapText.MaxColumns, L.SplitFlapText.MaxRows), L.SplitFlapText.Dimensions(new[] { "AB" }, 9999, 9999));
        Assert.Equal((1, 1), L.SplitFlapText.Dimensions(new[] { "" }, 0, 0));
        Assert.Equal((0, 0), L.SplitFlapText.Dimensions(Array.Empty<string>(), 0, 0));
    }

    // ---- markup ------------------------------------------------------------------

    [Fact]
    public void Without_Text_Or_Phrases_It_Renders_An_Empty_Board_And_Starts_No_Script()
    {
        var cut = Render();
        Assert.Empty(cut.FindAll(".lumeo-sf-cell"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Renders_One_Empty_Shell_Per_Tile_And_Hides_The_Board_From_Assistive_Technology()
    {
        var cut = Render(p => p.Add(c => c.Text, "AB\nCDE"));
        Assert.Equal(6, cut.FindAll(".lumeo-sf-cell").Count);
        Assert.Equal(2, cut.FindAll(".lumeo-split-flap-row").Count);
        Assert.Equal("true", cut.Find(".lumeo-split-flap-board").GetAttribute("aria-hidden"));
        Assert.All(cut.FindAll(".lumeo-sf-cell"), c => Assert.Equal(string.Empty, c.TextContent));
    }

    [Fact]
    public void The_Phrase_Is_Exposed_Once_As_Text_And_Announce_Switches_The_Live_Region_On()
    {
        var quiet = Render(p => p.Add(c => c.Text, "NOW BOARDING"));
        var sr = quiet.Find(".lumeo-split-flap-sr");
        Assert.Equal("NOW BOARDING", sr.TextContent);
        Assert.Equal("off", sr.GetAttribute("aria-live"));

        var loud = Render(p => p.Add(c => c.Text, "NOW BOARDING").Add(c => c.Announce, true));
        Assert.Equal("polite", loud.Find(".lumeo-split-flap-sr").GetAttribute("aria-live"));
    }

    [Fact]
    public void Text_Takes_Precedence_Over_Phrases()
    {
        var cut = Render(p => p.Add(c => c.Text, "ONE").Add(c => c.Phrases, new[] { "A", "B", "C", "D" }));
        Assert.Equal("ONE", cut.Find(".lumeo-split-flap-sr").TextContent);
        Assert.Equal(3, cut.FindAll(".lumeo-sf-cell").Count);
    }

    [Fact]
    public void Columns_And_Rows_Override_The_Fitted_Size()
    {
        var cut = Render(p => p.Add(c => c.Text, "AB").Add(c => c.Columns, 6).Add(c => c.Rows, 2));
        Assert.Equal(12, cut.FindAll(".lumeo-sf-cell").Count);
    }

    [Fact]
    public void Tile_Style_Is_Reflected_On_The_Root()
    {
        Assert.Equal("board", Render(p => p.Add(c => c.Text, "A")).Find("[data-slot='split-flap-text']").GetAttribute("data-tile-style"));
        Assert.Equal("minimal", Render(p => p.Add(c => c.Text, "A").Add(c => c.TileStyle, L.SplitFlapText.SplitFlapStyle.Minimal)).Find("[data-slot='split-flap-text']").GetAttribute("data-tile-style"));
    }

    [Fact]
    public void A_Caller_Style_Is_Merged_With_The_Component_Variables_And_Class_Is_Kept()
    {
        var cut = Render(p => p.Add(c => c.Text, "A").Add(c => c.Class, "mine")
            .AddUnmatched("style", "--lumeo-split-flap-surface: red").AddUnmatched("data-x", "1"));
        var root = cut.Find("[data-slot='split-flap-text']");
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-split-flap-size:52px", style);
        Assert.Contains("--lumeo-split-flap-surface: red", style);
        Assert.Contains("mine", root.GetAttribute("class"));
        Assert.Equal("1", root.GetAttribute("data-x"));
    }

    [Fact]
    public void Size_Parameters_Are_Clamped_Into_The_Style()
    {
        var cut = Render(p => p.Add(c => c.Text, "A").Add(c => c.FontSize, 5000).Add(c => c.Gap, -4).Add(c => c.Radius, 999).Add(c => c.Depth, 7).Add(c => c.Glare, double.NaN));
        var style = cut.Find("[data-slot='split-flap-text']").GetAttribute("style")!;
        Assert.Contains("--lumeo-split-flap-size:400px", style);
        Assert.Contains("--lumeo-split-flap-gap:0px", style);
        Assert.Contains("--lumeo-split-flap-tile-radius:64px", style);
        Assert.Contains("--lumeo-split-flap-depth:1;", style);
        Assert.Contains("--lumeo-split-flap-glare:0;", style);
    }

    // ---- script contract -------------------------------------------------------

    [Fact]
    public void Init_Gets_The_Padded_Frames_And_Clamped_Options()
    {
        Render(p => p.Add(c => c.Phrases, new[] { "ab", "cde" }).Add(c => c.FlipDuration, -5).Add(c => c.FlipsPerChar, 999)
            .Add(c => c.Stagger, 99999).Add(c => c.Interval, 1).Add(c => c.Order, L.SplitFlapText.SplitFlapOrder.Center));
        var o = InitOptions();
        Assert.Equal(new[] { "AB ", "CDE" }, Assert.IsType<string[]>(o["frames"]));
        Assert.Equal(3, o["cols"]);
        Assert.Equal(1, o["rows"]);
        Assert.Equal(20, o["flip"]);
        Assert.Equal(60, o["flips"]);
        Assert.Equal(1000, o["stagger"]);
        Assert.Equal(200, o["interval"]);
        Assert.Equal("center", o["order"]);
        Assert.Equal(L.SplitFlapText.DefaultCharacters, o["drum"]);
    }

    [Fact]
    public void A_Custom_Drum_Reaches_The_Script()
    {
        Render(p => p.Add(c => c.Text, "12").Add(c => c.Characters, L.SplitFlapText.NumericCharacters));
        Assert.Equal(L.SplitFlapText.NumericCharacters, InitOptions()["drum"]);
    }

    [Fact]
    public void More_Than_The_Maximum_Number_Of_Phrases_Is_Cut()
    {
        Render(p => p.Add(c => c.Phrases, Enumerable.Range(0, 500).Select(i => "P" + i).ToList()));
        Assert.Equal(L.SplitFlapText.MaxPhrases, Assert.IsType<string[]>(InitOptions()["frames"]).Length);
    }

    [Fact]
    public void A_Changed_Phrase_Reconfigures_The_Script_And_An_Unchanged_Render_Does_Not()
    {
        var cut = Render(p => p.Add(c => c.Text, "ONE"));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render();
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Text, "TWO"));
        Assert.Single(_module.Invocations, i => i.Identifier == "configure");
    }

    // ---- callbacks ---------------------------------------------------------------

    [Fact]
    public async Task NotifyPhrase_Raises_OnPhraseChange_And_Updates_The_Spoken_Text()
    {
        var seen = new List<string>();
        var cut = Render(p => p.Add(c => c.Phrases, new[] { "ONE", "TWO\nLINES" })
            .Add(c => c.OnPhraseChanged, EventCallback.Factory.Create<string>(this, s => seen.Add(s))));
        await cut.InvokeAsync(() => cut.Instance.NotifyPhrase(1));
        await cut.InvokeAsync(() => cut.Instance.NotifyPhrase(9));       // out of range: ignored
        await cut.InvokeAsync(() => cut.Instance.NotifyPhrase(-1));
        Assert.Equal(new[] { "TWO\nLINES" }, seen);
        Assert.Equal("TWO LINES", cut.Find(".lumeo-split-flap-sr").TextContent);
    }

    // ---- disposal ----------------------------------------------------------------

    [Fact]
    public async Task Dispose_Releases_The_Element_Once()
    {
        var cut = Render(p => p.Add(c => c.Text, "A"));
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task Dispose_Of_An_Empty_Board_Does_Not_Touch_The_Module()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render(p => p.Add(c => c.Text, "A"));
        Assert.Null(await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask()));
    }

    [Fact]
    public async Task Callbacks_After_Dispose_Are_Ignored()
    {
        var hits = 0;
        var cut = Render(p => p.Add(c => c.Text, "A").Add(c => c.OnPhraseChanged, EventCallback.Factory.Create<string>(this, _ => hits++)));
        await cut.Instance.DisposeAsync();
        await cut.InvokeAsync(() => cut.Instance.NotifyPhrase(0));
        Assert.Equal(0, hits);
    }
}
