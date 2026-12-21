using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;

namespace Lumeo.Tests.Components.ShredderTests;

public class ShredderTests : IAsyncLifetime
{
    private record Row(int Id, string Title);

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"./_content/Lumeo.Motion/js/shredder.js?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public ShredderTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
        _module.Setup<bool>("shred", _ => true).SetResult(true);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static List<Row> Rows(int n = 4) => Enumerable.Range(1, n).Select(i => new Row(i, "Row " + i)).ToList();

    private IRenderedComponent<Lumeo.Shredder<Row>> Render(Action<ComponentParameterCollectionBuilder<Lumeo.Shredder<Row>>>? configure = null, List<Row>? rows = null)
        => _ctx.Render<Lumeo.Shredder<Row>>(p =>
        {
            p.Add(c => c.Items, rows ?? Rows())
             .Add(c => c.KeySelector, r => r.Id)
             .Add(c => c.ItemTemplate, r => b => b.AddContent(0, r.Title));
            configure?.Invoke(p);
        });

    private static string Order(IRenderedComponent<Lumeo.Shredder<Row>> cut)
        => string.Join(",", cut.FindAll(".lumeo-shr-row").Select(r => r.TextContent.Trim()));

    private static int IdOf(IRenderedComponent<Lumeo.Shredder<Row>> cut, string title)
        => int.Parse(cut.FindAll(".lumeo-shr-row").First(r => r.TextContent.Trim() == title).GetAttribute("data-key")!);

    // Approves the id the way a drag does, then reports the shred.
    private static async Task Shred(IRenderedComponent<Lumeo.Shredder<Row>> cut, int id, string text)
    {
        await cut.InvokeAsync(() => cut.Instance.OnShredStarted(id));
        await cut.InvokeAsync(() => cut.Instance.OnRowShredded(id, text));
    }

    private static EventCallback<T> Cb<T>(object receiver, Action<T> a) => EventCallback.Factory.Create(receiver, a);

    // ---------------------------------------------------------------- rendering

    [Fact]
    public void Renders_A_List_Of_Rows_With_The_Template_And_Set_Position()
    {
        var cut = Render();
        Assert.Equal("list", cut.Find(".lumeo-shr-list").GetAttribute("role"));
        Assert.Equal("Rows", cut.Find(".lumeo-shr-list").GetAttribute("aria-label"));
        var rows = cut.FindAll(".lumeo-shr-row");
        Assert.Equal(4, rows.Count);
        Assert.Equal("Row 1", rows[0].TextContent.Trim());
        Assert.Equal("listitem", rows[0].GetAttribute("role"));
        Assert.Equal("2", rows[1].GetAttribute("aria-posinset"));
        Assert.Equal("4", rows[1].GetAttribute("aria-setsize"));
        Assert.Equal("0", rows[0].GetAttribute("tabindex"));
        Assert.NotNull(cut.Find(".lumeo-shr-slit"));
    }

    [Fact]
    public void No_Items_Renders_An_Empty_Machine()
    {
        var cut = _ctx.Render<Lumeo.Shredder<Row>>();
        Assert.Empty(cut.FindAll(".lumeo-shr-row"));
        Assert.NotNull(cut.Find(".lumeo-shr-slit"));
    }

    [Fact]
    public void Without_A_Template_The_Row_Shows_ToString()
    {
        var cut = _ctx.Render<Lumeo.Shredder<string>>(p => p.Add(c => c.Items, new[] { "one", "two" }));
        Assert.Equal(new[] { "one", "two" }, cut.FindAll(".lumeo-shr-row").Select(r => r.TextContent.Trim()).ToArray());
    }

    [Fact]
    public void Duplicate_Items_Without_A_Key_Selector_Still_Get_Separate_Rows()
    {
        var cut = _ctx.Render<Lumeo.Shredder<string>>(p => p.Add(c => c.Items, new[] { "same", "same", "same" }));
        var keys = cut.FindAll(".lumeo-shr-row").Select(r => r.GetAttribute("data-key")).Distinct().ToList();
        Assert.Equal(3, keys.Count);
    }

    [Fact]
    public void Style_Is_Merged_Class_And_Attributes_Are_Applied_And_Sizes_Clamped()
    {
        var cut = Render(p => p.AddUnmatched("style", "--lumeo-shredder-slit: red;").Add(c => c.Class, "mine").AddUnmatched("data-x", "1")
            .Add(c => c.Width, 99999).Add(c => c.Height, 1).Add(c => c.SlitHeight, 99).Add(c => c.Gap, -4));
        var root = cut.Find(".lumeo-shredder");
        var style = root.GetAttribute("style")!;
        Assert.Contains("--lumeo-shr-width: 1200px", style);
        Assert.Contains("--lumeo-shr-height: 160px", style);
        Assert.Contains("--lumeo-shr-slit-height: 24px", style);
        Assert.Contains("--lumeo-shr-gap: 0px", style);
        Assert.Contains("--lumeo-shredder-slit: red", style);
        Assert.Contains("mine", root.ClassName);
        Assert.Equal("1", root.GetAttribute("data-x"));
    }

    [Fact]
    public void Disabled_Removes_Rows_From_The_Tab_Order()
    {
        var cut = Render(p => p.Add(c => c.Disabled, true));
        Assert.All(cut.FindAll(".lumeo-shr-row"), r => Assert.False(r.HasAttribute("tabindex")));
        Assert.Equal("true", cut.Find(".lumeo-shredder").GetAttribute("data-disabled"));
        Assert.Equal("true", cut.Find(".lumeo-shr-list").GetAttribute("aria-disabled"));
    }

    [Fact]
    public void Keyboard_Hint_Is_The_List_Description()
    {
        var cut = Render();
        var id = cut.Find(".lumeo-shr-list").GetAttribute("aria-describedby");
        Assert.Contains("Delete shreds", cut.Find("#" + id).TextContent);
    }

    [Fact]
    public void No_Raw_Colours_Are_Rendered()
        => Assert.DoesNotMatch(@"#[0-9a-fA-F]{3,8}\b|rgb\(|hsl\(", Render().Markup);

    // ---------------------------------------------------------------- pure math

    [Theory]
    [InlineData(300, 10, 30)]
    [InlineData(300, 2, 64)]
    [InlineData(10000, 10, 64)]
    [InlineData(5, 10, 1)]
    [InlineData(0, 10, 1)]
    [InlineData(300, 0, 64)]
    [InlineData(300, double.NaN, 30)]
    public void StripCount_Is_Rounded_And_Capped(double width, double stripWidth, int expected)
        => Assert.Equal(expected, Lumeo.Shredder<Row>.StripCount(width, stripWidth));

    [Fact]
    public void MoveItem_Moves_Clamps_And_Does_Not_Mutate()
    {
        var src = new[] { "a", "b", "c", "d" };
        Assert.Equal(new[] { "b", "c", "a", "d" }, Lumeo.Shredder<Row>.MoveItem(src, 0, 2));
        Assert.Equal(new[] { "d", "a", "b", "c" }, Lumeo.Shredder<Row>.MoveItem(src, 3, 0));
        Assert.Equal(new[] { "a", "b", "c", "d" }, Lumeo.Shredder<Row>.MoveItem(src, 1, 1));
        Assert.Equal(new[] { "a", "b", "c", "d" }, Lumeo.Shredder<Row>.MoveItem(src, 0, 0));
        Assert.Equal(new[] { "b", "c", "d", "a" }, Lumeo.Shredder<Row>.MoveItem(src, -5, 99));
        Assert.Empty(Lumeo.Shredder<Row>.MoveItem(Array.Empty<string>(), 1, 2));
        Assert.Equal(new[] { "a", "b", "c", "d" }, src);
    }

    // ---------------------------------------------------------------- reorder (drag path)

    [Fact]
    public async Task Reorder_From_A_Drag_Reorders_And_Raises_OnReorder_With_The_Items()
    {
        IReadOnlyList<Row>? got = null;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, l => got = l)));
        var ids = new[] { 2, 1, 3, 4 };
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(ids));
        Assert.Equal("Row 2,Row 1,Row 3,Row 4", Order(cut));
        Assert.Equal(new[] { 2, 1, 3, 4 }, got!.Select(r => r.Id).ToArray());
        Assert.Contains("Order changed", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Reorder_With_Unknown_Wrong_Count_Or_Same_Order_Is_Ignored()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 1, 2, 3 }));
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 1, 2, 3, 99 }));
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 1, 2, 3, 4 }));
        Assert.Equal(0, calls);
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task A_Reordered_List_Does_Not_Snap_Back_When_The_Parent_Rerenders_With_The_Same_Items()
    {
        var rows = Rows();
        var cut = Render(rows: rows);
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 4, 3, 2, 1 }));
        Assert.Equal("Row 4,Row 3,Row 2,Row 1", Order(cut));
        cut.Render(p => p.Add(c => c.Items, rows).Add(c => c.KeySelector, r => r.Id).Add(c => c.ItemTemplate, r => b => b.AddContent(0, r.Title)).Add(c => c.Gap, 12));
        Assert.Equal("Row 4,Row 3,Row 2,Row 1", Order(cut));
    }

    [Fact]
    public void A_New_List_From_The_Parent_Is_Adopted()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Items, new List<Row> { new(9, "Nine"), new(1, "Row 1") }).Add(c => c.KeySelector, r => r.Id).Add(c => c.ItemTemplate, r => b => b.AddContent(0, r.Title)));
        Assert.Equal("Nine,Row 1", Order(cut));
    }

    [Fact]
    public void Edited_Content_With_The_Same_Keys_Renders_Without_Resetting_The_Order()
    {
        var cut = Render();
        var edited = Rows().Select(r => r with { Title = r.Title + "!" }).ToList();
        cut.Render(p => p.Add(c => c.Items, edited).Add(c => c.KeySelector, r => r.Id).Add(c => c.ItemTemplate, r => b => b.AddContent(0, r.Title)));
        Assert.Equal("Row 1!,Row 2!,Row 3!,Row 4!", Order(cut));
    }

    // ---------------------------------------------------------------- keyboard

    [Fact]
    public async Task Alt_Arrow_Moves_The_Row_Raises_OnReorder_Announces_And_Refocuses()
    {
        var lists = new List<int[]>();
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, l => lists.Add(l.Select(r => r.Id).ToArray()))));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 2"), "ArrowDown", true));
        Assert.Equal("Row 1,Row 3,Row 2,Row 4", Order(cut));
        Assert.Single(lists);
        Assert.Contains("position 3 of 4", cut.Find("[role=status]").TextContent);
        Assert.Contains(_module.Invocations, i => i.Identifier == "focusRow" && (int)i.Arguments[1]! == 2);
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 2"), "ArrowUp", true));
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task Alt_Arrow_At_The_Edge_Does_Nothing()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 1"), "ArrowUp", true));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 4"), "ArrowDown", true));
        Assert.Equal(0, calls);
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task Plain_Arrow_Without_A_Grab_Is_Left_To_The_Module()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 2"), "ArrowDown", false));
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task Enter_Grabs_Arrows_Move_And_Enter_Drops_With_One_OnReorder()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        var id = IdOf(cut, "Row 1");
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "Enter", false));
        Assert.Equal("true", cut.FindAll(".lumeo-shr-row")[0].GetAttribute("data-grabbed"));
        Assert.Contains("Picked up row 1 of 4", cut.Find("[role=status]").TextContent);
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "ArrowDown", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "ArrowDown", false));
        Assert.Equal("Row 2,Row 3,Row 1,Row 4", Order(cut));
        Assert.Equal(0, calls); // nothing is raised while it is held
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, " ", false));
        Assert.Equal(1, calls);
        Assert.Contains("position 3 of 4", cut.Find("[role=status]").TextContent);
        Assert.All(cut.FindAll(".lumeo-shr-row"), r => Assert.False(r.HasAttribute("data-grabbed")));
    }

    [Fact]
    public async Task Dropping_Where_It_Started_Raises_Nothing()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        var id = IdOf(cut, "Row 3");
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "Enter", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "ArrowUp", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "ArrowDown", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "Enter", false));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Escape_Puts_The_List_Back_Without_A_Callback()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        var id = IdOf(cut, "Row 1");
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "Enter", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "ArrowDown", false));
        Assert.Equal("Row 2,Row 1,Row 3,Row 4", Order(cut));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(id, "Escape", false));
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
        Assert.Equal(0, calls);
        Assert.All(cut.FindAll(".lumeo-shr-row"), r => Assert.False(r.HasAttribute("data-grabbed")));
    }

    [Fact]
    public async Task Escape_Without_A_Grab_Is_Ignored()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 1"), "Escape", false));
        Assert.Equal("", cut.Find("[role=status]").TextContent.Trim());
    }

    [Fact]
    public async Task Disabled_Ignores_Every_Key_And_Drag_Result()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.Disabled, true).Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(1, "ArrowDown", true));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(1, "Enter", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(1, "Delete", false));
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 4, 3, 2, 1 }));
        Assert.Equal(0, calls);
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "shred");
    }

    // ---------------------------------------------------------------- shredding

    [Fact]
    public async Task Delete_Feeds_The_Row_To_The_Module_And_Backspace_Does_Too()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 2"), "Delete", false));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 3"), "Backspace", false));
        var keys = _module.Invocations.Where(i => i.Identifier == "shred").Select(i => (int)i.Arguments[1]!).ToList();
        Assert.Equal(new[] { 2, 3 }, keys);
        // the row stays until the rollers have it
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task A_Shredded_Row_Raises_OnShred_Leaves_The_List_And_Is_Announced()
    {
        Row? shredded = null;
        var cut = Render(p => p.Add(c => c.OnShred, Cb<Row>(this, r => shredded = r)));
        await Shred(cut, IdOf(cut, "Row 2"), "Row 2");
        Assert.Equal(2, shredded!.Id);
        Assert.Equal("Row 1,Row 3,Row 4", Order(cut));
        Assert.Contains("Shredded: Row 2", cut.Find("[role=status]").TextContent);
        // a late duplicate callback is harmless
        await Shred(cut, 2, "Row 2");
        Assert.Equal("Row 1,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task The_Parent_Removing_The_Item_After_OnShred_Keeps_The_List_Consistent()
    {
        var rows = Rows();
        var cut = Render(p => p.Add(c => c.OnShred, Cb<Row>(this, r => rows.Remove(r))), rows);
        await Shred(cut, IdOf(cut, "Row 1"), "Row 1");
        cut.Render(p => p.Add(c => c.Items, rows).Add(c => c.KeySelector, r => r.Id).Add(c => c.ItemTemplate, r => b => b.AddContent(0, r.Title)));
        Assert.Equal("Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task Keyboard_Delete_Moves_Focus_To_A_Neighbour_Once_The_Row_Is_Gone()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(IdOf(cut, "Row 2"), "Delete", false));
        await Shred(cut, 2, "Row 2");
        Assert.Contains(_module.Invocations, i => i.Identifier == "focusRow" && (int)i.Arguments[1]! == 3);
    }

    [Fact]
    public async Task Public_ShredAsync_Feeds_The_Matching_Row()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.ShredAsync(new Row(3, "ignored")));
        Assert.Contains(_module.Invocations, i => i.Identifier == "shred" && (int)i.Arguments[1]! == 3);
    }

    [Fact]
    public async Task LoopAfterDelete_Keeps_The_Item_And_Brings_The_Row_Back()
    {
        var shredded = 0;
        var cut = Render(p => p.Add(c => c.LoopAfterDelete, true).Add(c => c.OnShred, Cb<Row>(this, _ => shredded++)));
        await Shred(cut, 2, "Row 2");
        Assert.Equal(1, shredded);
        Assert.Equal(3, cut.FindAll(".lumeo-shr-row").Count);
        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll(".lumeo-shr-row").Count), TimeSpan.FromSeconds(3));
        Assert.Equal(new[] { "Row 1", "Row 2", "Row 3", "Row 4" }, cut.FindAll(".lumeo-shr-row").Select(r => r.TextContent.Trim()).OrderBy(t => t).ToArray());
    }

    [Fact]
    public async Task Loop_Brings_All_Rows_Back_After_The_Last_One_Is_Shredded()
    {
        var shredded = 0;
        var cut = Render(p => p.Add(c => c.Loop, true).Add(c => c.OnShred, Cb<Row>(this, _ => shredded++)), Rows(2));
        await Shred(cut, 2, "Row 2");
        Assert.Single(cut.FindAll(".lumeo-shr-row"));
        await Shred(cut, 1, "Row 1");
        Assert.Empty(cut.FindAll(".lumeo-shr-row"));
        Assert.Equal(2, shredded);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".lumeo-shr-row").Count), TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task AutoAnimate_Shreds_The_Bottom_Row_First_Through_The_Module()
    {
        Render(p => p.Add(c => c.AutoAnimate, true));
        for (var i = 0; i < 80 && !_module.Invocations.Any(x => x.Identifier == "shred"); i++) await Task.Delay(50);
        Assert.Equal(4, (int)_module.Invocations.First(x => x.Identifier == "shred").Arguments[1]!);
    }

    [Fact]
    public async Task AutoAnimate_Reports_OnShred_And_Keeps_The_Items()
    {
        var shredded = new List<int>();
        var cut = Render(p => p.Add(c => c.AutoAnimate, true).Add(c => c.OnShred, Cb<Row>(this, r => shredded.Add(r.Id))));
        await Shred(cut, 4, "Row 4");
        Assert.Equal(new[] { 4 }, shredded);
        Assert.Equal("Row 1,Row 2,Row 3", Order(cut)); // hidden while it plays, the item is still the parent's
    }

    // ---------------------------------------------------------------- forged JS callbacks

    [Fact]
    public async Task Forged_Shred_Result_For_An_Unapproved_Id_Is_Ignored()
    {
        var shredded = 0;
        var cut = Render(p => p.Add(c => c.OnShred, Cb<Row>(this, _ => shredded++)));
        await cut.InvokeAsync(() => cut.Instance.OnRowShredded(2, "Row 2"));
        await cut.InvokeAsync(() => cut.Instance.OnRowShredded(999, "x"));
        Assert.Equal(0, shredded);
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task An_Approved_Shred_Is_Accepted_Once_Only()
    {
        var shredded = 0;
        var cut = Render(p => p.Add(c => c.OnShred, Cb<Row>(this, _ => shredded++)));
        await cut.InvokeAsync(() => cut.Instance.OnShredStarted(2));
        await cut.InvokeAsync(() => cut.Instance.OnRowShredded(2, "Row 2"));
        await cut.InvokeAsync(() => cut.Instance.OnRowShredded(2, "Row 2"));
        Assert.Equal(1, shredded);
    }

    [Fact]
    public async Task Shred_Approval_And_Result_Are_Ignored_While_Disabled()
    {
        var shredded = 0;
        var cut = Render(p => p.Add(c => c.Disabled, true).Add(c => c.OnShred, Cb<Row>(this, _ => shredded++)));
        await Shred(cut, 2, "Row 2");
        Assert.Equal(0, shredded);
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task Forged_Reorder_With_Duplicate_Ids_Is_Ignored()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnReorder, Cb<IReadOnlyList<Row>>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 1, 1, 3, 4 }));
        Assert.Equal(0, calls);
        Assert.Equal("Row 1,Row 2,Row 3,Row 4", Order(cut));
    }

    [Fact]
    public async Task Key_Callback_For_An_Unknown_Id_Does_Nothing()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(999, "Delete", false));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "shred");
    }

    // ---------------------------------------------------------------- module + disposal

    [Fact]
    public void Mounting_Inits_The_Module_With_Clamped_Options()
    {
        Render(p => p.Add(c => c.StripWidth, 0).Add(c => c.Curl, 99).Add(c => c.FeedSpeed, 1).Add(c => c.Lift, 5).Add(c => c.DragTilt, 99).Add(c => c.AutoFeed, false).Add(c => c.Bite, 9999));
        Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "import"
            && i.Arguments.Any(a => a is string s && s.StartsWith("./_content/Lumeo.Motion/js/shredder.js")));
        var o = (Dictionary<string, object?>)_module.Invocations.First(i => i.Identifier == "init").Arguments[4]!;
        Assert.Equal(2.0, (double)o["stripWidth"]!);
        Assert.Equal(3.0, (double)o["curl"]!);
        Assert.Equal(20.0, (double)o["feedSpeed"]!);
        Assert.Equal(1.3, (double)o["lift"]!);
        Assert.Equal(30.0, (double)o["dragTilt"]!);
        Assert.Equal(false, o["autoFeed"]);
        Assert.Equal(200, (int)o["bite"]!);
    }

    [Fact]
    public void Changing_An_Option_Pushes_An_Update()
    {
        var cut = Render();
        cut.Render(p => p.Add(c => c.Items, Rows()).Add(c => c.KeySelector, r => r.Id).Add(c => c.Curl, 2.5));
        var update = _module.Invocations.Last(i => i.Identifier == "update");
        Assert.Equal(2.5, (double)((Dictionary<string, object?>)update.Arguments[1]!)["curl"]!);
    }

    [Fact]
    public async Task Disposal_Disposes_The_Module_Stops_Auto_Play_And_Ignores_Late_Callbacks()
    {
        var shredded = 0;
        var cut = Render(p => p.Add(c => c.AutoAnimate, true).Add(c => c.OnShred, Cb<Row>(this, _ => shredded++)));
        await cut.Instance.DisposeAsync();
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
        await Shred(cut, 4, "Row 4");
        await cut.InvokeAsync(() => cut.Instance.OnReorderKeys(new[] { 4, 3, 2, 1 }));
        await cut.InvokeAsync(() => cut.Instance.OnRowKey(1, "Delete", false));
        Assert.Equal(0, shredded);
    }
}
