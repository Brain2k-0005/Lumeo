using Bunit;
using Microsoft.JSInterop;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.MarkingMenuTests;

/// <summary>MarkingMenu submenus (#698): markup, validation of children and the sub-select callback.
/// The drag / keyboard descent lives in motion.js and is verified in a real browser.</summary>
public class MarkingMenuSubmenuTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _motionModule;

    public MarkingMenuSubmenuTests()
    {
        _ctx.AddLumeoServices();
        _motionModule = _ctx.JSInterop.SetupModule("./_content/Lumeo.Motion/js/motion.js");
        _motionModule.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static List<L.MarkingMenuItem> Kids(int n, int disabled = -1) =>
        Enumerable.Range(0, n).Select(i => new L.MarkingMenuItem($"c{i}", $"Child {i}", null, i == disabled)).ToList();

    private static List<L.MarkingMenuItem> Tree(int kidCount = 3) => new()
    {
        new("a", "Alpha"),
        new("b", "Bravo", null, false, Kids(kidCount)),
        new("c", "Charlie"),
    };

    private IRenderedComponent<L.MarkingMenu> Render(IReadOnlyList<L.MarkingMenuItem> items,
        Action<ComponentParameterCollectionBuilder<L.MarkingMenu>>? extra = null) =>
        _ctx.Render<L.MarkingMenu>(p => { p.Add(c => c.Items, items); extra?.Invoke(p); });

    [Fact]
    public void Children_Render_A_Group_Of_Sub_Items_Per_Parent()
    {
        var cut = Render(Tree());
        var group = cut.Find("div[data-mm-sub-group]");
        Assert.Equal("group", group.GetAttribute("role"));
        Assert.Equal("Bravo", group.GetAttribute("aria-label"));
        Assert.Equal(3, cut.FindAll("[data-mm-sub-item]").Count);
        Assert.Equal(3, cut.FindAll("path[data-mm-sub-wedge]").Count);
    }

    [Fact]
    public void Parent_Advertises_The_Submenu_To_Assistive_Tech()
    {
        var cut = Render(Tree());
        var parent = cut.FindAll("[data-mm-item]")[1];
        Assert.Equal("true", parent.GetAttribute("data-has-children"));
        Assert.Equal("menu", parent.GetAttribute("aria-haspopup"));
        Assert.Equal("false", parent.GetAttribute("aria-expanded"));
        Assert.Null(cut.FindAll("[data-mm-item]")[0].GetAttribute("aria-haspopup"));
    }

    [Fact]
    public void Ring_Grows_Only_When_A_Sector_Has_Children()
    {
        var flat = Render(new List<L.MarkingMenuItem> { new("a", "A"), new("b", "B") });
        Assert.Contains("width:272px", flat.Find("[data-slot='marking-menu-ring']").GetAttribute("style"));
        var nested = Render(Tree());
        Assert.Contains("width:400px", nested.Find("[data-slot='marking-menu-ring']").GetAttribute("style"));
    }

    [Fact]
    public void Registration_Passes_The_Reach_Radius()
    {
        Render(Tree());
        var options = (Dictionary<string, object?>)_motionModule.VerifyInvoke("motion.markingMenu").Arguments[2]!;
        Assert.Equal(200d, options["reachRadius"]);
    }

    [Fact]
    public void Eight_Children_Are_Accepted_Nine_Throw()
    {
        Assert.Equal(8, Render(Tree(8)).FindAll("[data-mm-sub-item]").Count);
        var ex = Assert.ThrowsAny<Exception>(() => Render(Tree(9)));
        var arg = ex as ArgumentException ?? ex.InnerException as ArgumentException;
        Assert.NotNull(arg);
        Assert.Contains("'b'", arg!.Message);
    }

    [Fact]
    public void Grandchildren_Throw_ArgumentException()
    {
        var items = new List<L.MarkingMenuItem>
        {
            new("a", "A", null, false, new List<L.MarkingMenuItem> { new("x", "X", null, false, Kids(2)) }),
        };
        var ex = Assert.ThrowsAny<Exception>(() => Render(items));
        Assert.NotNull(ex as ArgumentException ?? ex.InnerException as ArgumentException);
    }

    [Fact]
    public void Empty_Children_Behave_Like_A_Leaf()
    {
        var cut = Render(new List<L.MarkingMenuItem> { new("a", "A", null, false, new List<L.MarkingMenuItem>()) });
        Assert.Empty(cut.FindAll("[data-mm-sub-item]"));
        Assert.Null(cut.Find("[data-mm-item]").GetAttribute("aria-haspopup"));
    }

    [Fact]
    public async Task OnSubItemSelected_Raises_OnSelect_With_The_Child()
    {
        var items = Tree();
        L.MarkingMenuItem? picked = null;
        var cut = Render(items, p => p.Add(c => c.OnSelect, (L.MarkingMenuItem i) => picked = i));
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(1, 2));
        Assert.Equal(items[1].Children![2], picked);
    }

    [Fact]
    public async Task OnSubItemSelected_Ignores_Disabled_And_Invalid_Targets()
    {
        var items = new List<L.MarkingMenuItem>
        {
            new("a", "A", null, false, Kids(3, disabled: 1)),
            new("b", "B", null, true, Kids(2)),
            new("c", "C"),
        };
        var picks = 0;
        var cut = Render(items, p => p.Add(c => c.OnSelect, (L.MarkingMenuItem _) => picks++));
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(0, 1));   // disabled child
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(1, 0));   // disabled parent
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(2, 0));   // leaf parent
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(0, 3));   // out of range
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(9, 0));
        await cut.InvokeAsync(() => cut.Instance.OnSubItemSelected(-1, 0));
        Assert.Equal(0, picks);
    }

    [Fact]
    public async Task OnSubItemSelected_Is_Silenced_After_Dispose()
    {
        var picks = 0;
        var cut = Render(Tree(), p => p.Add(c => c.OnSelect, (L.MarkingMenuItem _) => picks++));
        var instance = cut.Instance;
        await instance.DisposeAsync();
        await instance.OnSubItemSelected(1, 0);
        Assert.Equal(0, picks);
    }

    [Fact]
    public void Disabled_Child_Is_Marked()
    {
        var cut = Render(new List<L.MarkingMenuItem> { new("a", "A", null, false, Kids(2, disabled: 0)) });
        var first = cut.FindAll("[data-mm-sub-item]")[0];
        Assert.Equal("true", first.GetAttribute("data-disabled"));
        Assert.Equal("true", first.GetAttribute("aria-disabled"));
    }
}
