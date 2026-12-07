using Bunit;
using Lumeo.Icons;
using Microsoft.JSInterop;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.MarkingMenuTests;

/// <summary>
/// MarkingMenu (#607): markup/ARIA, the 8-item contract, the JS registration handshake, the
/// select/open callbacks the gesture module invokes, and teardown. The pointer/keyboard gesture
/// itself lives in motion.js and is verified in a real browser, not here.
/// </summary>
public class MarkingMenuTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motionModule;

    public MarkingMenuTests()
    {
        _ctx.AddLumeoServices();
        _motionModule = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motionModule.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static List<L.MarkingMenuItem> Items(int n, int disabledIndex = -1) =>
        Enumerable.Range(0, n)
            .Select(i => new L.MarkingMenuItem($"id{i}", $"Item {i}", i == 0 ? Lucide.Copy : null, i == disabledIndex))
            .ToList();

    private IRenderedComponent<L.MarkingMenu> Render(
        IReadOnlyList<L.MarkingMenuItem> items,
        Action<ComponentParameterCollectionBuilder<L.MarkingMenu>>? extra = null) =>
        _ctx.Render<L.MarkingMenu>(p =>
        {
            p.Add(c => c.Items, items);
            p.AddChildContent("<span data-testid=\"surface\">Surface</span>");
            extra?.Invoke(p);
        });

    private DotNetObjectReference<L.MarkingMenu> SelfRef() =>
        (DotNetObjectReference<L.MarkingMenu>)_motionModule.VerifyInvoke("motion.markingMenu").Arguments[1]!;

    [Fact]
    public void Renders_Surface_Content_And_A_Menu_Ring_With_One_MenuItem_Per_Item()
    {
        var cut = Render(Items(5));
        Assert.Equal("Surface", cut.Find("[data-testid='surface']").TextContent);
        Assert.Equal("menu", cut.Find("[data-slot='marking-menu-ring']").GetAttribute("role"));
        Assert.Equal(5, cut.FindAll("[role='menuitem']").Count);
    }

    [Fact]
    public void MenuItems_Carry_Aria_Labels_And_The_Surface_Advertises_The_Shortcut()
    {
        var cut = Render(Items(3));
        var labels = cut.FindAll("[role='menuitem']").Select(e => e.GetAttribute("aria-label")).ToArray();
        Assert.Equal(new[] { "Item 0", "Item 1", "Item 2" }, labels);
        var surface = cut.Find("[data-slot='marking-menu']");
        Assert.Equal("menu", surface.GetAttribute("aria-haspopup"));
        Assert.Contains("Shift+F10", surface.GetAttribute("aria-keyshortcuts"));
        Assert.Equal("0", surface.GetAttribute("tabindex"));
    }

    [Fact]
    public void Items_Are_Laid_Out_Clockwise_From_The_Top()
    {
        // 4 items: top, right, bottom, left of the (136,136) centre, label radius 92.
        var cut = Render(Items(4));
        var styles = cut.FindAll("[role='menuitem']").Select(e => e.GetAttribute("style")!).ToArray();
        Assert.Contains("left:136px;top:44px", styles[0]);
        Assert.Contains("left:228px;top:136px", styles[1]);
        Assert.Contains("left:136px;top:228px", styles[2]);
        Assert.Contains("left:44px;top:136px", styles[3]);
    }

    [Fact]
    public void Icon_Renders_As_Svg_Glyph_Inside_The_Item()
    {
        var cut = Render(Items(2));
        var first = cut.FindAll("[role='menuitem']")[0];
        Assert.NotNull(first.QuerySelector("svg[data-slot='svg-glyph']"));
        Assert.Null(cut.FindAll("[role='menuitem']")[1].QuerySelector("svg"));
    }

    [Fact]
    public void Disabled_Item_Is_Marked_For_Both_Aria_And_The_Gesture_Module()
    {
        var cut = Render(Items(3, disabledIndex: 1));
        var item = cut.FindAll("[role='menuitem']")[1];
        Assert.Equal("true", item.GetAttribute("aria-disabled"));
        Assert.Equal("true", item.GetAttribute("data-disabled"));
        Assert.Null(cut.FindAll("[role='menuitem']")[0].GetAttribute("aria-disabled"));
    }

    [Fact]
    public void Eight_Items_Are_Accepted_Nine_Throw_ArgumentException()
    {
        Assert.Equal(8, Render(Items(8)).FindAll("[role='menuitem']").Count);
        var ex = Assert.ThrowsAny<Exception>(() => Render(Items(9)));
        var arg = ex as ArgumentException ?? ex.InnerException as ArgumentException;
        Assert.NotNull(arg);
        Assert.Contains("8", arg!.Message);
    }

    [Fact]
    public void Null_Or_Empty_Items_Render_No_Menu_Items()
    {
        Assert.Empty(_ctx.Render<L.MarkingMenu>().FindAll("[role='menuitem']"));
        Assert.Empty(Render(Items(0)).FindAll("[role='menuitem']"));
    }

    [Fact]
    public void Single_Item_Draws_A_Full_Ring()
    {
        var cut = Render(Items(1));
        var d = cut.Find("path[data-mm-wedge]").GetAttribute("d")!;
        Assert.Equal(2, d.Split('M', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Reach_The_Surface()
    {
        var cut = Render(Items(2), p => p
            .Add(c => c.Class, "w-full")
            .Add(c => c.AdditionalAttributes, new Dictionary<string, object> { ["data-x"] = "1" }));
        var surface = cut.Find("[data-slot='marking-menu']");
        Assert.Contains("lumeo-marking-menu", surface.ClassName);
        Assert.Contains("w-full", surface.ClassName);
        Assert.Equal("1", surface.GetAttribute("data-x"));
    }

    [Fact]
    public void Registers_The_Gesture_Module_With_HoldDelay_And_The_Rendered_Id()
    {
        var cut = Render(Items(3), p => p.Add(c => c.HoldDelay, 400));
        var invoke = _motionModule.VerifyInvoke("motion.markingMenu");
        Assert.Equal(cut.Find("[data-slot='marking-menu']").GetAttribute("id"), invoke.Arguments[0]);
        var options = (Dictionary<string, object?>)invoke.Arguments[2]!;
        Assert.Equal(400, options["holdDelay"]);
    }

    [Fact]
    public void Consumer_Splatted_Id_Is_The_Registration_Target()
    {
        Render(Items(2), p => p.Add(c => c.AdditionalAttributes, new Dictionary<string, object> { ["id"] = "my-mm" }));
        Assert.Equal("my-mm", _motionModule.VerifyInvoke("motion.markingMenu").Arguments[0]);
    }

    [Fact]
    public void Changing_HoldDelay_Re_Registers()
    {
        var cut = Render(Items(2));
        cut.Render(p => p.Add(c => c.Items, Items(2)).Add(c => c.HoldDelay, 500));
        cut.WaitForAssertion(() =>
        {
            Assert.Equal(2, _motionModule.Invocations.Count(i => i.Identifier == "motion.markingMenu"));
            Assert.Contains(_motionModule.Invocations, i => i.Identifier == "motion.disposeMarkingMenu");
        });
    }

    [Fact]
    public async Task OnItemSelected_Raises_OnSelect_With_The_Item()
    {
        var items = Items(4);
        L.MarkingMenuItem? picked = null;
        var cut = Render(items, p => p.Add(c => c.OnSelect, (L.MarkingMenuItem i) => picked = i));
        await cut.InvokeAsync(() => cut.Instance.OnItemSelected(2));
        Assert.Equal(items[2], picked);
        Assert.NotNull(SelfRef());
    }

    [Fact]
    public async Task OnItemSelected_Ignores_Disabled_And_Out_Of_Range_Indexes()
    {
        var picks = 0;
        var cut = Render(Items(3, disabledIndex: 1), p => p.Add(c => c.OnSelect, (L.MarkingMenuItem _) => picks++));
        await cut.InvokeAsync(() => cut.Instance.OnItemSelected(1));
        await cut.InvokeAsync(() => cut.Instance.OnItemSelected(-1));
        await cut.InvokeAsync(() => cut.Instance.OnItemSelected(3));
        Assert.Equal(0, picks);
    }

    [Fact]
    public async Task OnMenuOpenChanged_Raises_OnOpenChanged()
    {
        var seen = new List<bool>();
        var cut = Render(Items(2), p => p.Add(c => c.OnOpenChanged, (bool o) => seen.Add(o)));
        await cut.InvokeAsync(() => cut.Instance.OnMenuOpenChanged(true));
        await cut.InvokeAsync(() => cut.Instance.OnMenuOpenChanged(false));
        Assert.Equal(new[] { true, false }, seen);
    }

    [Fact]
    public async Task Dispose_Tears_Down_The_Gesture_Module_And_Silences_Late_Callbacks()
    {
        var picks = 0;
        var cut = Render(Items(3), p => p.Add(c => c.OnSelect, (L.MarkingMenuItem _) => picks++));
        var instance = cut.Instance;
        await cut.Instance.DisposeAsync();
        Assert.Contains(_motionModule.Invocations, i => i.Identifier == "motion.disposeMarkingMenu");
        await instance.OnItemSelected(0);
        Assert.Equal(0, picks);
    }
}
