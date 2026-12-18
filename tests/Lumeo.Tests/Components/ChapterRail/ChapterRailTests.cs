using System.Globalization;
using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.ChapterRailTests;

public class ChapterRailTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    private static readonly Lumeo.ChapterRail.Chapter[] Three =
    {
        new("Intro", 0, "intro.jpg"),
        new("Middle", 60, "middle.jpg"),
        new("Outro", 180),
    };

    public ChapterRailTests()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        _ctx.AddLumeoServices();
        var v = typeof(ComponentInteropService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(ComponentInteropService).Assembly.GetName().Version?.ToString() ?? "0";
        _module = _ctx.JSInterop.SetupModule($"./_content/Lumeo/js/chapter-rail.js?v={v}");
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.ChapterRail> Render(Action<ComponentParameterCollectionBuilder<Lumeo.ChapterRail>>? more = null) =>
        _ctx.Render<Lumeo.ChapterRail>(p => more?.Invoke(p));

    private static string Bar(IRenderedComponent<Lumeo.ChapterRail> cut, string attr) =>
        cut.Find("[data-cr-bar]").GetAttribute(attr)!;

    private static Task Press(IRenderedComponent<Lumeo.ChapterRail> cut, string key) =>
        cut.Find("[data-cr-bar]").KeyDownAsync(new KeyboardEventArgs { Key = key });

    private static EventCallback<double> Cb(object receiver, Action<double> a) => EventCallback.Factory.Create<double>(receiver, a);

    // --- rendering ---------------------------------------------------------------------------

    [Fact]
    public void Renders_A_Slider_With_Localised_Name_And_Range()
    {
        var cut = Render();
        var bar = cut.Find("[data-cr-bar]");
        Assert.Equal("slider", bar.GetAttribute("role"));
        Assert.Equal("Playback position", bar.GetAttribute("aria-label"));
        Assert.Equal("0", bar.GetAttribute("aria-valuemin"));
        Assert.Equal("240", bar.GetAttribute("aria-valuemax"));
        Assert.Equal("0", bar.GetAttribute("aria-valuenow"));
        Assert.Equal("0", bar.GetAttribute("tabindex"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(p => p.Add(c => c.AriaLabel, "Seek"));
        Assert.Equal("Seek", Bar(cut, "aria-label"));
    }

    [Fact]
    public void ValueText_Names_Time_Duration_And_Chapter()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.DefaultValue, 83));
        Assert.Equal("1:23 of 4:00, Chapter: Middle", Bar(cut, "aria-valuetext"));
    }

    [Fact]
    public void ValueText_Without_A_Chapter_Omits_It()
    {
        Assert.Equal("1:23 of 4:00", Bar(Render(p => p.Add(c => c.DefaultValue, 83)), "aria-valuetext"));
        // Before the first chapter starts there is none either.
        var late = new[] { new Lumeo.ChapterRail.Chapter("Late", 100) };
        Assert.Equal("0:30 of 4:00", Bar(Render(p => p.Add(c => c.Chapters, late).Add(c => c.DefaultValue, 30)), "aria-valuetext"));
    }

    [Fact]
    public void ValueText_Uses_The_German_Template()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.DefaultValue, 83));
        Assert.Equal("1:23 von 4:00, Kapitel: Middle", Bar(cut, "aria-valuetext"));
        Assert.Equal("Wiedergabeposition", Bar(cut, "aria-label"));
    }

    [Fact]
    public void Default_Is_An_Empty_Rail_With_One_Unnamed_Segment()
    {
        var cut = Render();
        Assert.Single(cut.FindAll("[data-cr-seg]"));
        Assert.Equal("[]", cut.Find("[data-slot='chapter-rail']").GetAttribute("data-chapters"));
        Assert.Equal(string.Empty, cut.Find("[data-cr-title]").TextContent);
    }

    [Fact]
    public void Each_Chapter_Gets_A_Segment_Sized_By_Its_Length()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three));
        var segs = cut.FindAll("[data-cr-seg]");
        Assert.Equal(3, segs.Count);
        Assert.Contains("left:0%;width:25%", segs[0].GetAttribute("style"));
        Assert.Contains("left:25%;width:50%", segs[1].GetAttribute("style"));
        Assert.Contains("left:75%;width:25%", segs[2].GetAttribute("style"));
        Assert.Contains("--lumeo-cr-s:0.25;--lumeo-cr-l:0.5", segs[1].GetAttribute("style"));
    }

    [Fact]
    public void A_Gap_Before_The_First_Chapter_Gets_An_Unnamed_Segment()
    {
        var cut = Render(p => p.Add(c => c.Chapters, new[] { new Lumeo.ChapterRail.Chapter("A", 60) }));
        var segs = cut.FindAll("[data-cr-seg]");
        Assert.Equal(2, segs.Count);
        Assert.Contains("left:0%;width:25%", segs[0].GetAttribute("style"));
    }

    [Fact]
    public void Unordered_Duplicate_And_Out_Of_Range_Chapters_Are_Cleaned_Up()
    {
        var messy = new Lumeo.ChapterRail.Chapter[]
        {
            new("B", 100), new("A", 0), new("Dup", 100), new("Negative", -5), new("Past", 240), new("Way past", 9999), new("NaN", double.NaN),
        };
        var cut = Render(p => p.Add(c => c.Chapters, messy));
        Assert.Equal(2, cut.FindAll("[data-cr-seg]").Count);
        var json = cut.Find("[data-slot='chapter-rail']").GetAttribute("data-chapters")!;
        Assert.Contains("\"A\"", json);
        Assert.Contains("\"B\"", json);
        Assert.DoesNotContain("Dup", json);
        Assert.DoesNotContain("Past", json);
    }

    [Fact]
    public void Chapters_Are_Capped()
    {
        var many = Enumerable.Range(0, 5000).Select(i => new Lumeo.ChapterRail.Chapter("c" + i, i * 0.01)).ToArray();
        var cut = Render(p => p.Add(c => c.Chapters, many).Add(c => c.Duration, 100));
        Assert.Equal(ChapterRailMath.MaxChapters, cut.FindAll("[data-cr-seg]").Count);
    }

    [Fact]
    public void Chapter_Data_Reaches_The_Script_As_Json_With_Escaping()
    {
        var cut = Render(p => p.Add(c => c.Chapters, new[] { new Lumeo.ChapterRail.Chapter("Q\"uote <b>", 0, "a b.jpg") }));
        var json = cut.Find("[data-slot='chapter-rail']").GetAttribute("data-chapters")!;
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var entry = doc.RootElement[0];
        Assert.Equal(0, entry[0].GetDouble());
        Assert.Equal("Q\"uote <b>", entry[1].GetString());
        Assert.Equal("a b.jpg", entry[2].GetString());
    }

    [Fact]
    public void Header_Shows_Chapter_Title_And_Times_And_Can_Be_Hidden()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.DefaultValue, 83));
        Assert.Equal("Middle", cut.Find("[data-cr-title]").TextContent);
        Assert.Equal("1:23", cut.Find("[data-cr-elapsed]").TextContent);
        Assert.Contains("4:00", cut.Find(".lumeo-chapter-rail-time").TextContent);
        Assert.Empty(Render(p => p.Add(c => c.ShowTime, false)).FindAll(".lumeo-chapter-rail-head"));
    }

    [Fact]
    public void Hour_Long_Timelines_Use_Hour_Format()
    {
        var cut = Render(p => p.Add(c => c.Duration, 3725).Add(c => c.DefaultValue, 3661));
        Assert.Equal("1:01:01 of 1:02:05", Bar(cut, "aria-valuetext"));
    }

    [Fact]
    public void Preview_Card_Exists_Only_When_Enabled()
    {
        Assert.NotEmpty(Render().FindAll("[data-cr-preview]"));
        Assert.Empty(Render(p => p.Add(c => c.ShowPreview, false)).FindAll("[data-cr-preview]"));
        Assert.Equal("true", Render().Find("[data-slot='chapter-rail']").GetAttribute("data-preview"));
    }

    [Fact]
    public void Preview_Card_Is_Hidden_From_Assistive_Technology_And_Starts_Hidden()
    {
        var card = Render().Find("[data-cr-preview]");
        Assert.Equal("true", card.GetAttribute("aria-hidden"));
        Assert.True(card.HasAttribute("hidden"));
    }

    [Fact]
    public void Parameters_Become_Css_Variables_And_Data_Attributes()
    {
        var cut = Render(p => p.Add(c => c.Height, 9).Add(c => c.Gap, 6).Add(c => c.ThumbSize, 20).Add(c => c.PreviewWidth, 200)
            .Add(c => c.Step, 5).Add(c => c.Snap, false).Add(c => c.DefaultValue, 60));
        var root = cut.Find("[data-slot='chapter-rail']");
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-cr-h:9px", style);
        Assert.Contains("--lumeo-cr-gap:6px", style);
        Assert.Contains("--lumeo-cr-thumb:20px", style);
        Assert.Contains("--lumeo-cr-pw:200px", style);
        Assert.Contains("--lumeo-cr-pos:0.25", style);
        Assert.Equal("5", root.GetAttribute("data-step"));
        Assert.Equal("false", root.GetAttribute("data-snap"));
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Reach_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Class, "my-rail").AddUnmatched("data-testid", "r1"));
        var root = cut.Find("[data-slot='chapter-rail']");
        Assert.Contains("my-rail", root.ClassName);
        Assert.Equal("r1", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void A_Style_Attribute_Adds_To_The_Geometry_Variables_Instead_Of_Replacing_Them()
    {
        var cut = Render(p => p.AddUnmatched("style", "--lumeo-chapter-rail-accent: red"));
        var style = cut.Find("[data-slot='chapter-rail']").GetAttribute("style")!;
        Assert.Contains("--lumeo-cr-h:7px", style);
        Assert.Contains("--lumeo-cr-pos:0", style);
        Assert.Contains("--lumeo-chapter-rail-accent: red", style);
    }

    // --- value handling ---------------------------------------------------------------------

    [Fact]
    public void DefaultValue_Seeds_And_Value_Wins()
    {
        Assert.Equal("53", Bar(Render(p => p.Add(c => c.DefaultValue, 53)), "aria-valuenow"));
        Assert.Equal("100", Bar(Render(p => p.Add(c => c.DefaultValue, 53).Add(c => c.Value, 100)), "aria-valuenow"));
    }

    [Fact]
    public void Values_Are_Clamped_To_The_Timeline()
    {
        Assert.Equal("240", Bar(Render(p => p.Add(c => c.Value, 9999)), "aria-valuenow"));
        Assert.Equal("0", Bar(Render(p => p.Add(c => c.Value, -3)), "aria-valuenow"));
        Assert.Equal("0", Bar(Render(p => p.Add(c => c.Value, double.NaN)), "aria-valuenow"));
    }

    [Fact]
    public void Shrinking_Duration_Pulls_The_Value_In()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, 200));
        cut.Render(p => p.Add(c => c.Duration, 100));
        Assert.Equal("100", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public void Zero_Or_Invalid_Duration_Renders_Safely()
    {
        foreach (var d in new[] { 0.0, -1, double.NaN, double.PositiveInfinity })
        {
            var cut = Render(p => p.Add(c => c.Duration, d).Add(c => c.Chapters, Three));
            Assert.Equal("0", Bar(cut, "aria-valuenow"));
            Assert.Empty(cut.FindAll("[data-cr-seg]"));
        }
    }

    [Fact]
    public void A_New_Parent_Value_Moves_The_Playhead()
    {
        var cut = Render(p => p.Add(c => c.Value, 10));
        cut.Render(p => p.Add(c => c.Value, 120));
        Assert.Equal("120", Bar(cut, "aria-valuenow"));
        Assert.Contains("--lumeo-cr-pos:0.5", cut.Find("[data-slot='chapter-rail']").GetAttribute("style"));
    }

    // --- keyboard ----------------------------------------------------------------------------

    [Fact]
    public async Task Arrows_Seek_By_Step_And_Fire_All_Callbacks()
    {
        var change = new List<double>();
        var commit = new List<double>();
        var bound = new List<double?>();
        var cut = Render(p => p
            .Add(c => c.DefaultValue, 53)
            .Add(c => c.OnChange, Cb(this, change.Add))
            .Add(c => c.OnCommit, Cb(this, commit.Add))
            .Add(c => c.ValueChanged, EventCallback.Factory.Create<double?>(this, v => bound.Add(v))));

        await Press(cut, "ArrowRight");
        await Press(cut, "ArrowRight");
        await Press(cut, "ArrowLeft");

        Assert.Equal("54", Bar(cut, "aria-valuenow"));
        Assert.Equal(new[] { 54.0, 55, 54 }, change);
        Assert.Equal(new[] { 54.0, 55, 54 }, commit);
        Assert.Equal(new double?[] { 54, 55, 54 }, bound);
    }

    [Fact]
    public async Task Custom_Step_And_Vertical_Arrows()
    {
        var cut = Render(p => p.Add(c => c.Step, 10).Add(c => c.DefaultValue, 100));
        await Press(cut, "ArrowUp");
        Assert.Equal("110", Bar(cut, "aria-valuenow"));
        await Press(cut, "ArrowDown");
        await Press(cut, "ArrowDown");
        Assert.Equal("90", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task Fractional_Steps_Do_Not_Drift()
    {
        var cut = Render(p => p.Add(c => c.Step, 0.1));
        for (var i = 0; i < 3; i++) await Press(cut, "ArrowRight");
        Assert.Equal("0.3", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task Home_End_And_The_Edges()
    {
        var cut = Render(p => p.Add(c => c.DefaultValue, 100));
        await Press(cut, "End");
        Assert.Equal("240", Bar(cut, "aria-valuenow"));
        await Press(cut, "ArrowRight");
        Assert.Equal("240", Bar(cut, "aria-valuenow"));
        await Press(cut, "Home");
        Assert.Equal("0", Bar(cut, "aria-valuenow"));
        await Press(cut, "ArrowLeft");
        Assert.Equal("0", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task PageDown_And_PageUp_Jump_Between_Chapter_Starts()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.DefaultValue, 10));
        await Press(cut, "PageDown");
        Assert.Equal("60", Bar(cut, "aria-valuenow"));
        await Press(cut, "PageDown");
        Assert.Equal("180", Bar(cut, "aria-valuenow"));
        await Press(cut, "PageDown");
        Assert.Equal("240", Bar(cut, "aria-valuenow"));
        await Press(cut, "PageUp");
        Assert.Equal("180", Bar(cut, "aria-valuenow"));
        await Press(cut, "PageUp");
        Assert.Equal("60", Bar(cut, "aria-valuenow"));
        await Press(cut, "PageUp");
        Assert.Equal("0", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task PageUp_From_Inside_A_Chapter_Goes_To_The_Previous_Start()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.DefaultValue, 100));
        await Press(cut, "PageUp");
        Assert.Equal("60", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task Unhandled_Keys_And_Disabled_Do_Nothing()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.DefaultValue, 50).Add(c => c.OnChange, Cb(this, _ => calls++)));
        await Press(cut, "a");
        await Press(cut, "Home"); // changes
        Assert.Equal(1, calls);

        var disabled = Render(p => p.Add(c => c.DefaultValue, 50).Add(c => c.Disabled, true).Add(c => c.OnChange, Cb(this, _ => calls++)));
        await Press(disabled, "ArrowRight");
        Assert.Equal(1, calls);
        Assert.Equal("50", Bar(disabled, "aria-valuenow"));
        Assert.Equal("-1", Bar(disabled, "tabindex"));
        Assert.Equal("true", Bar(disabled, "aria-disabled"));
    }

    [Fact]
    public async Task A_Key_That_Does_Not_Move_Raises_No_Callback()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnCommit, Cb(this, _ => calls++)));
        await Press(cut, "Home");
        await Press(cut, "ArrowLeft");
        Assert.Equal(0, calls);
    }

    // --- JS reports --------------------------------------------------------------------------

    [Fact]
    public async Task Drag_Report_Raises_Change_Without_Rendering_Then_Commit_Snaps_And_Renders()
    {
        var change = new List<double>();
        var commit = new List<double>();
        var cut = Render(p => p
            .Add(c => c.Chapters, Three)
            .Add(c => c.OnChange, Cb(this, change.Add))
            .Add(c => c.OnCommit, Cb(this, commit.Add)));
        var before = cut.Markup;

        // 1000 px wide: 59 s is 4.2 px from the chapter start at 60 s, so it snaps.
        await cut.InvokeAsync(() => cut.Instance.OnDragFromJs(59.0, 1000));
        Assert.Equal(new[] { 60.0 }, change);
        Assert.Empty(commit);
        Assert.Equal(before, cut.Markup);

        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs(59.0, 1000));
        Assert.Equal(new[] { 60.0 }, commit);
        Assert.Equal("60", Bar(cut, "aria-valuenow"));
        Assert.Equal("1:00 of 4:00, Chapter: Middle", Bar(cut, "aria-valuetext"));
    }

    [Fact]
    public async Task Commit_Rounds_To_The_Step_When_Nothing_Is_Near_A_Chapter()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.Step, 5));
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs(32.4, 1000));
        Assert.Equal("30", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task Snap_Off_Keeps_The_Position_Even_Next_To_A_Chapter()
    {
        var cut = Render(p => p.Add(c => c.Chapters, Three).Add(c => c.Snap, false));
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs(59.0, 1000));
        Assert.Equal("59", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task A_Parent_Value_During_A_Drag_Does_Not_Pull_The_Playhead_Back()
    {
        var cut = Render(p => p.Add(c => c.Value, 10));
        await cut.InvokeAsync(() => cut.Instance.OnDragFromJs(100, 1000));
        cut.Render(p => p.Add(c => c.Value, 10));
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs(100, 1000));
        Assert.Equal("100", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task Js_Reports_Are_Clamped()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs(9999, 1000));
        Assert.Equal("240", Bar(cut, "aria-valuenow"));
        await cut.InvokeAsync(() => cut.Instance.OnCommitFromJs(-50, 1000));
        Assert.Equal("0", Bar(cut, "aria-valuenow"));
    }

    [Fact]
    public async Task Disabled_Ignores_Drag_Reports()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.Disabled, true).Add(c => c.OnChange, Cb(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.OnDragFromJs(50, 1000));
        Assert.Equal(0, calls);
    }

    // --- lifecycle ---------------------------------------------------------------------------

    [Fact]
    public void Module_Is_Initialised_On_First_Render()
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "init"));
    }

    [Fact]
    public async Task Dispose_Tears_The_Script_Down_And_Late_Reports_Are_Ignored()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnChange, Cb(this, _ => calls++)));
        cut.WaitForAssertion(() => Assert.Contains(_module.Invocations, i => i.Identifier == "init"));
        var instance = cut.Instance;

        await instance.DisposeAsync();

        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        await instance.OnDragFromJs(50, 1000);
        await instance.OnCommitFromJs(50, 1000);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Dispose_Before_The_Module_Loaded_Does_Not_Throw()
    {
        var cut = _ctx.Render<Lumeo.ChapterRail>();
        await cut.Instance.DisposeAsync();
    }
}
