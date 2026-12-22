using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.MoodSliderTests;

/// <summary>Face geometry (pure functions), levels, clamping, keyboard, controlled/uncontrolled, forged drag calls, disposal. Pointer dragging lives in mood-slider.js and is checked in a real browser.</summary>
public class MoodSliderTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/mood-slider.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public MoodSliderTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.MoodSlider> Render(Action<ComponentParameterCollectionBuilder<L.MoodSlider>>? p = null)
        => _ctx.Render<L.MoodSlider>(b => { b.Add(c => c.Question, "How was it?"); p?.Invoke(b); });

    private static AngleSharp.Dom.IElement Thumb(IRenderedComponent<L.MoodSlider> cut) => cut.Find("[role=slider]");

    // ---- emojis (#720) ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "\U0001F620")]
    [InlineData(50, "\U0001F610")]
    [InlineData(100, "\U0001F604")]
    public void Emoji_Face_Shows_The_Default_Emoji_Instead_Of_The_Drawing(int value, string expected)
    {
        var cut = Render(b => b.Add(c => c.Face, L.MoodSlider.MoodFaceStyle.Emoji).Add(c => c.Value, value));
        Assert.Equal(expected, cut.Find("[data-part=emoji-glyph]").TextContent);
        Assert.Equal("true", cut.Find("[data-part=emoji]").GetAttribute("aria-hidden"));
        Assert.Empty(cut.FindAll("[data-part=face]"));
    }

    [Fact]
    public void The_Drawn_Face_Stays_The_Default()
    {
        var cut = Render();
        Assert.NotNull(cut.Find("[data-part=face]"));
        Assert.Empty(cut.FindAll("[data-part=emoji]"));
    }

    [Fact]
    public void Level_Emojis_Win_And_Missing_Ones_Follow_The_Place_On_The_Scale()
    {
        var levels = L.MoodSlider.EmojisFor(new L.MoodSlider.MoodLevel[] { new(0, "a"), new(34, "b") { Emoji = "\U0001F525" }, new(67, "c") });
        Assert.Equal(new[] { "\U0001F620", "\U0001F525", "\U0001F604" }, levels.Select(l => l.Label));
        Assert.Equal(5, L.MoodSlider.EmojisFor(Array.Empty<L.MoodSlider.MoodLevel>()).Count);
    }

    // ---- face geometry -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(-20, 0)]
    [InlineData(0, 0)]
    [InlineData(49.5, 50)]
    [InlineData(100, 100)]
    [InlineData(1e9, 100)]
    [InlineData(double.NaN, 50)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(double.NegativeInfinity, 0)]
    public void Clamp_Rounds_And_Limits(double input, int expected) => Assert.Equal(expected, MoodFace.Clamp(input));

    [Fact]
    public void Track_Interpolates_Between_Stops_And_Holds_The_Ends()
    {
        var stops = new (double, double)[] { (0, 10), (.5, 20), (1, 0) };
        Assert.Equal(10, MoodFace.Track(-1, stops));
        Assert.Equal(15, MoodFace.Track(.25, stops), 6);
        Assert.Equal(20, MoodFace.Track(.5, stops), 6);
        Assert.Equal(10, MoodFace.Track(.75, stops), 6);
        Assert.Equal(0, MoodFace.Track(5, stops));
    }

    [Fact]
    public void Brows_Frown_At_The_Bottom_And_Lift_At_The_Top()
    {
        Assert.Equal("M50 70Q69 73 88 76", MoodFace.Brow(50, 88, 0)); // inner end lower than the outer end: angry
        Assert.Equal("M50 56Q69 48.5 88 55", MoodFace.Brow(50, 88, 1));
        Assert.Equal("M150 70Q131 73 112 76", MoodFace.Brow(150, 112, 0)); // mirrored for the other eye
    }

    [Fact]
    public void Mouth_Turns_From_A_Frown_To_A_Wide_Smile()
    {
        var low = MoodFace.MouthGeometry(0);
        var mid = MoodFace.MouthGeometry(.5);
        var high = MoodFace.MouthGeometry(1);
        Assert.True(low.Corner > mid.Corner && mid.Corner > high.Corner); // corners rise
        Assert.True(high.Half > mid.Half);
        Assert.True(high.Lower > mid.Lower); // the lower lip drops: an open smile
        Assert.Equal("M78 130Q100 130 122 130Q100 130 78 130Z", MoodFace.MouthPath(.5));
    }

    [Fact]
    public void Eyelids_Cover_The_Eye_When_Low_And_Open_When_High()
    {
        Assert.NotEqual(MoodFace.EyeLid(70, 0, 1), MoodFace.EyeLid(70, 1, 1));
        Assert.NotEqual(MoodFace.Eye(70, 0), MoodFace.Eye(70, 1));
        // at the top the lid edge is at the top of the eye; at the bottom it has sunk
        var lowEdge = LidEdge(MoodFace.EyeLid(70, 0, 1));
        var highEdge = LidEdge(MoodFace.EyeLid(70, 1, 1));
        Assert.True(lowEdge > highEdge);
        // lids slope towards the nose: with the nose on the right the right end is lower than the left end
        var p = MoodFace.EyeLid(70, 0, 1);
        Assert.Contains("L83 ", p);
        Assert.StartsWith("M57 ", p);
    }

    private static double LidEdge(string path)
    {
        // M xo top L xi top L xi innerY L xo outerY Z -> average of the two lower points
        var pts = path.TrimEnd('Z').Split('L').Select(s => s.TrimStart('M').Split(' ')).ToArray();
        return (double.Parse(pts[2][1], System.Globalization.CultureInfo.InvariantCulture) + double.Parse(pts[3][1], System.Globalization.CultureInfo.InvariantCulture)) / 2;
    }

    [Fact]
    public void Cheeks_Appear_Only_Near_The_Top()
    {
        Assert.Equal(0, MoodFace.CheekOpacityAt(0));
        Assert.Equal(0, MoodFace.CheekOpacityAt(.5));
        Assert.Equal(.8, MoodFace.CheekOpacityAt(1));
        Assert.True(MoodFace.CheekRadiusAt(1) > MoodFace.CheekRadiusAt(.2));
    }

    [Fact]
    public void Number_Format_Has_One_Decimal_And_No_Negative_Zero()
    {
        Assert.Equal("0", MoodFace.N(-0.04));
        Assert.Equal("1.3", MoodFace.N(1.25));
        Assert.Equal("12", MoodFace.N(12.0));
    }

    [Fact]
    public void Rendered_Face_Uses_The_Same_Geometry()
    {
        var cut = Render(p => p.Add(c => c.Value, 100));
        Assert.Equal(MoodFace.MouthPath(1), cut.Find("[data-face=mouth]").GetAttribute("d"));
        Assert.Equal(MoodFace.Brow(50, 88, 1), cut.Find("[data-face=brow-l]").GetAttribute("d"));
        Assert.Equal(MoodFace.Eye(130, 1), cut.Find("[data-face=eye-r]").GetAttribute("d"));
        Assert.Contains("--lumeo-mood-t:1;", cut.Find("[data-slot=mood-slider]").GetAttribute("style"));
    }

    // ---- markup, levels -----------------------------------------------------------------------------------------

    [Fact]
    public void The_Slider_Is_Labelled_By_The_Question_And_Starts_At_50()
    {
        var cut = Render(p => p.Add(c => c.Context, "Be honest."));
        var thumb = Thumb(cut);
        Assert.Equal("50", thumb.GetAttribute("aria-valuenow"));
        Assert.Equal("0", thumb.GetAttribute("aria-valuemin"));
        Assert.Equal("100", thumb.GetAttribute("aria-valuemax"));
        var q = cut.Find("[data-part=question]");
        Assert.Equal(q.Id, thumb.GetAttribute("aria-labelledby"));
        Assert.Equal("How was it?", q.TextContent);
        Assert.Equal(cut.Find("[data-part=context]").Id, thumb.GetAttribute("aria-describedby"));
        Assert.Equal("Okay, 50 out of 100", thumb.GetAttribute("aria-valuetext"));
        Assert.Equal("50/100", cut.Find("[data-part=value]").TextContent);
    }

    [Fact]
    public void Context_Is_Optional()
    {
        var cut = Render();
        Assert.Empty(cut.FindAll("[data-part=context]"));
        Assert.Null(Thumb(cut).GetAttribute("aria-describedby"));
    }

    [Theory]
    [InlineData(0, "Frustrated")]
    [InlineData(19, "Frustrated")]
    [InlineData(20, "Disappointed")]
    [InlineData(40, "Okay")]
    [InlineData(59, "Okay")]
    [InlineData(60, "Pleased")]
    [InlineData(80, "Delighted")]
    [InlineData(100, "Delighted")]
    public void Default_Levels_Pick_The_Label_By_Range(int value, string label)
    {
        var cut = Render(p => p.Add(c => c.Value, value));
        Assert.Equal(label, cut.Find("[data-part=label]").TextContent);
    }

    [Fact]
    public void The_Endpoint_Labels_Are_The_First_And_Last_Level()
    {
        var cut = Render();
        Assert.Equal("Frustrated", cut.Find("[data-part=end-low]").TextContent);
        Assert.Equal("Delighted", cut.Find("[data-part=end-high]").TextContent);
    }

    [Fact]
    public void Custom_Levels_Are_Sorted_And_Used_Even_When_Given_Out_Of_Order()
    {
        var levels = new[] { new L.MoodSlider.MoodLevel(50, "Good"), new L.MoodSlider.MoodLevel(0, "Bad") };
        var cut = Render(p => p.Add(c => c.Levels, levels).Add(c => c.Value, 70));
        Assert.Equal("Good", cut.Find("[data-part=label]").TextContent);
        Assert.Equal("Bad", cut.Find("[data-part=end-low]").TextContent);
        Assert.Equal("Good", cut.Find("[data-part=end-high]").TextContent);
    }

    [Fact]
    public void A_Value_Below_Every_Start_Uses_The_First_Level_And_Empty_Levels_Show_No_Label()
    {
        Assert.Equal("Low", L.MoodSlider.LabelFor(L.MoodSlider.SortLevels(new L.MoodSlider.MoodLevel?[] { new(30, "Low") }), 5));
        Assert.Equal(string.Empty, L.MoodSlider.LabelFor(Array.Empty<L.MoodSlider.MoodLevel>(), 5));
        var cut = Render(p => p.Add(c => c.Levels, Array.Empty<L.MoodSlider.MoodLevel>()));
        Assert.Empty(cut.FindAll("[data-part=label]"));
        Assert.Equal("50", Thumb(cut).GetAttribute("aria-valuetext"));
    }

    [Fact]
    public void Null_Level_Entries_Are_Ignored()
    {
        var cut = Render(p => p.Add(c => c.Levels, new L.MoodSlider.MoodLevel?[] { null, new(0, "Only") }!));
        Assert.Equal("Only", cut.Find("[data-part=label]").TextContent);
    }

    // ---- value ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(150, 100)]
    [InlineData(-5, 0)]
    public void The_Controlled_Value_Is_Clamped(int input, int expected)
        => Assert.Equal(expected.ToString(), Thumb(Render(p => p.Add(c => c.Value, input))).GetAttribute("aria-valuenow"));

    [Theory]
    [InlineData(250, "100")]
    [InlineData(-9, "0")]
    [InlineData(20, "20")]
    public void DefaultValue_Seeds_The_Uncontrolled_Value_And_Is_Clamped(int def, string expected)
        => Assert.Equal(expected, Thumb(Render(p => p.Add(c => c.DefaultValue, def))).GetAttribute("aria-valuenow"));

    // ---- keyboard ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ArrowRight", false, 51)]
    [InlineData("ArrowUp", false, 51)]
    [InlineData("ArrowLeft", false, 49)]
    [InlineData("ArrowDown", false, 49)]
    [InlineData("ArrowRight", true, 60)]
    [InlineData("ArrowLeft", true, 40)]
    [InlineData("PageUp", false, 60)]
    [InlineData("PageDown", false, 40)]
    [InlineData("Home", false, 0)]
    [InlineData("End", false, 100)]
    public void Keys_Change_The_Value_And_Raise_ValueChanged(string key, bool shift, int expected)
    {
        int? seen = null;
        var cut = Render(p => p.Add(c => c.ValueChanged, EventCallback.Factory.Create<int?>(this, v => seen = v)));
        Thumb(cut).KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift });
        Assert.Equal(expected, seen);
        Assert.Equal(expected.ToString(), Thumb(cut).GetAttribute("aria-valuenow"));
        Assert.Equal($"{expected}/100", cut.Find("[data-part=value]").TextContent);
    }

    [Fact]
    public void Other_Keys_And_Values_At_The_Limits_Do_Not_Raise_ValueChanged()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.DefaultValue, 100).Add(c => c.ValueChanged, EventCallback.Factory.Create<int?>(this, _ => calls++)));
        Thumb(cut).KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        Thumb(cut).KeyDown(new KeyboardEventArgs { Key = "End" });
        Thumb(cut).KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("ArrowRight", 100, 100)]
    [InlineData("ArrowLeft", 3, 2)]
    [InlineData("PageDown", 4, 0)]
    public void StepFor_Clamps(string key, int current, int expected) => Assert.Equal(expected, L.MoodSlider.StepFor(key, false, current));

    [Fact]
    public void Uncontrolled_Value_Survives_A_Parent_Re_Render()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, 30));
        Thumb(cut).KeyDown(new KeyboardEventArgs { Key = "End" });
        cut.Render(); // same parameters again
        cut.Render(p => p.Add(c => c.Question, "Another question?").Add(c => c.DefaultValue, 30));
        Assert.Equal("100", Thumb(cut).GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void A_Controlled_Value_Follows_The_Parent()
    {
        var cut = Render(p => p.Add(c => c.Value, 10));
        cut.Render(p => p.Add(c => c.Value, 90));
        Assert.Equal("90", Thumb(cut).GetAttribute("aria-valuenow"));
        Assert.Equal("Delighted", cut.Find("[data-part=label]").TextContent);
    }

    // ---- JS contract, forged calls, disposal ---------------------------------------------------------------------

    [Fact]
    public void Init_Receives_The_Sorted_Levels_And_The_Value_Text_Template()
    {
        Render();
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        var opts = Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
        var levels = Assert.IsAssignableFrom<IEnumerable<Dictionary<string, object?>>>(opts["levels"]).ToArray();
        Assert.Equal(5, levels.Length);
        Assert.Equal(80, levels[^1]["from"]);
        Assert.Equal("{0}, {1} out of 100", opts["valueText"]);
    }

    [Fact]
    public async Task Changed_Levels_Are_Sent_To_The_Module_Once()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Levels, new[] { new L.MoodSlider.MoodLevel(0, "A") }));
        cut.Render(p => p.Add(c => c.Levels, new[] { new L.MoodSlider.MoodLevel(0, "A") }));
        await Task.Yield();
        Assert.Single(_module.Invocations, i => i.Identifier == "configure");
    }

    [Theory]
    [InlineData(500, 100)]
    [InlineData(-40, 0)]
    [InlineData(37, 37)]
    public async Task A_Forged_Drag_Value_Is_Clamped(int sent, int expected)
    {
        int? seen = null;
        var cut = Render(p => p.Add(c => c.ValueChanged, EventCallback.Factory.Create<int?>(this, v => seen = v)));
        await cut.InvokeAsync(() => cut.Instance.NotifyDrag(sent, true));
        Assert.Equal(expected, seen);
        Assert.Equal(expected.ToString(), Thumb(cut).GetAttribute("aria-valuenow"));
    }

    [Fact]
    public async Task A_Forged_Drag_Is_Ignored_After_Dispose()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.ValueChanged, EventCallback.Factory.Create<int?>(this, _ => calls++)));
        await cut.Instance.DisposeAsync();
        await cut.Instance.NotifyDrag(80, true);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Dispose_Releases_The_Element_Once()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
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
        var cut = Render(p => p.Add(c => c.Class, "w-80").AddUnmatched("style", "--lumeo-mood-slider-high: red").AddUnmatched("data-x", "1"));
        var root = cut.Find("[data-slot=mood-slider]");
        Assert.Contains("lumeo-mood-slider", root.ClassName);
        Assert.Contains("w-80", root.ClassName);
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-mood-t:0.5;", style);
        Assert.Contains("--lumeo-mood-slider-high: red", style);
        Assert.Equal("1", root.GetAttribute("data-x"));
    }
}
