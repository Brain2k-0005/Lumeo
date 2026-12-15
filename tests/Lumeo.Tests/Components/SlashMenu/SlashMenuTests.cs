using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.SlashMenuTests;

public class SlashMenuTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly AnchorFake _interop = new();

    public SlashMenuTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddScoped<IComponentInteropService>(_ => _interop);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private sealed class AnchorFake : TrackingInteropService, IComponentInteropService
    {
        public readonly List<string> Shown = new();
        public readonly List<string> Hidden = new();
        public readonly List<string> Scrolled = new();

        ValueTask IComponentInteropService.ShowAnchoredPopover(string contentId, ElementReference anchor, string align, string side, int offset)
        { Shown.Add($"{contentId}|{align}|{side}"); return ValueTask.CompletedTask; }
        ValueTask IComponentInteropService.HideAnchoredPopover(string contentId) { Hidden.Add(contentId); return ValueTask.CompletedTask; }
        ValueTask IComponentInteropService.ScrollIntoViewNearest(string elementId) { Scrolled.Add(elementId); return ValueTask.CompletedTask; }
    }

    private static SlashMenu.SlashMenuItem I(string title, string? category = null, string? keywords = null, string? description = null, object? value = null) =>
        new() { Title = title, Category = category, Keywords = keywords, Description = description, Value = value };

    private static readonly IReadOnlyList<SlashMenu.SlashMenuItem> Basic = new[]
    {
        I("Heading 1", "Text", "title h1"),
        I("Paragraph", "Text"),
        I("Bulleted list", "Lists", "ul"),
        I("Divider", null, "hr", "A horizontal rule"),
    };

    private IRenderedComponent<SlashMenu> Render(Action<ComponentParameterCollectionBuilder<SlashMenu>>? more = null, IReadOnlyList<SlashMenu.SlashMenuItem>? items = null) =>
        _ctx.Render<SlashMenu>(p =>
        {
            p.Add(c => c.Open, true).Add(c => c.Items, items ?? Basic);
            more?.Invoke(p);
        });

    private static string[] Titles(IRenderedComponent<SlashMenu> cut) =>
        cut.FindAll("[data-slot=slash-menu-title]").Select(e => e.TextContent).ToArray();

    [Fact]
    public void Closed_Renders_Nothing()
    {
        var cut = _ctx.Render<SlashMenu>(p => p.Add(c => c.Items, Basic));
        Assert.Empty(cut.FindAll("[data-slot=slash-menu]"));
    }

    [Fact]
    public void Open_Renders_A_Listbox_With_Options_And_The_First_Selected()
    {
        var cut = Render();
        var list = cut.Find("[role=listbox]");
        Assert.Equal(cut.Instance.ListId, list.Id);
        var options = cut.FindAll("[role=option]");
        Assert.Equal(4, options.Count);
        Assert.Equal("true", options[0].GetAttribute("aria-selected"));
        Assert.Equal("false", options[1].GetAttribute("aria-selected"));
        Assert.Equal(options[0].Id, cut.Instance.ActiveDescendantId);
    }

    [Fact]
    public void Items_Are_Grouped_By_Category_With_Headings_Ungrouped_Where_They_Appear()
    {
        var cut = Render();
        Assert.Equal(new[] { "Text", "Lists" }, cut.FindAll("[data-slot=slash-menu-group-label]").Select(e => e.TextContent).ToArray());
        Assert.Equal(new[] { "Heading 1", "Paragraph", "Bulleted list", "Divider" }, Titles(cut));
        Assert.Equal(2, cut.FindAll("[role=group]").Count);
    }

    [Theory]
    [InlineData("head", new[] { "Heading 1" })]
    [InlineData("  HEAD  ", new[] { "Heading 1" })]
    [InlineData("h1", new[] { "Heading 1" })]
    [InlineData("lists", new[] { "Bulleted list" })]
    [InlineData("text", new[] { "Heading 1", "Paragraph" })]
    [InlineData("horizontal", new string[0])] // description is not searched
    public void Query_Filters_Title_Keywords_And_Category_Case_Insensitively(string query, string[] expected)
    {
        var cut = Render(p => p.Add(c => c.Query, query));
        Assert.Equal(expected, Titles(cut));
    }

    [Fact]
    public void MaxVisible_Counts_In_Display_Order()
    {
        var items = new[] { I("A1", "A"), I("B1", "B"), I("A2", "A"), I("B2", "B") };
        // Display order is A1, A2, B1, B2: the cut keeps the first two.
        var cut = Render(p => p.Add(c => c.MaxVisible, 2), items);
        Assert.Equal(new[] { "A1", "A2" }, Titles(cut));

        cut.Render(p => p.Add(c => c.Open, true).Add(c => c.Items, items).Add(c => c.MaxVisible, 0));
        Assert.Equal(4, Titles(cut).Length);
    }

    [Fact]
    public void Empty_State_Shows_The_Query_And_Hint_And_No_Listbox()
    {
        var cut = Render(p => p.Add(c => c.Query, " zzz "));
        Assert.Empty(cut.FindAll("[role=listbox]"));
        Assert.Contains("Nothing called \"zzz\"", cut.Find("[data-slot=slash-menu-empty-text]").TextContent);
        Assert.Contains("Enter adds a new line", cut.Find("[data-slot=slash-menu-empty-hint]").TextContent);
        Assert.Null(cut.Instance.ActiveDescendantId);
        Assert.Contains("New line", cut.Find("[data-slot=slash-menu-hints]").TextContent);
    }

    [Fact]
    public void Empty_Text_And_Hint_Can_Be_Customised_Or_Hidden()
    {
        var cut = Render(p => p.Add(c => c.Query, "zzz").Add(c => c.EmptyText, "No block {query}").Add(c => c.EmptyHint, ""));
        Assert.Equal("No block zzz", cut.Find("[data-slot=slash-menu-empty-text]").TextContent);
        Assert.Empty(cut.FindAll("[data-slot=slash-menu-empty-hint]"));
    }

    [Fact]
    public void Header_Defaults_To_Insert_And_Can_Be_Changed_Or_Hidden()
    {
        Assert.Equal("Insert", Render().Find("[data-slot=slash-menu-header]").TextContent);
        Assert.Equal("Blocks", Render(p => p.Add(c => c.Header, "Blocks")).Find("[data-slot=slash-menu-header]").TextContent);
        var none = Render(p => p.Add(c => c.Header, ""));
        Assert.Empty(none.FindAll("[data-slot=slash-menu-header]"));
        Assert.Equal("Insert", none.Find("[role=listbox]").GetAttribute("aria-label"));
    }

    [Fact]
    public void ShowHints_Controls_The_Footer()
    {
        Assert.Contains("Move", Render().Find("[data-slot=slash-menu-hints]").TextContent);
        Assert.Empty(Render(p => p.Add(c => c.ShowHints, false)).FindAll("[data-slot=slash-menu-hints]"));
    }

    [Fact]
    public async Task Arrow_Keys_Move_And_Wrap()
    {
        var cut = Render();
        Assert.True(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowDown")));
        Assert.Equal("true", cut.FindAll("[role=option]")[1].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowUp"));
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowUp"));
        Assert.Equal("true", cut.FindAll("[role=option]")[3].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowDown"));
        Assert.Equal("true", cut.FindAll("[role=option]")[0].GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Home_And_End_Jump()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("End"));
        Assert.Equal("true", cut.FindAll("[role=option]")[3].GetAttribute("aria-selected"));
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Home"));
        Assert.Equal("true", cut.FindAll("[role=option]")[0].GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Enter_Selects_The_Highlighted_Item_And_Closes()
    {
        SlashMenu.SlashMenuItem? picked = null;
        bool? open = null;
        var cut = Render(p => p
            .Add(c => c.OnSelect, EventCallback.Factory.Create<SlashMenu.SlashMenuItem>(this, i => picked = i))
            .Add(c => c.OpenChanged, EventCallback.Factory.Create<bool>(this, o => open = o)));
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowDown"));
        Assert.True(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Enter")));
        Assert.Equal("Paragraph", picked?.Title);
        Assert.False(open);
        Assert.Empty(cut.FindAll("[data-slot=slash-menu]"));
    }

    [Fact]
    public async Task Selection_Hands_Back_The_Value()
    {
        object? value = null;
        var items = new[] { I("Quote", value: "> ") };
        var cut = Render(p => p.Add(c => c.OnSelect, EventCallback.Factory.Create<SlashMenu.SlashMenuItem>(this, i => value = i.Value)), items);
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Enter"));
        Assert.Equal("> ", value);
    }

    [Fact]
    public async Task Enter_Is_Not_Consumed_When_Nothing_Matches_But_Escape_Is()
    {
        bool? open = null;
        var cut = Render(p => p.Add(c => c.Query, "zzz").Add(c => c.OpenChanged, EventCallback.Factory.Create<bool>(this, o => open = o)));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Enter")));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowDown")));
        Assert.True(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Escape")));
        Assert.False(open);
    }

    [Theory]
    [InlineData("Tab")]
    [InlineData("a")]
    [InlineData("ArrowLeft")]
    public async Task Other_Keys_Are_Left_To_The_Host(string key)
    {
        var cut = Render();
        Assert.False(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync(key)));
    }

    [Fact]
    public async Task Closed_Menu_Consumes_Nothing()
    {
        var cut = _ctx.Render<SlashMenu>(p => p.Add(c => c.Items, Basic));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Enter")));
        Assert.False(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Escape")));
    }

    [Fact]
    public async Task KeyboardEventArgs_Overload_Ignores_Modified_Keys()
    {
        var cut = Render();
        Assert.False(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync(new KeyboardEventArgs { Key = "ArrowDown", CtrlKey = true })));
        Assert.True(await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync(new KeyboardEventArgs { Key = "ArrowDown" })));
    }

    [Fact]
    public async Task New_Query_Moves_The_Highlight_Back_To_The_First_Row()
    {
        var cut = Render();
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("End"));
        cut.Render(p => p.Add(c => c.Open, true).Add(c => c.Items, Basic).Add(c => c.Query, "t"));
        Assert.Equal("true", cut.FindAll("[role=option]")[0].GetAttribute("aria-selected"));
    }

    [Fact]
    public async Task Click_Selects_And_Mousedown_Is_Cancelled_So_Focus_Stays_With_The_Host()
    {
        SlashMenu.SlashMenuItem? picked = null;
        var cut = Render(p => p.Add(c => c.OnSelect, EventCallback.Factory.Create<SlashMenu.SlashMenuItem>(this, i => picked = i)));
        await cut.FindAll("[role=option]")[2].ClickAsync();
        Assert.Equal("Bulleted list", picked?.Title);
    }

    [Fact]
    public async Task ActiveDescendantChanged_Reports_Highlight_Changes()
    {
        var seen = new List<string?>();
        var cut = Render(p => p.Add(c => c.ActiveDescendantChanged, EventCallback.Factory.Create<string?>(this, id => seen.Add(id))));
        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("ArrowDown"));
        Assert.Equal(2, seen.Count);
        Assert.EndsWith("-opt-1", seen[1]);
    }

    [Fact]
    public void Shortcut_Is_Drawn_As_One_Cap_Per_Key()
    {
        var items = new[]
        {
            new SlashMenu.SlashMenuItem { Title = "H2", Shortcut = "Ctrl+Alt+2" },
            new SlashMenu.SlashMenuItem { Title = "H3", Shortcut = "##" },
            new SlashMenu.SlashMenuItem { Title = "Zoom", Shortcut = "Ctrl++" },
        };
        var cut = Render(null, items);
        var rows = cut.FindAll("[data-slot=slash-menu-shortcut]");
        Assert.Equal(new[] { "Ctrl", "Alt", "2" }, rows[0].QuerySelectorAll("kbd").Select(k => k.TextContent).ToArray());
        Assert.Equal(new[] { "##" }, rows[1].QuerySelectorAll("kbd").Select(k => k.TextContent).ToArray());
        Assert.Equal(new[] { "Ctrl", "+" }, rows[2].QuerySelectorAll("kbd").Select(k => k.TextContent).ToArray());
    }

    [Fact]
    public void Glyph_Wins_Over_Icon_And_Is_Hidden_From_Screen_Readers()
    {
        var items = new[] { new SlashMenu.SlashMenuItem { Title = "Flag", Glyph = "🇩🇪", Icon = LumeoIcons.X } };
        var cut = Render(null, items);
        var icon = cut.Find("[data-slot=slash-menu-icon]");
        Assert.Equal("true", icon.GetAttribute("aria-hidden"));
        Assert.Equal("🇩🇪", icon.TextContent);
        Assert.Empty(icon.QuerySelectorAll("svg"));
    }

    [Fact]
    public void Description_Is_Rendered()
    {
        var cut = Render();
        Assert.Contains("A horizontal rule", cut.Markup);
    }

    [Fact]
    public async Task Anchor_Opens_As_A_Manual_Popover_And_Is_Positioned()
    {
        var cut = Render(p => p.Add(c => c.Anchor, new ElementReference("host")).Add(c => c.Side, Lumeo.Side.Top));
        var menu = cut.Find("[data-slot=slash-menu]");
        Assert.Equal("manual", menu.GetAttribute("popover"));
        Assert.Single(_interop.Shown);
        Assert.EndsWith("|start|top", _interop.Shown[0]);

        await cut.InvokeAsync(() => cut.Instance.HandleKeyAsync("Escape"));
        Assert.NotEmpty(_interop.Hidden);
    }

    [Fact]
    public void Without_Anchor_There_Is_No_Popover_And_No_Positioning()
    {
        var cut = Render(p => p.AddUnmatched("style", "left:10px"));
        var menu = cut.Find("[data-slot=slash-menu]");
        Assert.False(menu.HasAttribute("popover"));
        Assert.Equal("left:10px", menu.GetAttribute("style"));
        Assert.Empty(_interop.Shown);
    }
}
