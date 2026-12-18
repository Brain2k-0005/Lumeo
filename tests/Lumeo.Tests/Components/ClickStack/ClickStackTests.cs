using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.ClickStackTests;

/// <summary>
/// The stack moves with CSS transitions, so the .NET side is what is tested here: markup, depth/index maths, parameter
/// clamping into the style variables, clicks and the key handler the JS bridge calls, callbacks and disposal.
/// </summary>
public class ClickStackTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/click-stack.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public ClickStackTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static IReadOnlyList<string> Words(int n) => Enumerable.Range(0, n).Select(i => $"card-{i}").ToList();

    private IRenderedComponent<L.ClickStack<string>> Render(int n = 5, Action<ComponentParameterCollectionBuilder<L.ClickStack<string>>>? p = null)
        => _ctx.Render<L.ClickStack<string>>(b =>
        {
            b.Add(c => c.Items, Words(n));
            p?.Invoke(b);
        });

    private static string Style(IRenderedComponent<L.ClickStack<string>> cut) => cut.Find("[data-slot='click-stack']").GetAttribute("style") ?? "";

    private static IEnumerable<AngleSharp.Dom.IElement> Cards(IRenderedComponent<L.ClickStack<string>> cut) => cut.FindAll(".lumeo-cs-card");

    private static string Front(IRenderedComponent<L.ClickStack<string>> cut) => cut.Find(".lumeo-cs-card[data-front]").TextContent.Trim();

    // ---- markup -------------------------------------------------------------------

    [Fact]
    public void Without_Items_It_Renders_An_Empty_Group_And_Loads_No_Module()
    {
        var cut = _ctx.Render<L.ClickStack<string>>();
        var root = cut.Find("[data-slot='click-stack']");
        Assert.Empty(cut.FindAll(".lumeo-cs-card"));
        Assert.Null(root.GetAttribute("tabindex"));
        Assert.Empty(cut.FindAll(".lumeo-cs-live"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void Empty_List_Renders_Nothing_Either()
    {
        var cut = _ctx.Render<L.ClickStack<string>>(b => b.Add(c => c.Items, Array.Empty<string>()));
        Assert.Empty(cut.FindAll(".lumeo-cs-card"));
    }

    [Fact]
    public void Root_Is_A_Labelled_Focusable_Group_With_The_Localised_Default_Name()
    {
        var cut = Render();
        var root = cut.Find("[data-slot='click-stack']");
        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        Assert.Equal("Card stack", root.GetAttribute("aria-label"));
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(p: p => p.Add(c => c.AriaLabel, "Postcards"));
        Assert.Equal("Postcards", cut.Find("[data-slot='click-stack']").GetAttribute("aria-label"));
    }

    [Fact]
    public void Only_The_Front_Card_Is_Exposed_The_Others_Are_Inert_And_Hidden_From_Assistive_Technology()
    {
        var cut = Render(3);
        var cards = Cards(cut).ToList();
        Assert.Equal(3, cards.Count);
        Assert.True(cards[0].HasAttribute("data-front"));
        Assert.Null(cards[0].GetAttribute("aria-hidden"));
        Assert.False(cards[0].HasAttribute("inert"));
        foreach (var c in cards.Skip(1))
        {
            Assert.False(c.HasAttribute("data-front"));
            Assert.Equal("true", c.GetAttribute("aria-hidden"));
            Assert.True(c.HasAttribute("inert"));
        }
    }

    [Fact]
    public void Depth_Counts_From_The_Front_Card()
    {
        var cut = Render(4, p => p.Add(c => c.Index, 2));
        var depths = Cards(cut).Select(c => c.GetAttribute("data-depth")).ToList();
        Assert.Equal(new[] { "2", "3", "0", "1" }, depths);
        Assert.Equal("card-2", Front(cut));
    }

    [Fact]
    public void The_Position_Is_Announced_Politely()
    {
        var cut = Render(5, p => p.Add(c => c.Index, 1));
        var live = cut.Find(".lumeo-cs-live");
        Assert.Equal("polite", live.GetAttribute("aria-live"));
        Assert.Equal("Card 2 of 5", live.TextContent);
    }

    [Fact]
    public void Plain_Items_Are_Shown_As_Text_And_An_ItemTemplate_Wins()
    {
        var cut = Render(2);
        Assert.Contains("card-0", cut.Markup);
        var templated = _ctx.Render<L.ClickStack<string>>(b =>
        {
            b.Add(c => c.Items, Words(2));
            b.Add(c => c.ItemTemplate, (RenderFragment<string>)(s => builder => builder.AddMarkupContent(0, $"<b class='t'>{s}!</b>")));
        });
        Assert.Equal(2, templated.FindAll("b.t").Count);
        Assert.Equal("card-0!", templated.Find(".lumeo-cs-card[data-front] b.t").TextContent);
    }

    [Fact]
    public void Render_Fragments_Are_Rendered_As_They_Are()
    {
        RenderFragment one = b => b.AddMarkupContent(0, "<i class='one'>first</i>");
        RenderFragment two = b => b.AddMarkupContent(0, "<i class='two'>second</i>");
        var cut = _ctx.Render<L.ClickStack<RenderFragment>>(b => b.Add(c => c.Items, new[] { one, two }));
        Assert.Equal("first", cut.Find(".lumeo-cs-card[data-front] i.one").TextContent);
        Assert.NotNull(cut.Find("i.two"));
    }

    [Fact]
    public void More_Than_The_Maximum_Number_Of_Cards_Are_Cut_Off()
    {
        var cut = Render(L.ClickStack<string>.MaxCards + 25);
        Assert.Equal(L.ClickStack<string>.MaxCards, Cards(cut).Count());
    }

    // ---- parameters ---------------------------------------------------------------

    [Fact]
    public void Size_Spread_And_Look_Parameters_Become_Style_Variables()
    {
        var cut = Render(5, p =>
        {
            p.Add(c => c.CardWidth, 300);
            p.Add(c => c.CardHeight, 200);
            p.Add(c => c.BorderRadius, 30);
            p.Add(c => c.CardPadding, 10);
            p.Add(c => c.Duration, 1.2);
            p.Add(c => c.ExitScale, 1.5);
            p.Add(c => c.ExitBlur, 12);
        });
        var s = Style(cut);
        Assert.Contains("--lumeo-cs-w:300px", s);
        Assert.Contains("--lumeo-cs-h:200px", s);
        Assert.Contains("--lumeo-cs-radius:30px", s);
        Assert.Contains("--lumeo-cs-inner-radius:20px", s);
        Assert.Contains("--lumeo-cs-padding:10px", s);
        Assert.Contains("--lumeo-cs-duration:1.2s", s);
        Assert.Contains("--lumeo-cs-exit-scale:1.5", s);
        Assert.Contains("--lumeo-cs-exit-blur:12px", s);
    }

    [Fact]
    public void Stack_Box_Grows_By_The_Spread_And_Offsets_Negative_Spreads()
    {
        var cut = Render(5, p =>
        {
            p.Add(c => c.CardWidth, 100);
            p.Add(c => c.CardHeight, 100);
            p.Add(c => c.SpreadX, -10);
            p.Add(c => c.SpreadY, 5);
            p.Add(c => c.VisibleCount, 3);
        });
        var s = Style(cut);
        Assert.Contains("--lumeo-cs-width:120px", s);       // 100 + |-10| * 2
        Assert.Contains("--lumeo-cs-height:110px", s);      // 100 + |5| * 2
        Assert.Contains("--lumeo-cs-left:20px", s);         // negative spread: the front card sits at the right
        Assert.Contains("--lumeo-cs-top:0px", s);
    }

    [Fact]
    public void Out_Of_Range_Numbers_Are_Clamped()
    {
        var cut = Render(5, p =>
        {
            p.Add(c => c.CardWidth, 1);
            p.Add(c => c.CardHeight, 99999);
            p.Add(c => c.Duration, -3);
            p.Add(c => c.ExitBlur, 500);
            p.Add(c => c.ShadowOpacity, 7);
            p.Add(c => c.Opacity, double.NaN);
        });
        var s = Style(cut);
        Assert.Contains("--lumeo-cs-w:40px", s);
        Assert.Contains("--lumeo-cs-h:1200px", s);
        Assert.Contains("--lumeo-cs-duration:0s", s);
        Assert.Contains("--lumeo-cs-exit-blur:40px", s);
        Assert.Contains("--lumeo-cs-shadow-opacity:100%", s);
        Assert.Contains("opacity:1;", s);
    }

    [Fact]
    public void VisibleCount_Is_Capped_And_Deeper_Cards_Wait_Invisibly()
    {
        var cut = Render(12, p => p.Add(c => c.VisibleCount, 99));
        var cards = Cards(cut).ToList();
        Assert.Contains("--cs-o:1;", cards[0].GetAttribute("style"));
        Assert.Contains("--cs-o:0;", cards[L.ClickStack<string>.MaxVisibleCount].GetAttribute("style"));
        Assert.DoesNotContain("--cs-o:0;", cards[L.ClickStack<string>.MaxVisibleCount - 1].GetAttribute("style"));
        Assert.Contains("pointer-events:none", cards[L.ClickStack<string>.MaxVisibleCount].GetAttribute("style"));

        var few = Render(6, p => p.Add(c => c.VisibleCount, 0));       // below the minimum: at least one card shows
        Assert.Contains("--cs-o:1;", Cards(few).First().GetAttribute("style"));
        Assert.Contains("--cs-o:0;", Cards(few).ElementAt(1).GetAttribute("style"));
    }

    [Fact]
    public void Depth_Parameters_Shape_Each_Deeper_Card()
    {
        var cut = Render(5, p =>
        {
            p.Add(c => c.SpreadX, 10);
            p.Add(c => c.SpreadY, -10);
            p.Add(c => c.DepthScale, 0.1);
            p.Add(c => c.DepthOpacity, 0.2);
            p.Add(c => c.DepthShade, 0.1);
            p.Add(c => c.Rotation, 2);
            p.Add(c => c.Stagger, 0.05);
        });
        var third = Cards(cut).ElementAt(2).GetAttribute("style")!;       // depth 2
        Assert.Contains("--cs-t:translate(20px,-20px) scale(0.8) rotate(4deg);", third);
        Assert.Contains("--cs-o:0.6;", third);
        Assert.Contains("--cs-shade:0.2;", third);
        Assert.Contains("--cs-delay:0.1s;", third);
        Assert.Contains("z-index:3;", third);                            // 5 cards, depth 2
    }

    [Fact]
    public void The_Front_Card_Carries_A_Hover_Transform_That_Follows_HoverLift()
    {
        var cut = Render(3, p =>
        {
            p.Add(c => c.SpreadX, 20);
            p.Add(c => c.SpreadY, -20);
            p.Add(c => c.HoverLift, 0.5);
            p.Add(c => c.DepthScale, 0.1);
        });
        var front = Cards(cut).First().GetAttribute("style")!;
        Assert.Contains("--cs-th:translate(-10px,10px) scale(1.05) rotate(0deg);", front);
        Assert.DoesNotContain("--cs-th", Cards(cut).ElementAt(1).GetAttribute("style")!);
    }

    [Fact]
    public void Named_Eases_And_Custom_Curves_Are_Written_And_Bad_Curves_Are_Ignored()
    {
        Assert.Contains("--lumeo-cs-ease:linear;", Style(Render(2, p => p.Add(c => c.Ease, L.ClickStackEase.Linear))));
        Assert.Contains("--lumeo-cs-ease:cubic-bezier(0.175, 0.885, 0.32, 1.275);", Style(Render(2, p => p.Add(c => c.Ease, L.ClickStackEase.Back))));
        Assert.Contains("--lumeo-cs-ease:cubic-bezier(0.2, 0.8, 0.2, 1);", Style(Render(2, p => p.Add(c => c.EaseCurve, "cubic-bezier(0.2, 0.8, 0.2, 1)"))));
        Assert.Contains("--lumeo-cs-ease:ease-in-out;", Style(Render(2, p => p.Add(c => c.EaseCurve, " Ease-In-Out "))));
        // x values outside 0..1, a style injection and gibberish fall back to the named ease (Quart by default)
        foreach (var bad in new[] { "cubic-bezier(2, 0, 0.5, 1)", "red; background: url(x)", "cubic-bezier(a,b,c,d)", "steps(4)" })
            Assert.Contains("--lumeo-cs-ease:cubic-bezier(0.165, 0.84, 0.44, 1);", Style(Render(2, p => p.Add(c => c.EaseCurve, bad))));
    }

    [Fact]
    public void A_Caller_Style_Is_Merged_With_The_Stack_Variables_Not_Replacing_Them()
    {
        var cut = _ctx.Render<L.ClickStack<string>>(b => b
            .Add(c => c.Items, Words(2))
            .AddUnmatched("style", "--lumeo-click-stack-card: red"));
        var s = Style(cut);
        Assert.Contains("--lumeo-cs-w:250px", s);
        Assert.Contains("--lumeo-click-stack-card: red", s);
    }

    [Fact]
    public void Class_CardClass_And_Unmatched_Attributes_Are_Applied()
    {
        var cut = _ctx.Render<L.ClickStack<string>>(b => b
            .Add(c => c.Items, Words(2))
            .Add(c => c.Class, "my-stack")
            .Add(c => c.CardClass, "my-card")
            .AddUnmatched("data-test", "yes"));
        var root = cut.Find("[data-slot='click-stack']");
        Assert.Contains("lumeo-click-stack", root.ClassList);
        Assert.Contains("my-stack", root.ClassList);
        Assert.Equal("yes", root.GetAttribute("data-test"));
        Assert.All(Cards(cut), c => Assert.Contains("my-card", c.ClassList));
    }

    // ---- index and stepping ---------------------------------------------------------

    [Fact]
    public void Index_Wraps_Around_The_Ends()
    {
        Assert.Equal("card-4", Front(Render(5, p => p.Add(c => c.Index, -1))));
        Assert.Equal("card-2", Front(Render(5, p => p.Add(c => c.Index, 7))));
        Assert.Equal("card-0", Front(Render(5, p => p.Add(c => c.Index, 10))));
    }

    [Fact]
    public void Click_Brings_The_Next_Card_Forward_And_Reports_It()
    {
        var index = -1;
        var changed = -1;
        var cut = Render(3, p =>
        {
            p.Add(c => c.IndexChanged, EventCallback.Factory.Create<int>(this, i => index = i));
            p.Add(c => c.OnChange, EventCallback.Factory.Create<int>(this, i => changed = i));
        });
        cut.Find("[data-slot='click-stack']").Click();
        Assert.Equal("card-1", Front(cut));
        Assert.Equal(1, index);
        Assert.Equal(1, changed);
        Assert.Equal("Card 2 of 3", cut.Find(".lumeo-cs-live").TextContent);
    }

    [Fact]
    public void Clicking_Past_The_Last_Card_Wraps_To_The_First()
    {
        var cut = Render(2);
        var root = cut.Find("[data-slot='click-stack']");
        root.Click();
        root.Click();
        Assert.Equal("card-0", Front(cut));
    }

    [Fact]
    public void Shift_Click_Steps_Back_And_Wraps()
    {
        var cut = Render(3);
        cut.Find("[data-slot='click-stack']").Click(new MouseEventArgs { ShiftKey = true });
        Assert.Equal("card-2", Front(cut));
    }

    [Fact]
    public void The_Card_That_Leaves_Dissolves_And_The_One_That_Returns_Dissolves_In()
    {
        var cut = Render(4);
        cut.Find("[data-slot='click-stack']").Click();
        var leaving = cut.FindAll(".lumeo-cs-card[data-leaving]");
        Assert.Single(leaving);
        Assert.Contains("card-0", leaving[0].TextContent);
        Assert.Equal("3", leaving[0].GetAttribute("data-depth"));         // already sent to the back
        Assert.Contains("z-index:5;", leaving[0].GetAttribute("style"));   // but drawn on top while it dissolves

        cut.Find("[data-slot='click-stack']").Click(new MouseEventArgs { ShiftKey = true });
        Assert.Empty(cut.FindAll(".lumeo-cs-card[data-leaving]"));
        var entering = cut.FindAll(".lumeo-cs-card[data-entering]");
        Assert.Single(entering);
        Assert.True(entering[0].HasAttribute("data-front"));
    }

    [Fact]
    public async Task The_Dissolve_Marks_Are_Cleared_Once_The_Step_Is_Over()
    {
        var cut = Render(3, p => p.Add(c => c.Duration, 0.01));
        cut.Find("[data-slot='click-stack']").Click();
        Assert.Single(cut.FindAll(".lumeo-cs-card[data-leaving]"));
        await Task.Delay(300);
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".lumeo-cs-card[data-leaving]")), TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Re_Rendering_With_An_Unchanged_Index_Parameter_Keeps_The_Position()
    {
        var cut = Render(4, p => p.Add(c => c.Index, 0));
        cut.Find("[data-slot='click-stack']").Click();
        Assert.Equal("card-1", Front(cut));
        cut.Render(p => p.Add(c => c.CardClass, "again"));                // parent re-renders, Index is still 0
        Assert.Equal("card-1", Front(cut));
    }

    [Fact]
    public void A_Changed_Index_Parameter_Moves_The_Stack()
    {
        var cut = Render(4, p => p.Add(c => c.Index, 0));
        cut.Render(p => p.Add(c => c.Index, 3));
        Assert.Equal("card-3", Front(cut));
    }

    [Fact]
    public void Shrinking_The_List_Keeps_The_Index_In_Range()
    {
        var cut = Render(5, p => p.Add(c => c.Index, 4));
        cut.Render(p => p.Add(c => c.Items, Words(3)));
        Assert.Equal("card-1", Front(cut));                               // 4 wraps into 3 cards
    }

    [Fact]
    public async Task Public_Methods_Step_And_Jump()
    {
        var cut = Render(5);
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal("card-1", Front(cut));
        await cut.InvokeAsync(() => cut.Instance.PreviousAsync());
        await cut.InvokeAsync(() => cut.Instance.PreviousAsync());
        Assert.Equal("card-4", Front(cut));
        await cut.InvokeAsync(() => cut.Instance.StepAsync(2));
        Assert.Equal("card-1", Front(cut));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(-2));
        Assert.Equal("card-3", Front(cut));
    }

    [Fact]
    public async Task Moving_To_The_Same_Card_Raises_No_Callbacks()
    {
        var hits = 0;
        var cut = Render(3, p => p.Add(c => c.OnChange, EventCallback.Factory.Create<int>(this, _ => hits++)));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(0));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(3));
        await cut.InvokeAsync(() => cut.Instance.StepAsync(0));
        Assert.Equal(0, hits);
    }

    // ---- keyboard -----------------------------------------------------------------------

    [Theory]
    [InlineData("Enter", false, "card-1")]
    [InlineData(" ", false, "card-1")]
    [InlineData("Enter", true, "card-4")]
    [InlineData(" ", true, "card-4")]
    [InlineData("ArrowRight", false, "card-1")]
    [InlineData("ArrowDown", false, "card-1")]
    [InlineData("ArrowLeft", false, "card-4")]
    [InlineData("ArrowUp", false, "card-4")]
    [InlineData("End", false, "card-4")]
    [InlineData("Home", false, "card-0")]
    [InlineData("a", false, "card-0")]
    public async Task The_Key_Handler_Moves_The_Stack(string key, bool shift, string expectedFront)
    {
        var cut = Render(5);
        await cut.InvokeAsync(() => cut.Instance.HandleKey(key, shift));
        Assert.Equal(expectedFront, Front(cut));
    }

    [Fact]
    public async Task Home_Returns_To_The_First_Card()
    {
        var cut = Render(5, p => p.Add(c => c.Index, 3));
        await cut.InvokeAsync(() => cut.Instance.HandleKey("Home", false));
        Assert.Equal("card-0", Front(cut));
    }

    [Fact]
    public void An_Interactive_Stack_Wires_The_Key_Bridge_Once_And_Passes_Itself()
    {
        var cut = Render();
        Assert.Single(_module.Invocations, i => i.Identifier == "init");
        cut.Find("[data-slot='click-stack']").Click();                    // a re-render must not wire it again
        Assert.Single(_module.Invocations, i => i.Identifier == "init");
    }

    // ---- not interactive -----------------------------------------------------------------

    [Fact]
    public async Task A_Non_Interactive_Stack_Ignores_Clicks_And_Keys_Is_Not_Focusable_And_Loads_No_Module()
    {
        var cut = Render(3, p => p.Add(c => c.Interactive, false));
        var root = cut.Find("[data-slot='click-stack']");
        Assert.Null(root.GetAttribute("tabindex"));
        Assert.Null(root.GetAttribute("data-interactive"));
        root.Click();
        await cut.InvokeAsync(() => cut.Instance.HandleKey("ArrowRight", false));
        Assert.Equal("card-0", Front(cut));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public async Task A_Non_Interactive_Stack_Can_Still_Be_Driven_By_Its_Methods()
    {
        var cut = Render(3, p => p.Add(c => c.Interactive, false));
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal("card-1", Front(cut));
    }

    [Fact]
    public void Turning_Interactive_Off_Releases_The_Key_Bridge()
    {
        var cut = Render(3);
        cut.Render(p => p.Add(c => c.Interactive, false));
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
    }

    // ---- disposal ------------------------------------------------------------------------

    [Fact]
    public async Task Dispose_Releases_The_Element_In_The_Module_And_Is_Idempotent()
    {
        var cut = Render();
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
        await cut.Instance.DisposeAsync();
        Assert.Single(_module.Invocations, i => i.Identifier == "dispose");
    }

    [Fact]
    public async Task Dispose_Without_A_Module_Does_Not_Touch_It()
    {
        var cut = Render(3, p => p.Add(c => c.Interactive, false));
        await cut.Instance.DisposeAsync();
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public async Task A_Disconnected_Circuit_During_Dispose_Is_Swallowed()
    {
        _module.SetupVoid("dispose", _ => true).SetException(new JSDisconnectedException("gone"));
        var cut = Render();
        var ex = await Record.ExceptionAsync(() => cut.Instance.DisposeAsync().AsTask());
        Assert.Null(ex);
    }

    [Fact]
    public async Task Input_After_Dispose_Is_Ignored_And_The_Pending_Clear_Timer_Does_Not_Throw()
    {
        var hits = 0;
        var cut = Render(3, p => p.Add(c => c.OnChange, EventCallback.Factory.Create<int>(this, _ => hits++)));
        cut.Find("[data-slot='click-stack']").Click();                    // starts the clear timer
        Assert.Equal(1, hits);
        await cut.Instance.DisposeAsync();
        await cut.InvokeAsync(() => cut.Instance.HandleKey("ArrowRight", false));
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal(1, hits);
        await Task.Delay(100);                                            // the cancelled timer must stay quiet
    }
}
