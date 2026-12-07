using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.PageFlip;

/// <summary>
/// PageFlip (#609). The drag / animation engine is JS (verified in the browser); these tests cover the
/// Blazor side: structure and ARIA, the leaf model (cover alone on the right, last page alone on the left
/// for an even count), windowing, the spread two-way binding, the JS callbacks (OnSettled /
/// OnLayoutChange), the live-region announcement and interop registration / disposal.
/// </summary>
public class PageFlipTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motionModule;

    public PageFlipTests()
    {
        _ctx.AddLumeoServices();
        _motionModule = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motionModule.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static List<RenderFragment> Pages(int n) =>
        Enumerable.Range(0, n).Select(i => (RenderFragment)(b => b.AddMarkupContent(0, $"<p class='p'>Page-{i}</p>"))).ToList();

    private IRenderedComponent<Lumeo.PageFlip> Render(int pages, Action<ComponentParameterCollectionBuilder<Lumeo.PageFlip>>? configure = null) =>
        _ctx.Render<Lumeo.PageFlip>(p =>
        {
            p.Add(x => x.Pages, Pages(pages));
            configure?.Invoke(p);
        });

    private static string Status(IRenderedComponent<Lumeo.PageFlip> cut) => cut.Find("[aria-live]").TextContent;
    private static string[] LeafIds(IRenderedComponent<Lumeo.PageFlip> cut) =>
        cut.FindAll(".lumeo-pageflip-leaf").Select(l => l.GetAttribute("data-leaf")!).ToArray();
    private static string[] VisiblePages(IRenderedComponent<Lumeo.PageFlip> cut) =>
        cut.FindAll(".lumeo-pageflip-face").Where(f => !f.HasAttribute("inert")).Select(f => f.GetAttribute("data-page")!).ToArray();

    // ── structure / ARIA ────────────────────────────────────────────────────

    [Fact]
    public void Root_Is_A_Focusable_Book_Group()
    {
        var cut = Render(4);
        var root = cut.Find("[data-slot='page-flip']");

        Assert.Equal("group", root.GetAttribute("role"));
        Assert.Equal("book", root.GetAttribute("aria-roledescription"));
        Assert.Equal("0", root.GetAttribute("tabindex"));
        Assert.Equal("Book", root.GetAttribute("aria-label"));
        Assert.Contains("lumeo-pageflip", root.GetAttribute("class"));
    }

    [Fact]
    public void AriaLabel_Class_And_Attributes_Are_Applied()
    {
        var cut = Render(4, p => p
            .Add(x => x.AriaLabel, "Menu")
            .Add(x => x.Class, "my-book")
            .AddUnmatched("data-testid", "pf"));
        var root = cut.Find("[data-slot='page-flip']");

        Assert.Equal("Menu", root.GetAttribute("aria-label"));
        Assert.Contains("my-book", root.GetAttribute("class"));
        Assert.Equal("pf", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Aspect_Ratio_Is_Twice_The_Page_Ratio_For_Spreads()
    {
        var cut = Render(4);
        Assert.Contains("aspect-ratio:1.4", cut.Find("[data-slot='page-flip']").GetAttribute("style"));

        var custom = Render(4, p => p.Add(x => x.PageAspectRatio, 0.5));
        Assert.Contains("aspect-ratio:1", custom.Find("[data-slot='page-flip']").GetAttribute("style"));
    }

    [Fact]
    public void Consumer_Style_Is_Merged_Not_Dropped()
    {
        var cut = Render(4, p => p.AddUnmatched("style", "max-width:20rem"));
        var style = cut.Find("[data-slot='page-flip']").GetAttribute("style")!;

        Assert.Contains("aspect-ratio:1.4", style);
        Assert.Contains("max-width:20rem", style);
    }

    [Fact]
    public void No_Pages_Renders_An_Empty_Book_Without_Throwing()
    {
        var cut = _ctx.Render<Lumeo.PageFlip>();

        Assert.Empty(cut.FindAll(".lumeo-pageflip-leaf"));
        Assert.Equal(string.Empty, Status(cut));
    }

    // ── leaf model ──────────────────────────────────────────────────────────

    [Fact]
    public void Cover_Is_Alone_On_The_Right_On_Spread_Zero()
    {
        var cut = Render(7);

        Assert.Equal(new[] { "0" }, VisiblePages(cut));
        Assert.Equal("start", cut.Find(".lumeo-pageflip-shift").GetAttribute("data-edge"));
        Assert.Equal("Page 1 of 7", Status(cut));
    }

    [Fact]
    public void Leaf_Carries_Two_Pages_Front_And_Back()
    {
        var cut = Render(7);
        var leaf1 = cut.Find(".lumeo-pageflip-leaf[data-leaf='1']");

        Assert.Equal("2", leaf1.QuerySelector(".lumeo-pageflip-front")!.GetAttribute("data-page"));
        Assert.Equal("3", leaf1.QuerySelector(".lumeo-pageflip-back")!.GetAttribute("data-page"));
    }

    [Fact]
    public void Spread_One_Shows_Pages_One_And_Two()
    {
        var cut = Render(7, p => p.Add(x => x.Spread, 1));

        Assert.Equal(new[] { "1", "2" }, VisiblePages(cut).OrderBy(x => x));
        Assert.Equal("Page 2–3 of 7", Status(cut));
        Assert.Equal("mid", cut.Find(".lumeo-pageflip-shift").GetAttribute("data-edge"));
    }

    [Fact]
    public void Even_Count_Puts_The_Last_Page_Alone_On_The_Left()
    {
        var cut = Render(6, p => p.Add(x => x.Spread, 3));

        Assert.Equal(new[] { "5" }, VisiblePages(cut));
        Assert.Equal("Page 6 of 6", Status(cut));
        Assert.Equal("end", cut.Find(".lumeo-pageflip-shift").GetAttribute("data-edge"));
        Assert.Equal("3", cut.Find("[data-slot='page-flip']").GetAttribute("data-max"));
    }

    [Fact]
    public void Odd_Count_Ends_On_A_Full_Spread()
    {
        var cut = Render(7, p => p.Add(x => x.Spread, 3));

        Assert.Equal(new[] { "5", "6" }, VisiblePages(cut).OrderBy(x => x));
        Assert.Equal("mid", cut.Find(".lumeo-pageflip-shift").GetAttribute("data-edge"));
        Assert.Equal("Page 6–7 of 7", Status(cut));
    }

    [Fact]
    public void Spread_Beyond_The_End_Is_Clamped()
    {
        var cut = Render(6, p => p.Add(x => x.Spread, 99));
        Assert.Equal("3", cut.Find("[data-slot='page-flip']").GetAttribute("data-turned"));
    }

    [Fact]
    public void Non_Visible_Pages_Are_Inert_And_Hidden_From_AT()
    {
        var cut = Render(7);
        var hidden = cut.FindAll(".lumeo-pageflip-face[inert]");

        Assert.NotEmpty(hidden);
        Assert.All(hidden, f => Assert.Equal("true", f.GetAttribute("aria-hidden")));
    }

    // ── windowing ───────────────────────────────────────────────────────────

    [Fact]
    public void Only_The_Visible_Spread_And_Its_Neighbours_Are_Attached()
    {
        var cut = Render(60, p => p.Add(x => x.Spread, 10));

        // leaves t-2 .. t+1 => pages 17..22 of 60
        Assert.Equal(new[] { "8", "9", "10", "11" }, LeafIds(cut));
        Assert.Equal(8, cut.FindAll(".lumeo-pageflip-face").Count);
        Assert.DoesNotContain("Page-0", cut.Markup);
        Assert.DoesNotContain("Page-59", cut.Markup);
        Assert.Contains("Page-19", cut.Markup);
    }

    [Fact]
    public void Leaves_Before_The_Spread_Are_Turned()
    {
        var cut = Render(20, p => p.Add(x => x.Spread, 4));
        var turned = cut.FindAll(".lumeo-pageflip-leaf").ToDictionary(l => l.GetAttribute("data-leaf")!, l => l.GetAttribute("data-turned"));

        Assert.Equal("true", turned["3"]);
        Assert.Equal("false", turned["4"]);
    }

    // ── two-way binding and JS callbacks ────────────────────────────────────

    [Fact]
    public async Task OnSettled_Updates_State_And_Raises_SpreadChanged_Once()
    {
        var raised = new List<int>();
        var cut = Render(9, p => p.Add(x => x.SpreadChanged, EventCallback.Factory.Create<int>(this, raised.Add)));

        await cut.InvokeAsync(() => cut.Instance.OnSettled(1));
        await cut.InvokeAsync(() => cut.Instance.OnSettled(1)); // same spread again: no second event
        await cut.InvokeAsync(() => cut.Instance.OnSettled(3));

        Assert.Equal(new[] { 1, 3 }, raised);
        Assert.Equal("3", cut.Find("[data-slot='page-flip']").GetAttribute("data-turned"));
        Assert.Equal("Page 6–7 of 9", Status(cut));
    }

    [Fact]
    public async Task OnSettled_Clamps_To_The_Last_Spread()
    {
        var cut = Render(6);
        await cut.InvokeAsync(() => cut.Instance.OnSettled(50));

        Assert.Equal("3", cut.Find("[data-slot='page-flip']").GetAttribute("data-turned"));
    }

    [Fact]
    public async Task Parent_Updating_Spread_Moves_The_Book()
    {
        var cut = Render(9);
        cut.Render(p => p.Add(x => x.Pages, Pages(9)).Add(x => x.Spread, 2));

        Assert.Equal("2", cut.Find("[data-slot='page-flip']").GetAttribute("data-turned"));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_Stale_Uncontrolled_Spread_Does_Not_Snap_The_Book_Back()
    {
        var pages = Pages(9);
        var cut = _ctx.Render<Lumeo.PageFlip>(p => p.Add(x => x.Pages, pages).Add(x => x.Spread, 0));

        await cut.InvokeAsync(() => cut.Instance.OnSettled(2));
        // the parent re-renders and passes the same constant it always did
        cut.Render(p => p.Add(x => x.Pages, pages).Add(x => x.Spread, 0));

        Assert.Equal("2", cut.Find("[data-slot='page-flip']").GetAttribute("data-turned"));
    }

    // ── single page layout ──────────────────────────────────────────────────

    [Fact]
    public async Task OnLayoutChange_Switches_To_One_Page_At_A_Time()
    {
        var cut = Render(7);
        await cut.InvokeAsync(() => cut.Instance.OnLayoutChange(true));
        var root = cut.Find("[data-slot='page-flip']");

        Assert.Equal("true", root.GetAttribute("data-single"));
        Assert.Contains("aspect-ratio:0.7", root.GetAttribute("style"));
        Assert.Equal("6", root.GetAttribute("data-max"));
        Assert.Equal(new[] { "0" }, VisiblePages(cut));
        Assert.Empty(cut.FindAll(".lumeo-pageflip-back"));
        Assert.Equal("Page 1 of 7", Status(cut));
    }

    [Fact]
    public async Task Single_Page_Mode_Reports_The_Containing_Spread()
    {
        var raised = new List<int>();
        var cut = Render(7, p => p.Add(x => x.SpreadChanged, EventCallback.Factory.Create<int>(this, raised.Add)));
        await cut.InvokeAsync(() => cut.Instance.OnLayoutChange(true));

        await cut.InvokeAsync(() => cut.Instance.OnSettled(1)); // page index 1 -> spread 1
        await cut.InvokeAsync(() => cut.Instance.OnSettled(2)); // page index 2 -> still spread 1
        await cut.InvokeAsync(() => cut.Instance.OnSettled(3)); // page index 3 -> spread 2

        Assert.Equal(new[] { 1, 2 }, raised);
        Assert.Equal("Page 4 of 7", Status(cut));
    }

    [Fact]
    public async Task Layout_Round_Trip_Keeps_The_Leftmost_Visible_Page()
    {
        var cut = Render(9, p => p.Add(x => x.Spread, 2)); // pages 3 and 4
        await cut.InvokeAsync(() => cut.Instance.OnLayoutChange(true));
        Assert.Equal(new[] { "3" }, VisiblePages(cut));

        await cut.InvokeAsync(() => cut.Instance.OnLayoutChange(false));
        Assert.Equal("2", cut.Find("[data-slot='page-flip']").GetAttribute("data-turned"));
    }

    [Fact]
    public void SinglePageBelow_Is_Passed_To_The_Engine_As_Data()
    {
        var cut = Render(4, p => p.Add(x => x.SinglePageBelow, 640));
        Assert.Equal("640", cut.Find("[data-slot='page-flip']").GetAttribute("data-single-below"));
    }

    // ── announcements ───────────────────────────────────────────────────────

    [Fact]
    public async Task StatusFormatter_Builds_The_Live_Region_Text()
    {
        var cut = Render(7, p => p.Add(x => x.StatusFormatter, (a, b, n) => $"Seite {a}-{b} von {n}"));
        Assert.Equal("Seite 1-1 von 7", Status(cut));

        await cut.InvokeAsync(() => cut.Instance.OnSettled(1));
        Assert.Equal("Seite 2-3 von 7", Status(cut));
    }

    [Fact]
    public void Live_Region_Is_Polite_And_Screen_Reader_Only()
    {
        var live = Render(4).Find("[aria-live]");

        Assert.Equal("polite", live.GetAttribute("aria-live"));
        Assert.Contains("sr-only", live.GetAttribute("class"));
    }

    // ── interop lifecycle ───────────────────────────────────────────────────

    [Fact]
    public void Registers_The_Engine_Against_The_Root_Id()
    {
        var cut = Render(4);
        var id = cut.Find("[data-slot='page-flip']").GetAttribute("id");

        var invoke = _motionModule.VerifyInvoke("motion.pageFlip");
        Assert.Equal(id, invoke.Arguments[0]);
    }

    [Fact]
    public void A_Consumer_Id_Wins_And_Is_Used_For_Registration()
    {
        var cut = Render(4, p => p.AddUnmatched("id", "my-book"));

        Assert.Equal("my-book", cut.Find("[data-slot='page-flip']").GetAttribute("id"));
        Assert.Equal("my-book", _motionModule.VerifyInvoke("motion.pageFlip").Arguments[0]);
    }

    [Fact]
    public async Task Dispose_Detaches_The_Engine()
    {
        var cut = Render(4);
        var id = cut.Find("[data-slot='page-flip']").GetAttribute("id");

        await cut.Instance.DisposeAsync();

        Assert.Equal(id, _motionModule.VerifyInvoke("motion.disposePageFlip").Arguments[0]);
    }

    [Fact]
    public void Re_Rendering_Does_Not_Re_Register()
    {
        var cut = Render(4);
        cut.Render(p => p.Add(x => x.Pages, Pages(4)).Add(x => x.AriaLabel, "Again"));

        Assert.Equal(1, _motionModule.Invocations.Count(i => i.Identifier == "motion.pageFlip"));
    }
}
