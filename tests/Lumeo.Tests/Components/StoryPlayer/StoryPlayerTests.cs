using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.StoryPlayerTests;

/// <summary>
/// The timing is a CSS animation and the gestures live in story-player.js (both checked in a real
/// browser). Here: markup, parameter clamping, navigation rules, callbacks, keyboard, the notifications
/// the JS module sends back, and disposal.
/// </summary>
public class StoryPlayerTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/story-player.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public StoryPlayerTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static List<L.StoryPlayer.StorySlide> Slides(int n) =>
        Enumerable.Range(0, n).Select(i => new L.StoryPlayer.StorySlide($"img/{i}.jpg", Title: $"Slide {i}")).ToList();

    private IRenderedComponent<L.StoryPlayer> Render(int slides = 3, Action<ComponentParameterCollectionBuilder<L.StoryPlayer>>? p = null)
        => _ctx.Render<L.StoryPlayer>(b =>
        {
            if (slides > 0) b.Add(c => c.Slides, Slides(slides));
            p?.Invoke(b);
        });

    private static IReadOnlyList<string?> States(IRenderedComponent<L.StoryPlayer> cut)
        => cut.FindAll(".lumeo-story-seg").Select(s => s.GetAttribute("data-state")).ToList();

    private static int Tick(IRenderedComponent<L.StoryPlayer> cut) => int.Parse(cut.Find(".lumeo-story-enter").GetAttribute("data-tick")!);

    // ---- markup ----------------------------------------------------------------

    [Fact]
    public void Without_Slides_It_Renders_An_Empty_Frame_And_Imports_Nothing()
    {
        var cut = Render(0);
        Assert.NotNull(cut.Find(".lumeo-story-empty"));
        Assert.Empty(cut.FindAll(".lumeo-story-seg"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Root_Is_A_Labelled_Region_And_The_Stage_Is_A_Focusable_Slide_Group()
    {
        var cut = Render(3);
        var root = cut.Find("[data-slot='story-player']");
        Assert.Equal("region", root.GetAttribute("role"));
        Assert.Equal("Story", root.GetAttribute("aria-label"));
        var stage = cut.Find(".lumeo-story-stage");
        Assert.Equal("0", stage.GetAttribute("tabindex"));
        Assert.Equal("Slide 1 of 3", stage.GetAttribute("aria-label"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(2, p => p.Add(c => c.AriaLabel, "Highlights"));
        Assert.Equal("Highlights", cut.Find("[data-slot='story-player']").GetAttribute("aria-label"));
    }

    [Fact]
    public void One_Segment_Per_Slide_With_The_First_Active()
    {
        var cut = Render(4);
        Assert.Equal(new[] { "active", "todo", "todo", "todo" }, States(cut));
        Assert.Equal("true", cut.Find(".lumeo-story-fill[data-state='active']").GetAttribute("data-run"));
    }

    [Fact]
    public void Slide_Count_Is_Capped()
    {
        var cut = Render(250);
        Assert.Equal(L.StoryPlayer.MaxSlides, cut.FindAll(".lumeo-story-seg").Count);
    }

    [Fact]
    public void Image_Caption_And_Alt_Render()
    {
        var cut = _ctx.Render<L.StoryPlayer>(b => b.Add(c => c.Slides, new List<L.StoryPlayer.StorySlide>
        {
            new("img/a.jpg", Title: "Dunes", Subtitle: "At dusk", Alt: "Orange dunes"),
        }));
        var img = cut.Find(".lumeo-story-enter img");
        Assert.Equal("img/a.jpg", img.GetAttribute("src"));
        Assert.Equal("Orange dunes", img.GetAttribute("alt"));
        Assert.Equal("Dunes", cut.Find(".lumeo-story-title").TextContent);
        Assert.Equal("At dusk", cut.Find(".lumeo-story-subtitle").TextContent);
    }

    [Fact]
    public void Content_Slides_Render_Their_Fragment_And_No_Media()
    {
        var cut = _ctx.Render<L.StoryPlayer>(b => b.Add(c => c.Slides, new List<L.StoryPlayer.StorySlide>
        {
            new(Content: builder => builder.AddMarkupContent(0, "<p id=\"mine\">hello</p>")),
        }));
        Assert.Equal("hello", cut.Find("#mine").TextContent);
        Assert.Empty(cut.FindAll(".lumeo-story-media"));
        Assert.Equal("content", cut.Find(".lumeo-story-enter").GetAttribute("data-kind"));
    }

    [Theory]
    [InlineData("a.mp4", true)]
    [InlineData("a.WEBM", true)]
    [InlineData("a.mov?x=1", true)]
    [InlineData("a.jpg", false)]
    [InlineData("a.png#video.mp4", false)]
    public void Video_Is_Detected_By_Extension(string src, bool video)
        => Assert.Equal(video, L.StoryPlayer.IsVideo(new L.StoryPlayer.StorySlide(src)));

    [Fact]
    public void Kind_Overrides_The_Extension()
    {
        Assert.True(L.StoryPlayer.IsVideo(new L.StoryPlayer.StorySlide("stream", L.StoryPlayer.StorySlideKind.Video)));
        Assert.False(L.StoryPlayer.IsVideo(new L.StoryPlayer.StorySlide("a.mp4", L.StoryPlayer.StorySlideKind.Image)));
    }

    [Fact]
    public void A_Video_Slide_Renders_A_Muted_Inline_Video_And_No_Timer_Animation()
    {
        var cut = _ctx.Render<L.StoryPlayer>(b => b.Add(c => c.Slides, new List<L.StoryPlayer.StorySlide> { new("clip.mp4"), new("b.jpg") }));
        var v = cut.Find(".lumeo-story-enter video");
        Assert.True(v.HasAttribute("muted"));
        Assert.True(v.HasAttribute("playsinline"));
        var fill = cut.Find(".lumeo-story-fill[data-state='active']");
        Assert.Equal("true", fill.GetAttribute("data-video"));
        Assert.Null(fill.GetAttribute("data-run"));
    }

    [Fact]
    public void Header_Shows_Author_Meta_And_Initials_Without_An_Avatar()
    {
        var cut = Render(2, p => p.Add(c => c.Author, "Kiln and Co").Add(c => c.Meta, "2h"));
        Assert.Equal("Kiln and Co", cut.Find(".lumeo-story-name").TextContent);
        Assert.Equal("2h", cut.Find(".lumeo-story-when").TextContent);
        Assert.Equal("KC", cut.Find(".lumeo-story-initials").TextContent);
    }

    [Fact]
    public void An_Avatar_Url_Replaces_The_Initials()
    {
        var cut = Render(2, p => p.Add(c => c.Author, "Kiln").Add(c => c.Avatar, "me.png"));
        Assert.Empty(cut.FindAll(".lumeo-story-initials"));
        Assert.Equal("me.png", cut.Find("img.lumeo-story-avatar").GetAttribute("src"));
    }

    [Fact]
    public void Without_An_Author_The_Author_Block_Is_Hidden()
        => Assert.Empty(Render(2).FindAll(".lumeo-story-author"));

    [Fact]
    public void Class_Is_Merged_And_Style_Is_Merged_With_The_Components_Variables()
    {
        var cut = Render(2, p => p
            .Add(c => c.Class, "mx-auto")
            .AddUnmatched("data-testid", "sp")
            .AddUnmatched("style", "--lumeo-story-accent: red"));
        var root = cut.Find("[data-slot='story-player']");
        Assert.Contains("lumeo-story", root.ClassName);
        Assert.Contains("mx-auto", root.ClassName);
        Assert.Equal("sp", root.GetAttribute("data-testid"));
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-story-width:340px", style);
        Assert.Contains("--lumeo-story-accent: red", style);
    }

    [Theory]
    [InlineData(10, 120)]
    [InlineData(5000, 1200)]
    [InlineData(300, 300)]
    public void Width_Is_Clamped(int width, int expected)
    {
        var cut = Render(2, p => p.Add(c => c.Width, width));
        Assert.Contains($"--lumeo-story-width:{expected}px;", cut.Find("[data-slot='story-player']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(0.0, "0.5625")]
    [InlineData(double.NaN, "0.5625")]
    [InlineData(100.0, "4")]
    [InlineData(0.01, "0.25")]
    [InlineData(1.0, "1")]
    public void Aspect_Is_Clamped(double aspect, string expected)
    {
        var cut = Render(2, p => p.Add(c => c.Aspect, aspect));
        Assert.Contains($"--lumeo-story-aspect:{expected};", cut.Find("[data-slot='story-player']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(500, 64)]
    [InlineData(10, 10)]
    public void Radius_Is_Clamped(int radius, int expected)
    {
        var cut = Render(2, p => p.Add(c => c.Radius, radius));
        Assert.Contains($"--lumeo-story-radius:{expected}px;", cut.Find("[data-slot='story-player']").GetAttribute("style"));
    }

    [Theory]
    [InlineData(10, 500)]
    [InlineData(999999, 120000)]
    [InlineData(4200, 4200)]
    public void Duration_Is_Clamped_And_A_Slides_Own_Duration_Wins(int duration, int expected)
    {
        var cut = _ctx.Render<L.StoryPlayer>(b => b
            .Add(c => c.Duration, duration)
            .Add(c => c.Slides, new List<L.StoryPlayer.StorySlide> { new("a.jpg"), new("b.jpg", Duration: 1500) }));
        Assert.Contains($"--lumeo-story-dur:{expected}ms", cut.Find(".lumeo-story-fill[data-state='active']").GetAttribute("style"));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Contains("--lumeo-story-dur:1500ms", cut.Find(".lumeo-story-fill[data-state='active']").GetAttribute("style"));
    }

    [Fact]
    public void Frame_Transition_KenBurns_And_Intro_Are_Reflected_As_Data_Attributes()
    {
        var cut = Render(2, p => p
            .Add(c => c.Frame, L.StoryPlayer.StoryFrame.Inset)
            .Add(c => c.Transition, L.StoryPlayer.StoryTransition.Cube)
            .Add(c => c.KenBurns, false)
            .Add(c => c.Intro, false));
        var root = cut.Find("[data-slot='story-player']");
        Assert.Equal("inset", root.GetAttribute("data-frame"));
        Assert.Equal("cube", root.GetAttribute("data-transition"));
        Assert.Equal("false", root.GetAttribute("data-kenburns"));
        Assert.Equal("false", root.GetAttribute("data-intro"));
    }

    [Fact]
    public void Autoplay_False_Leaves_The_Active_Bar_Static()
    {
        var cut = Render(2, p => p.Add(c => c.Autoplay, false));
        Assert.Null(cut.Find(".lumeo-story-fill[data-state='active']").GetAttribute("data-run"));
    }

    // ---- navigation ------------------------------------------------------------

    [Fact]
    public void Tapping_The_Right_Zone_Goes_Forward_And_The_Left_Zone_Goes_Back()
    {
        var changes = new List<int>();
        var cut = Render(3, p => p.Add(c => c.OnChange, EventCallback.Factory.Create<int>(this, changes.Add)));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Equal(new[] { "done", "active", "todo" }, States(cut));
        Assert.Equal("Slide 2 of 3", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        cut.Find(".lumeo-story-zone[data-zone='prev']").Click();
        Assert.Equal(new[] { "active", "todo", "todo" }, States(cut));
        Assert.Equal(new[] { 1, 0 }, changes);
    }

    [Fact]
    public void Previous_On_The_First_Slide_Restarts_It_Without_A_Change_Callback()
    {
        var changes = 0;
        var cut = Render(3, p => p.Add(c => c.OnChange, EventCallback.Factory.Create<int>(this, _ => changes++)));
        var before = Tick(cut);
        cut.Find(".lumeo-story-zone[data-zone='prev']").Click();
        Assert.Equal(before + 1, Tick(cut));
        Assert.Equal(0, changes);
        Assert.Equal("active", States(cut)[0]);
    }

    [Fact]
    public void Next_On_The_Last_Slide_Fires_OnEnd_And_Loops_To_The_First()
    {
        var ends = 0;
        var cut = Render(2, p => p.Add(c => c.OnEnd, EventCallback.Factory.Create(this, () => ends++)));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Equal(1, ends);
        Assert.Equal(new[] { "active", "todo" }, States(cut));
    }

    [Fact]
    public void Without_Loop_The_Story_Stops_On_The_Last_Slide_And_OnEnd_Fires_Once()
    {
        var ends = 0;
        var cut = Render(2, p => p.Add(c => c.Loop, false).Add(c => c.OnEnd, EventCallback.Factory.Create(this, () => ends++)));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Equal(1, ends);
        Assert.Equal(new[] { "done", "done" }, States(cut));
        Assert.True(cut.Find("[data-slot='story-player']").HasAttribute("data-ended"));
        cut.Find(".lumeo-story-zone[data-zone='prev']").Click();
        Assert.False(cut.Find("[data-slot='story-player']").HasAttribute("data-ended"));
    }

    [Fact]
    public void A_Single_Slide_Story_Loops_In_Place()
    {
        var cut = Render(1);
        var before = Tick(cut);
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Equal(before + 1, Tick(cut));
    }

    [Fact]
    public async Task Public_Methods_Navigate()
    {
        var cut = Render(4);
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal("Slide 2 of 4", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(3));
        Assert.Equal("Slide 4 of 4", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(99));      // clamped
        Assert.Equal("Slide 4 of 4", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        await cut.InvokeAsync(() => cut.Instance.PrevAsync());
        Assert.Equal("Slide 3 of 4", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(-5));
        Assert.Equal("Slide 1 of 4", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
    }

    [Fact]
    public void Index_Is_Bindable_Both_Ways()
    {
        var idx = 0;
        var cut = Render(3, p => p
            .Add(c => c.Index, idx)
            .Add(c => c.IndexChanged, EventCallback.Factory.Create<int>(this, v => idx = v)));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Equal(1, idx);
        cut.Render(p => p.Add(c => c.Index, 2));
        Assert.Equal(new[] { "done", "done", "active" }, States(cut));
        cut.Render(p => p.Add(c => c.Index, 50));                       // clamped
        Assert.Equal(new[] { "done", "done", "active" }, States(cut));
        cut.Render(p => p.Add(c => c.Index, -4));
        Assert.Equal(new[] { "active", "todo", "todo" }, States(cut));
    }

    [Fact]
    public void An_Unbound_Player_Keeps_Its_Slide_When_The_Parent_Renders_Again()
    {
        var cut = Render(3);
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        cut.Render(p => p.Add(c => c.Author, "Someone"));
        Assert.Equal(new[] { "done", "active", "todo" }, States(cut));
    }

    [Fact]
    public async Task Shrinking_The_Slides_Clamps_The_Index()
    {
        var cut = Render(5);
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(4));
        cut.Render(p => p.Add(c => c.Slides, Slides(2)));
        Assert.Equal(2, States(cut).Count);
        Assert.Equal("active", States(cut)[1]);
    }

    // ---- pause and keyboard ------------------------------------------------------

    [Fact]
    public void The_Pause_Button_Toggles_Pause_And_Its_Name()
    {
        var cut = Render(2);
        var root = cut.Find("[data-slot='story-player']");
        Assert.False(root.HasAttribute("data-paused"));
        Assert.Equal("Pause", cut.Find("[data-action='pause']").GetAttribute("aria-label"));
        cut.Find("[data-action='pause']").Click();
        Assert.True(cut.Find("[data-slot='story-player']").HasAttribute("data-paused"));
        Assert.Equal("Play", cut.Find("[data-action='pause']").GetAttribute("aria-label"));
        Assert.Equal("true", cut.Find("[data-action='pause']").GetAttribute("aria-pressed"));
        cut.Find("[data-action='pause']").Click();
        Assert.False(cut.Find("[data-slot='story-player']").HasAttribute("data-paused"));
    }

    [Fact]
    public void Keyboard_Arrows_Navigate_And_Space_Pauses()
    {
        var cut = Render(3);
        var stage = cut.Find(".lumeo-story-stage");
        stage.KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("Slide 2 of 3", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        cut.Find(".lumeo-story-stage").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal("Slide 1 of 3", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        cut.Find(".lumeo-story-stage").KeyDown(new KeyboardEventArgs { Key = " " });
        Assert.True(cut.Find("[data-slot='story-player']").HasAttribute("data-paused"));
        cut.Find(".lumeo-story-stage").KeyDown(new KeyboardEventArgs { Key = " " });
        Assert.False(cut.Find("[data-slot='story-player']").HasAttribute("data-paused"));
    }

    [Fact]
    public void Escape_Calls_OnClose_Only_When_It_Is_Set_And_The_Close_Button_Follows()
    {
        var closed = 0;
        var without = Render(2);
        without.Find(".lumeo-story-stage").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(without.FindAll("[data-action='close']"));

        var cut = Render(2, p => p.Add(c => c.OnClose, EventCallback.Factory.Create(this, () => closed++)));
        cut.Find(".lumeo-story-stage").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.Find("[data-action='close']").Click();
        Assert.Equal(2, closed);
    }

    [Fact]
    public void Previous_And_Next_Buttons_Are_Real_Localised_Buttons()
    {
        var cut = Render(3);
        var prev = cut.Find(".lumeo-story-nav[data-dir='prev']");
        var next = cut.Find(".lumeo-story-nav[data-dir='next']");
        Assert.Equal("button", next.GetAttribute("type"));
        Assert.Equal("Previous slide", prev.GetAttribute("aria-label"));
        Assert.Equal("Next slide", next.GetAttribute("aria-label"));
        next.Click();
        Assert.Equal("Slide 2 of 3", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
    }

    [Fact]
    public void Manual_Navigation_Is_Announced_Politely_But_Autoplay_Is_Not()
    {
        var cut = Render(3);
        var live = cut.Find(".lumeo-story-live");
        Assert.Equal("polite", live.GetAttribute("aria-live"));
        Assert.Equal("status", live.GetAttribute("role"));
        Assert.Equal("", live.TextContent);
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Equal("Slide 2 of 3", cut.Find(".lumeo-story-live").TextContent);
    }

    // ---- notifications from the JS module ------------------------------------------

    [Fact]
    public async Task The_End_Of_The_Bar_Advances_To_The_Next_Slide_Without_An_Announcement()
    {
        var cut = Render(3);
        await cut.InvokeAsync(() => cut.Instance.NotifyEnded(Tick(cut)));
        Assert.Equal(new[] { "done", "active", "todo" }, States(cut));
        Assert.Equal("", cut.Find(".lumeo-story-live").TextContent);
    }

    [Fact]
    public async Task A_Stale_Paused_Or_Static_End_Is_Ignored()
    {
        var cut = Render(3);
        await cut.InvokeAsync(() => cut.Instance.NotifyEnded(Tick(cut) + 7));
        Assert.Equal("active", States(cut)[0]);

        cut.Find("[data-action='pause']").Click();
        await cut.InvokeAsync(() => cut.Instance.NotifyEnded(Tick(cut)));
        Assert.Equal("active", States(cut)[0]);

        var still = Render(3, p => p.Add(c => c.Autoplay, false));
        await still.InvokeAsync(() => still.Instance.NotifyEnded(Tick(still)));
        Assert.Equal("active", States(still)[0]);
    }

    [Fact]
    public async Task A_Swipe_Navigates_In_Its_Direction()
    {
        var cut = Render(3);
        await cut.InvokeAsync(() => cut.Instance.NotifyNavigate(1));
        Assert.Equal("Slide 2 of 3", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
        await cut.InvokeAsync(() => cut.Instance.NotifyNavigate(-1));
        Assert.Equal("Slide 1 of 3", cut.Find(".lumeo-story-stage").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task The_Leaving_Layer_Stays_Until_The_Transition_Is_Done()
    {
        var cut = Render(3);
        Assert.Empty(cut.FindAll(".lumeo-story-leave"));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        var leave = cut.Find(".lumeo-story-leave");
        Assert.Equal("true", leave.GetAttribute("aria-hidden"));
        Assert.Equal("next", leave.GetAttribute("data-dir"));
        await cut.InvokeAsync(() => cut.Instance.NotifyLeft());
        Assert.Empty(cut.FindAll(".lumeo-story-leave"));
    }

    [Fact]
    public void A_Leaving_Video_Slide_Is_Not_Rendered_As_A_Video()
    {
        var cut = _ctx.Render<L.StoryPlayer>(b => b.Add(c => c.Slides, new List<L.StoryPlayer.StorySlide> { new("clip.mp4"), new("b.jpg") }));
        cut.Find(".lumeo-story-zone[data-zone='next']").Click();
        Assert.Empty(cut.FindAll("video"));
        Assert.NotEmpty(cut.FindAll(".lumeo-story-leave .lumeo-story-blank"));
    }

    // ---- module ----------------------------------------------------------------

    [Fact]
    public void The_Module_Is_Initialised_And_Told_About_State_Changes()
    {
        var cut = Render(3);
        Assert.Contains(_module.Invocations, i => i.Identifier == "init");
        Assert.Contains(_module.Invocations, i => i.Identifier == "sync");
        var before = _module.Invocations.Count(i => i.Identifier == "sync");
        cut.Find("[data-action='pause']").Click();
        Assert.True(_module.Invocations.Count(i => i.Identifier == "sync") > before);
        Assert.Single(_module.Invocations, i => i.Identifier == "init");
    }

    [Fact]
    public async Task Dispose_Releases_The_Element_And_Is_Idempotent()
    {
        var cut = Render(2);
        await cut.Instance.DisposeAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task Dispose_Without_Slides_Does_Not_Touch_The_Module()
    {
        var cut = Render(0);
        await cut.Instance.DisposeAsync();
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render(2);
        var ex = await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask());
        Assert.Null(ex);
    }

    [Fact]
    public async Task Notifications_After_Dispose_Are_Ignored()
    {
        var changes = 0;
        var cut = Render(3, p => p.Add(c => c.OnChange, EventCallback.Factory.Create<int>(this, _ => changes++)));
        var tick = Tick(cut);
        await cut.Instance.DisposeAsync();
        await cut.InvokeAsync(() => cut.Instance.NotifyEnded(tick));
        await cut.InvokeAsync(() => cut.Instance.NotifyNavigate(1));
        Assert.Equal(0, changes);
    }
}
