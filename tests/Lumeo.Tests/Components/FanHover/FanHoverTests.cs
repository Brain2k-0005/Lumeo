using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.FanHoverTests;

/// <summary>
/// The fan, the dimming and the stagger are CSS; here the .NET side is covered: markup, the per-card angle and delay maths,
/// parameter clamping into the style variables, captions, links and the open-deck callback.
/// </summary>
public class FanHoverTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public FanHoverTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static L.FanHover.Deck Deck(string label, int cards, Action<Dictionary<string, object?>>? _ = null)
        => new() { Label = label, Images = Enumerable.Range(0, cards).Select(i => $"img/{label}-{i}.jpg").ToList() };

    private static IReadOnlyList<L.FanHover.Deck> Decks(params (string label, int cards)[] d) => d.Select(x => Deck(x.label, x.cards)).ToList();

    private IRenderedComponent<L.FanHover> Render(IReadOnlyList<L.FanHover.Deck>? decks, Action<ComponentParameterCollectionBuilder<L.FanHover>>? p = null)
        => _ctx.Render<L.FanHover>(b =>
        {
            if (decks is not null) b.Add(c => c.Decks, decks);
            p?.Invoke(b);
        });

    private static string Style(IRenderedComponent<L.FanHover> cut) => cut.Find("[data-slot='fan-hover']").GetAttribute("style") ?? "";

    private static string CardStyle(IRenderedComponent<L.FanHover> cut, int deck, int face)
        => cut.FindAll(".lumeo-fh-item")[deck].QuerySelector($".lumeo-fh-card[data-face='{face}']")!.GetAttribute("style")!;

    // ---- markup -------------------------------------------------------------------

    [Fact]
    public void Without_Decks_It_Renders_An_Empty_List()
    {
        var cut = Render(null);
        var root = cut.Find("[data-slot='fan-hover']");
        Assert.Equal("list", root.GetAttribute("role"));
        Assert.Empty(cut.FindAll(".lumeo-fh-item"));
        var empty = Render(Array.Empty<L.FanHover.Deck>());
        Assert.Empty(empty.FindAll(".lumeo-fh-item"));
    }

    [Fact]
    public void The_List_Has_The_Localised_Default_Name_And_AriaLabel_Overrides_It()
    {
        Assert.Equal("Collections", Render(Decks(("a", 2))).Find("[data-slot='fan-hover']").GetAttribute("aria-label"));
        var named = Render(Decks(("a", 2)), p => p.Add(c => c.AriaLabel, "Albums"));
        Assert.Equal("Albums", named.Find("[data-slot='fan-hover']").GetAttribute("aria-label"));
    }

    [Fact]
    public void Each_Deck_Is_A_Focusable_Labelled_Group_In_A_List_Item()
    {
        var cut = Render(Decks(("Harbour", 3), ("Ridge", 2)));
        var items = cut.FindAll(".lumeo-fh-item");
        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.Equal("listitem", i.GetAttribute("role")));
        var deck = items[0].QuerySelector(".lumeo-fh-deck")!;
        Assert.Equal("group", deck.GetAttribute("role"));
        Assert.Equal("0", deck.GetAttribute("tabindex"));
        Assert.Equal("Harbour", deck.GetAttribute("aria-label"));
        Assert.Equal("div", deck.TagName.ToLowerInvariant());
    }

    [Fact]
    public void A_Deck_With_An_Href_Is_A_Link_Named_After_Its_Label()
    {
        var decks = new List<L.FanHover.Deck> { new() { Label = "Spring", Href = "/albums/spring", Images = new[] { "a.jpg" } } };
        var cut = Render(decks);
        var link = cut.Find("a.lumeo-fh-deck");
        Assert.Equal("/albums/spring", link.GetAttribute("href"));
        Assert.Equal("Spring", link.GetAttribute("aria-label"));
        Assert.Null(link.GetAttribute("tabindex"));                        // a link is focusable by itself
    }

    [Fact]
    public void Images_Come_First_Then_Faces_And_Blank_Urls_Are_Skipped()
    {
        var decks = new List<L.FanHover.Deck>
        {
            new()
            {
                Label = "Mixed",
                Images = new[] { "one.jpg", "", "  ", "two.jpg" },
                Faces = new List<L.FanHover.Face> { new("three.jpg", "Third"), new(Content: b => b.AddMarkupContent(0, "<em class='note'>hi</em>")) },
            },
        };
        var cut = Render(decks);
        var cards = cut.FindAll(".lumeo-fh-card");
        Assert.Equal(4, cards.Count);
        var byFace = cards.OrderBy(c => int.Parse(c.GetAttribute("data-face")!)).ToList();
        Assert.Equal("one.jpg", byFace[0].QuerySelector("img")!.GetAttribute("src"));
        Assert.Equal("two.jpg", byFace[1].QuerySelector("img")!.GetAttribute("src"));
        Assert.Equal("Third", byFace[2].QuerySelector("img")!.GetAttribute("alt"));
        Assert.Null(byFace[3].QuerySelector("img"));
        Assert.Equal("hi", byFace[3].QuerySelector("em.note")!.TextContent);
    }

    [Fact]
    public void Images_Are_Decorative_Unless_Given_Alt_Text()
    {
        var cut = Render(Decks(("a", 1)));
        Assert.Equal(string.Empty, cut.Find(".lumeo-fh-img").GetAttribute("alt"));
    }

    [Fact]
    public void An_Image_And_Content_Can_Share_A_Card()
    {
        var decks = new List<L.FanHover.Deck>
        {
            new() { Label = "x", Faces = new List<L.FanHover.Face> { new("cover.jpg", "", b => b.AddMarkupContent(0, "<b class='over'>over</b>")) } },
        };
        var cut = Render(decks);
        Assert.NotNull(cut.Find(".lumeo-fh-card img.lumeo-fh-img"));
        Assert.Equal("over", cut.Find(".lumeo-fh-card .lumeo-fh-face b.over").TextContent);
    }

    [Fact]
    public void Decks_And_Cards_Are_Capped()
    {
        var many = Enumerable.Range(0, L.FanHover.MaxDecks + 10).Select(i => Deck($"d{i}", 1)).ToList();
        Assert.Equal(L.FanHover.MaxDecks, Render(many).FindAll(".lumeo-fh-item").Count);
        var deep = Render(Decks(("deep", L.FanHover.MaxFaces + 20)));
        Assert.Equal(L.FanHover.MaxFaces, deep.FindAll(".lumeo-fh-card").Count);
    }

    // ---- geometry ---------------------------------------------------------------------

    [Fact]
    public void Cards_Fan_Evenly_Across_The_Spread_With_The_Cover_On_One_Side()
    {
        var cut = Render(Decks(("a", 3)), p => p.Add(c => c.Spread, 30));
        Assert.Contains("--fh-a:15deg;", CardStyle(cut, 0, 0));
        Assert.Contains("--fh-a:0deg;", CardStyle(cut, 0, 1));
        Assert.Contains("--fh-a:-15deg;", CardStyle(cut, 0, 2));
    }

    [Fact]
    public void A_Negative_Spread_Reverses_The_Fan()
    {
        var cut = Render(Decks(("a", 3)), p => p.Add(c => c.Spread, -30));
        Assert.Contains("--fh-a:-15deg;", CardStyle(cut, 0, 0));
        Assert.Contains("--fh-a:15deg;", CardStyle(cut, 0, 2));
    }

    [Fact]
    public void A_Lone_Card_Does_Not_Tilt_And_The_Spread_Is_Clamped()
    {
        Assert.Contains("--fh-a:0deg;", CardStyle(Render(Decks(("a", 1))), 0, 0));
        var wild = Render(Decks(("a", 2)), p => p.Add(c => c.Spread, 9000));
        Assert.Contains("--fh-a:60deg;", CardStyle(wild, 0, 0));       // clamped to 120 in total: the first of two cards leans 60
        var nan = Render(Decks(("a", 2)), p => p.Add(c => c.Spread, double.NaN));
        Assert.Contains("--fh-a:13.5deg;", CardStyle(nan, 0, 0));          // falls back to the default 27
    }

    [Fact]
    public void Cards_Start_From_The_Back_With_The_Stagger_And_The_Cover_Is_On_Top()
    {
        var cut = Render(Decks(("a", 3)), p => p.Add(c => c.Stagger, 0.1));
        Assert.Contains("--fh-d:0.2s;", CardStyle(cut, 0, 0));             // the cover moves last
        Assert.Contains("--fh-d:0s;", CardStyle(cut, 0, 2));               // the back card first
        Assert.Contains("z-index:3;", CardStyle(cut, 0, 0));
        Assert.Contains("z-index:1;", CardStyle(cut, 0, 2));
    }

    [Fact]
    public void Layer_Sheets_Are_Rendered_Behind_Each_Cover_And_Capped()
    {
        Assert.Equal(6, Render(Decks(("a", 2))).FindAll(".lumeo-fh-layer").Count);
        Assert.Empty(Render(Decks(("a", 2)), p => p.Add(c => c.Layers, 0)).FindAll(".lumeo-fh-layer"));
        var capped = Render(Decks(("a", 2)), p => p.Add(c => c.Layers, 99));
        Assert.Equal(16, capped.FindAll(".lumeo-fh-layer").Count);
        Assert.Contains("--lumeo-fh-layers:16;", Style(capped));
        Assert.Empty(Render(Decks(("a", 2)), p => p.Add(c => c.Layers, -4)).FindAll(".lumeo-fh-layer"));
        Assert.All(cutLayers(Render(Decks(("a", 2)))), l => Assert.Equal("true", l.GetAttribute("aria-hidden")));

        static IEnumerable<AngleSharp.Dom.IElement> cutLayers(IRenderedComponent<L.FanHover> c) => c.FindAll(".lumeo-fh-layer");
    }

    // ---- parameters ----------------------------------------------------------------------

    [Fact]
    public void Look_Parameters_Become_Clamped_Style_Variables()
    {
        var cut = Render(Decks(("a", 2)), p =>
        {
            p.Add(c => c.AspectRatio, 2);
            p.Add(c => c.BorderRadius, 20);
            p.Add(c => c.Gap, 40);
            p.Add(c => c.Lift, 16);
            p.Add(c => c.DimOpacity, 0.25);
            p.Add(c => c.Blur, 5);
            p.Add(c => c.LayerStep, 8);
            p.Add(c => c.MaxDeckWidth, 400);
        });
        var s = Style(cut);
        Assert.Contains("--lumeo-fh-aspect:2;", s);
        Assert.Contains("--lumeo-fh-radius:20px;", s);
        Assert.Contains("--lumeo-fh-gap:40px;", s);
        Assert.Contains("--lumeo-fh-lift:16px;", s);
        Assert.Contains("--lumeo-fh-dim:0.25;", s);
        Assert.Contains("--lumeo-fh-blur:5px;", s);
        Assert.Contains("--lumeo-fh-layer-step:8px;", s);
        Assert.Contains("--lumeo-fh-max:400px;", s);

        var wild = Style(Render(Decks(("a", 2)), p =>
        {
            p.Add(c => c.AspectRatio, 0);
            p.Add(c => c.Gap, -5);
            p.Add(c => c.DimOpacity, 3);
            p.Add(c => c.Blur, 1000);
            p.Add(c => c.MaxDeckWidth, 1);
        }));
        Assert.Contains("--lumeo-fh-aspect:0.3;", wild);
        Assert.Contains("--lumeo-fh-gap:0px;", wild);
        Assert.Contains("--lumeo-fh-dim:1;", wild);
        Assert.Contains("--lumeo-fh-blur:20px;", wild);
        Assert.Contains("--lumeo-fh-max:80px;", wild);
    }

    [Fact]
    public void A_Caller_Style_Is_Merged_With_The_Component_Variables()
    {
        var cut = _ctx.Render<L.FanHover>(b => b
            .Add(c => c.Decks, Decks(("a", 2)))
            .AddUnmatched("style", "--lumeo-fan-hover-card: red")
            .AddUnmatched("data-test", "yes")
            .Add(c => c.Class, "mine"));
        var root = cut.Find("[data-slot='fan-hover']");
        Assert.Contains("--lumeo-fh-gap:24px;", Style(cut));
        Assert.Contains("--lumeo-fan-hover-card: red", Style(cut));
        Assert.Equal("yes", root.GetAttribute("data-test"));
        Assert.Contains("mine", root.ClassList);
        Assert.Contains("lumeo-fan-hover", root.ClassList);
    }

    [Fact]
    public void AnimateIn_Is_A_Data_Attribute_That_Can_Be_Turned_Off()
    {
        Assert.Equal("true", Render(Decks(("a", 1))).Find("[data-slot='fan-hover']").GetAttribute("data-animate"));
        var off = Render(Decks(("a", 1)), p => p.Add(c => c.AnimateIn, false));
        Assert.Null(off.Find("[data-slot='fan-hover']").GetAttribute("data-animate"));
    }

    // ---- caption ----------------------------------------------------------------------------

    [Fact]
    public void The_Caption_Shows_Label_Detail_And_A_Localised_Count()
    {
        var decks = new List<L.FanHover.Deck> { new() { Label = "Harbour", Detail = "Low tide", Images = new[] { "a", "b", "c" } } };
        var cut = Render(decks);
        Assert.Equal("Harbour", cut.Find(".lumeo-fh-label").TextContent);
        Assert.Equal("Low tide", cut.Find(".lumeo-fh-detail").TextContent);
        Assert.Equal("3 items", cut.Find(".lumeo-fh-count").TextContent);
    }

    [Fact]
    public void The_Count_Can_Be_Overridden_Or_Hidden()
    {
        Assert.Equal("120 items", Render(new List<L.FanHover.Deck> { new() { Label = "x", Images = new[] { "a" }, Count = 120 } }).Find(".lumeo-fh-count").TextContent);
        Assert.Empty(Render(new List<L.FanHover.Deck> { new() { Label = "x", Images = new[] { "a" }, Count = -1 } }).FindAll(".lumeo-fh-count"));
        Assert.Empty(Render(new List<L.FanHover.Deck> { new() { Label = "x" } }).FindAll(".lumeo-fh-count"));   // no cards, no count
    }

    [Fact]
    public void ShowCaption_False_Hides_The_Caption_And_Footer_Replaces_It()
    {
        var hidden = Render(new List<L.FanHover.Deck> { new() { Label = "x", Images = new[] { "a" }, ShowCaption = false } });
        Assert.Empty(hidden.FindAll(".lumeo-fh-caption"));
        var footer = Render(new List<L.FanHover.Deck>
        {
            new() { Label = "x", Images = new[] { "a" }, Footer = b => b.AddMarkupContent(0, "<span class='mine'>custom</span>") },
        });
        Assert.Equal("custom", footer.Find(".lumeo-fh-caption .mine").TextContent);
        Assert.Empty(footer.FindAll(".lumeo-fh-label"));
    }

    // ---- active deck callback -----------------------------------------------------------------

    private IRenderedComponent<L.FanHover> WithCallback(List<int?> log)
        => Render(Decks(("a", 2), ("b", 2), ("c", 2)), p => p.Add(c => c.OnActiveChanged, EventCallback.Factory.Create<int?>(this, v => log.Add(v))));

    [Fact]
    public void Hover_Reports_The_Open_Deck_And_Null_When_The_Row_Returns_To_Rest()
    {
        var log = new List<int?>();
        var cut = WithCallback(log);
        var items = cut.FindAll(".lumeo-fh-item");
        items[1].MouseEnter();
        items[1].MouseLeave();
        Assert.Equal(new int?[] { 1, null }, log);
    }

    [Fact]
    public void Moving_Between_Decks_Reports_Each_Open_Deck_Without_A_Rest_In_Between()
    {
        var log = new List<int?>();
        var cut = WithCallback(log);
        var items = cut.FindAll(".lumeo-fh-item");
        items[0].MouseEnter();
        items[1].MouseEnter();
        items[0].MouseLeave();                                             // the late leave of the first deck must not close the second
        Assert.Equal(new int?[] { 0, 1 }, log);
    }

    [Fact]
    public void Keyboard_Focus_Opens_A_Deck_Too_And_Hover_Wins_While_Both_Apply()
    {
        var log = new List<int?>();
        var cut = WithCallback(log);
        var items = cut.FindAll(".lumeo-fh-item");
        items[2].FocusIn();
        items[0].MouseEnter();
        items[0].MouseLeave();                                             // back to the focused deck
        items[2].FocusOut();
        Assert.Equal(new int?[] { 2, 0, 2, null }, log);
    }

    [Fact]
    public void Without_A_Callback_No_Handlers_Are_Attached()
    {
        var cut = Render(Decks(("a", 2)));
        Assert.DoesNotContain("onmouseenter", cut.Markup);
        Assert.DoesNotContain("onfocusin", cut.Markup);
        var withCb = WithCallback(new List<int?>());
        Assert.Contains("onmouseenter", withCb.Markup);
    }

    [Fact]
    public void Replacing_The_Decks_Drops_State_Of_Decks_That_No_Longer_Exist()
    {
        var log = new List<int?>();
        var cut = WithCallback(log);
        cut.FindAll(".lumeo-fh-item")[2].MouseEnter();
        cut.Render(p => p.Add(c => c.Decks, Decks(("a", 2))));
        Assert.Single(cut.FindAll(".lumeo-fh-item"));
        cut.FindAll(".lumeo-fh-item")[0].MouseEnter();
        Assert.Equal(new int?[] { 2, 0 }, log);
    }
}
