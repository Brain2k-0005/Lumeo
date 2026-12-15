using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.EmojiPickerTests;

public class EmojiPickerTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    private const string Grinning = "\U0001F600";
    private const string ThumbsUp = "\U0001F44D";
    private const string ThumbsUpMedium = "\U0001F44D\U0001F3FD";
    private const string Heart = "❤️";

    public EmojiPickerTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var v = typeof(ComponentInteropService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? typeof(ComponentInteropService).Assembly.GetName().Version?.ToString()
            ?? "0";
        _module = _ctx.JSInterop.SetupModule($"./_content/Lumeo/js/components.js?v={v}");
        _module.Mode = JSRuntimeMode.Loose;
        _ctx.AddLumeoServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.EmojiPicker> Render(Action<ComponentParameterCollectionBuilder<Lumeo.EmojiPicker>>? more = null) =>
        _ctx.Render<Lumeo.EmojiPicker>(p => more?.Invoke(p));

    private static IReadOnlyList<string> Cells(IRenderedComponent<Lumeo.EmojiPicker> cut) =>
        cut.FindAll("[data-slot=emoji-picker-emoji]").Select(e => e.TextContent).ToList();

    private static string ActiveCell(IRenderedComponent<Lumeo.EmojiPicker> cut)
    {
        var cells = cut.FindAll("[data-slot=emoji-picker-emoji]");
        var active = cells.Select((e, i) => (e, i)).Where(x => x.e.GetAttribute("tabindex") == "0").ToList();
        Assert.Single(active);
        return active[0].i.ToString();
    }

    private static Task Key(IRenderedComponent<Lumeo.EmojiPicker> cut, string key, bool ctrl = false)
    {
        cut.Find("[data-slot=emoji-picker-grid]").KeyDown(new KeyboardEventArgs { Key = key, CtrlKey = ctrl });
        return Task.CompletedTask;
    }

    // ---- structure ------------------------------------------------------------------------------------------

    [Fact]
    public void Renders_Search_Category_Toolbar_And_A_Grid()
    {
        var cut = Render();

        Assert.NotNull(cut.Find("input[data-slot=emoji-picker-search]"));
        Assert.Equal("Search emoji", cut.Find("input[data-slot=emoji-picker-search]").GetAttribute("aria-label"));
        Assert.Equal("toolbar", cut.Find("[data-slot=emoji-picker-tabs]").GetAttribute("role"));
        Assert.Equal(9, cut.FindAll("[data-slot=emoji-picker-tab]").Count); // no "frequently used" tab while the list is empty
        Assert.Equal("grid", cut.Find("[data-slot=emoji-picker-grid]").GetAttribute("role"));
        Assert.All(cut.FindAll("[data-slot=emoji-picker-row]"), r => Assert.Equal("row", r.GetAttribute("role")));
        Assert.All(cut.FindAll("[data-slot=emoji-picker-emoji]"), c => Assert.Equal("gridcell", c.GetAttribute("role")));
    }

    [Fact]
    public void Rows_Hold_Eight_Cells_And_Only_One_Cell_Is_A_Tab_Stop()
    {
        var cut = Render();

        var rows = cut.FindAll("[data-slot=emoji-picker-row]");
        Assert.True(rows.Count > 1);
        Assert.Equal(8, rows[0].QuerySelectorAll("[data-slot=emoji-picker-emoji]").Length);
        Assert.Equal(1, cut.FindAll("[data-slot=emoji-picker-emoji]").Count(c => c.GetAttribute("tabindex") == "0"));
        Assert.Equal(Grinning, cut.FindAll("[data-slot=emoji-picker-emoji]")[0].TextContent);
    }

    [Fact]
    public void Cells_Have_The_English_Name_As_Accessible_Name()
    {
        var cut = Render();

        Assert.Equal("grinning face", cut.FindAll("[data-slot=emoji-picker-emoji]")[0].GetAttribute("aria-label"));
    }

    [Fact]
    public void Class_And_Unmatched_Attributes_Reach_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Class, "my-picker").AddUnmatched("data-testid", "pick"));

        var root = cut.Find("[data-slot=emoji-picker]");
        Assert.Contains("my-picker", root.ClassName);
        Assert.Contains("lumeo-emoji-picker", root.ClassName);
        Assert.Equal("pick", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Id_Parameter_Names_The_Root_And_The_Search_Box()
    {
        var cut = Render(p => p.Add(c => c.Id, "ep1"));

        Assert.Equal("ep1", cut.Find("[data-slot=emoji-picker]").Id);
        Assert.Equal("ep1-search", cut.Find("input[data-slot=emoji-picker-search]").Id);
    }

    [Fact]
    public void Switching_Category_Shows_Its_Emoji_And_Marks_The_Tab_Pressed()
    {
        var cut = Render();
        var before = Cells(cut);

        cut.FindAll("[data-slot=emoji-picker-tab]")[8].Click(); // flags

        Assert.NotEqual(before[0], Cells(cut)[0]);
        Assert.Equal("true", cut.FindAll("[data-slot=emoji-picker-tab]")[8].GetAttribute("aria-pressed"));
        Assert.Equal("false", cut.FindAll("[data-slot=emoji-picker-tab]")[0].GetAttribute("aria-pressed"));
        Assert.Contains("\U0001F1E9\U0001F1EA", Cells(cut)); // the German flag is in the set
    }

    // ---- selection --------------------------------------------------------------------------------------------

    [Fact]
    public void Clicking_An_Emoji_Raises_OnSelect_With_It()
    {
        string? picked = null;
        var cut = Render(p => p.Add(c => c.OnSelect, EventCallback.Factory.Create<string>(this, e => picked = e)));

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.Equal(Grinning, picked);
    }

    // ---- search -----------------------------------------------------------------------------------------------

    [Fact]
    public void Search_By_Name_Lists_Matches_And_Announces_The_Count()
    {
        var cut = Render();

        cut.Find("input[data-slot=emoji-picker-search]").Input("thumbs up");

        Assert.Contains(ThumbsUp, Cells(cut));
        Assert.All(cut.FindAll("[data-slot=emoji-picker-emoji]"), c => Assert.Contains("thumbs", c.GetAttribute("aria-label")!, StringComparison.OrdinalIgnoreCase));
        Assert.Matches(@"^\d+ emoji found$", cut.Find("[data-slot=emoji-picker-status]").TextContent.Trim());
        Assert.Equal("false", cut.FindAll("[data-slot=emoji-picker-tab]")[0].GetAttribute("aria-pressed")); // nothing selected while searching
    }

    [Fact]
    public void Search_Matches_Keywords_Not_Just_Names()
    {
        var cut = Render();

        cut.Find("input[data-slot=emoji-picker-search]").Input("cheerful");

        Assert.Contains(Grinning, Cells(cut)); // "grinning face" has the keyword "cheerful"
    }

    [Fact]
    public void Search_Ranks_An_Exact_Name_First()
    {
        var cut = Render();

        cut.Find("input[data-slot=emoji-picker-search]").Input("thumbs up");

        Assert.Equal(ThumbsUp, Cells(cut)[0]);
    }

    [Fact]
    public void Search_Without_Matches_Says_So()
    {
        var cut = Render();

        cut.Find("input[data-slot=emoji-picker-search]").Input("zzzqqqxxx");

        Assert.Empty(Cells(cut));
        Assert.Equal("No emoji found", cut.Find("[data-slot=emoji-picker-status]").TextContent.Trim());
    }

    [Fact]
    public void Clearing_The_Search_Returns_To_The_Category()
    {
        var cut = Render();
        var input = cut.Find("input[data-slot=emoji-picker-search]");
        input.Input("thumbs");

        input.Input("");

        Assert.Equal(Grinning, Cells(cut)[0]);
        Assert.Equal("", cut.Find("[data-slot=emoji-picker-status]").TextContent.Trim());
    }

    [Fact]
    public void Picking_A_Tab_While_Searching_Leaves_The_Search()
    {
        var cut = Render();
        cut.Find("input[data-slot=emoji-picker-search]").Input("thumbs");

        cut.FindAll("[data-slot=emoji-picker-tab]")[0].Click();

        Assert.Equal(Grinning, Cells(cut)[0]);
    }

    // ---- keyboard ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Arrow_Right_And_Left_Move_The_Roving_Cell()
    {
        var cut = Render();

        await Key(cut, "ArrowRight");
        Assert.Equal("1", ActiveCell(cut));
        await Key(cut, "ArrowRight");
        Assert.Equal("2", ActiveCell(cut));
        await Key(cut, "ArrowLeft");
        Assert.Equal("1", ActiveCell(cut));
        await Key(cut, "ArrowLeft");
        await Key(cut, "ArrowLeft");
        Assert.Equal("0", ActiveCell(cut)); // clamps at the start
    }

    [Fact]
    public async Task Arrow_Down_And_Up_Move_A_Whole_Row()
    {
        var cut = Render();

        await Key(cut, "ArrowDown");
        Assert.Equal("8", ActiveCell(cut));
        await Key(cut, "ArrowDown");
        Assert.Equal("16", ActiveCell(cut));
        await Key(cut, "ArrowUp");
        Assert.Equal("8", ActiveCell(cut));
    }

    [Fact]
    public async Task Arrow_Up_From_The_First_Row_Moves_Focus_To_The_Search_Box()
    {
        var cut = Render(p => p.Add(c => c.Id, "kb"));

        await Key(cut, "ArrowUp");

        Assert.Equal("0", ActiveCell(cut));
        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == "kb-search");
    }

    [Fact]
    public async Task Home_And_End_Jump_Within_The_Row_And_With_Ctrl_Within_The_Grid()
    {
        var cut = Render();
        var total = Cells(cut).Count;

        await Key(cut, "ArrowDown");
        await Key(cut, "ArrowRight");
        await Key(cut, "ArrowRight");
        Assert.Equal("10", ActiveCell(cut));
        await Key(cut, "Home");
        Assert.Equal("8", ActiveCell(cut));
        await Key(cut, "End");
        Assert.Equal("15", ActiveCell(cut));
        await Key(cut, "End", ctrl: true);
        Assert.Equal((total - 1).ToString(), ActiveCell(cut));
        await Key(cut, "Home", ctrl: true);
        Assert.Equal("0", ActiveCell(cut));
    }

    [Fact]
    public async Task Moving_The_Roving_Cell_Focuses_It()
    {
        var cut = Render(p => p.Add(c => c.Id, "kb2"));

        await Key(cut, "ArrowRight");

        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == "kb2-c1");
    }

    [Fact]
    public async Task Arrow_Down_From_A_Short_Last_Row_Lands_On_The_Last_Cell_Not_Beyond()
    {
        var cut = Render();
        cut.FindAll("[data-slot=emoji-picker-tab]")[8].Click(); // flags: not a multiple of 8
        var total = Cells(cut).Count;
        Assert.NotEqual(0, total % 8);

        await Key(cut, "End", ctrl: true);
        await Key(cut, "ArrowDown");

        Assert.Equal((total - 1).ToString(), ActiveCell(cut));
    }

    [Fact]
    public void Arrow_Down_In_The_Search_Box_Moves_Focus_Into_The_Grid()
    {
        var cut = Render(p => p.Add(c => c.Id, "kb3"));

        cut.Find("input[data-slot=emoji-picker-search]").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });

        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == "kb3-c0");
    }

    [Fact]
    public void Arrow_Keys_Are_Suppressed_Natively_On_The_Grid()
    {
        var cut = Render(p => p.Add(c => c.Id, "kb4"));

        var calls = _module.Invocations["registerPreventDefaultKeys"];
        Assert.Contains(calls, i => (string?)i.Arguments[0] == "kb4-grid");
    }

    [Fact]
    public void The_Toolbar_Moves_Focus_With_Arrow_Keys()
    {
        var cut = Render(p => p.Add(c => c.Id, "kb5"));

        cut.FindAll("[data-slot=emoji-picker-tab]")[0].KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });

        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == "kb5-tab-people");
    }

    // ---- frequently used --------------------------------------------------------------------------------------

    [Fact]
    public void Picking_An_Emoji_Reports_It_As_The_Frequent_List_Through_OptionsChanged()
    {
        Lumeo.EmojiPicker.EmojiOptions? last = null;
        var cut = Render(p => p.Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => last = o)));

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.NotNull(last);
        Assert.Equal(new[] { Grinning }, last!.Frequent);
    }

    [Fact]
    public void The_Most_Recent_Pick_Goes_First_And_A_Repeat_Is_Not_Duplicated()
    {
        Lumeo.EmojiPicker.EmojiOptions? last = null;
        var cut = Render(p => p.Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => last = o)));

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();
        cut.FindAll("[data-slot=emoji-picker-emoji]")[1].Click();
        var second = Cells(cut)[1];
        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.Equal(new[] { Grinning, second }, last!.Frequent);
    }

    [Fact]
    public void The_Frequent_List_Is_Capped_At_MaxFrequent()
    {
        Lumeo.EmojiPicker.EmojiOptions? last = null;
        var cut = Render(p => p
            .Add(c => c.MaxFrequent, 3)
            .Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => last = o)));

        for (var i = 0; i < 5; i++) cut.FindAll("[data-slot=emoji-picker-emoji]")[i].Click();

        Assert.Equal(3, last!.Frequent.Count);
    }

    [Fact]
    public void A_Frequent_Tab_Appears_First_And_Is_Selected_When_The_Options_Carry_Emoji()
    {
        var options = new Lumeo.EmojiPicker.EmojiOptions { Frequent = new[] { Heart, ThumbsUp } };
        var cut = Render(p => p.Add(c => c.Options, options));

        var tabs = cut.FindAll("[data-slot=emoji-picker-tab]");
        Assert.Equal(10, tabs.Count);
        Assert.Equal("Frequently used", tabs[0].GetAttribute("aria-label"));
        Assert.Equal("true", tabs[0].GetAttribute("aria-pressed"));
        Assert.Equal(new[] { Heart, ThumbsUp }, Cells(cut));
        Assert.Equal("heart", ((string)cut.FindAll("[data-slot=emoji-picker-emoji]")[0].GetAttribute("aria-label")!).Split(' ').Last());
    }

    [Fact]
    public void The_Frequent_Tab_Shows_Up_After_A_Pick_Without_The_App_Rebinding()
    {
        var cut = Render();
        Assert.Equal(9, cut.FindAll("[data-slot=emoji-picker-tab]").Count);

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.Equal(10, cut.FindAll("[data-slot=emoji-picker-tab]").Count);
    }

    [Fact]
    public void A_Rebound_Options_Value_Replaces_The_Frequent_List()
    {
        var cut = Render(p => p.Add(c => c.Options, new Lumeo.EmojiPicker.EmojiOptions { Frequent = new[] { Heart } }));
        Assert.Equal(new[] { Heart }, Cells(cut));

        cut.Render(p => p.Add(c => c.Options, new Lumeo.EmojiPicker.EmojiOptions { Frequent = new[] { ThumbsUp } }));

        Assert.Equal(new[] { ThumbsUp }, Cells(cut));
    }

    // ---- skin tone --------------------------------------------------------------------------------------------

    [Fact]
    public void A_Skin_Tone_Is_Applied_To_Emoji_That_Have_One_And_Not_To_Others()
    {
        var cut = Render(p => p.Add(c => c.Options, new Lumeo.EmojiPicker.EmojiOptions { SkinTone = Lumeo.EmojiPicker.SkinTone.Medium }));
        cut.FindAll("[data-slot=emoji-picker-tab]")[1].Click(); // people & body

        var cells = Cells(cut);
        Assert.Contains(ThumbsUpMedium, cells);
        Assert.DoesNotContain(ThumbsUp, cells);

        cut.FindAll("[data-slot=emoji-picker-tab]")[0].Click(); // smileys: nothing there takes a tone
        Assert.Equal(Grinning, Cells(cut)[0]);
    }

    [Fact]
    public void A_Toned_Cell_Names_The_Tone_In_Its_Accessible_Name()
    {
        var cut = Render(p => p.Add(c => c.Options, new Lumeo.EmojiPicker.EmojiOptions { SkinTone = Lumeo.EmojiPicker.SkinTone.Medium }));
        cut.Find("input[data-slot=emoji-picker-search]").Input("thumbs up");

        Assert.Equal("thumbs up, Medium skin tone", cut.FindAll("[data-slot=emoji-picker-emoji]")[0].GetAttribute("aria-label"));
    }

    [Fact]
    public void Picking_A_Toned_Emoji_Selects_And_Remembers_The_Toned_Form()
    {
        string? picked = null;
        Lumeo.EmojiPicker.EmojiOptions? last = null;
        var cut = Render(p => p
            .Add(c => c.Options, new Lumeo.EmojiPicker.EmojiOptions { SkinTone = Lumeo.EmojiPicker.SkinTone.Medium })
            .Add(c => c.OnSelect, EventCallback.Factory.Create<string>(this, e => picked = e))
            .Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => last = o)));
        cut.Find("input[data-slot=emoji-picker-search]").Input("thumbs up");

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.Equal(ThumbsUpMedium, picked);
        Assert.Equal(new[] { ThumbsUpMedium }, last!.Frequent);
        Assert.Equal(Lumeo.EmojiPicker.SkinTone.Medium, last.SkinTone);
    }

    [Fact]
    public void The_Tone_Selector_Offers_Six_Tones_And_Reports_The_Choice()
    {
        Lumeo.EmojiPicker.EmojiOptions? last = null;
        var cut = Render(p => p.Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => last = o)));

        cut.Find("[data-slot=emoji-picker-tone-toggle]").Click();
        var tones = cut.FindAll("[data-slot=emoji-picker-tone]");
        Assert.Equal(6, tones.Count);
        Assert.Equal("radiogroup", cut.Find("[data-slot=emoji-picker-tones]").GetAttribute("role"));
        Assert.Equal("true", tones[0].GetAttribute("aria-checked"));

        tones[4].Click();

        Assert.Equal(Lumeo.EmojiPicker.SkinTone.MediumDark, last!.SkinTone);
        Assert.Empty(cut.FindAll("[data-slot=emoji-picker-tone]")); // the selector closes again
        Assert.Contains("Medium-dark skin tone", cut.Find("[data-slot=emoji-picker-tone-toggle]").GetAttribute("aria-label"));
    }

    [Fact]
    public void Opening_And_Choosing_A_Tone_Moves_Focus_To_The_Swatches_And_Back()
    {
        var cut = Render(p => p.Add(c => c.Id, "tn"));

        cut.Find("[data-slot=emoji-picker-tone-toggle]").Click();
        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == "tn-tone-0");

        cut.FindAll("[data-slot=emoji-picker-tone]")[2].Click();
        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == "tn-tone-toggle");
    }

    [Fact]
    public void Choosing_A_Tone_Re_Tones_The_Visible_Cells()
    {
        var cut = Render();
        cut.FindAll("[data-slot=emoji-picker-tab]")[1].Click();
        Assert.Contains(ThumbsUp, Cells(cut));

        cut.Find("[data-slot=emoji-picker-tone-toggle]").Click();
        cut.FindAll("[data-slot=emoji-picker-tone]")[3].Click(); // medium

        Assert.Contains(ThumbsUpMedium, Cells(cut));
    }

    [Fact]
    public void ShowSkinTone_False_Hides_The_Selector()
    {
        var cut = Render(p => p.Add(c => c.ShowSkinTone, false));

        Assert.Empty(cut.FindAll("[data-slot=emoji-picker-tone-toggle]"));
    }

    // ---- words ------------------------------------------------------------------------------------------------

    [Fact]
    public void Text_Overrides_Replace_Single_Words_And_Keep_The_Rest_Localised()
    {
        var cut = Render(p => p.Add(c => c.Text, new Lumeo.EmojiPicker.EmojiPickerText { Search = "Find one", Flags = "Banners" }));

        Assert.Equal("Find one", cut.Find("input[data-slot=emoji-picker-search]").GetAttribute("placeholder"));
        Assert.Equal("Banners", cut.FindAll("[data-slot=emoji-picker-tab]")[8].GetAttribute("aria-label"));
        Assert.Equal("People & body", cut.FindAll("[data-slot=emoji-picker-tab]")[1].GetAttribute("aria-label"));
    }
}

public class EmojiCatalogTests
{
    [Fact]
    public void The_Catalog_Has_All_Nine_Categories_In_Order_And_A_Realistic_Size()
    {
        var cats = EmojiCatalog.Categories;

        Assert.Equal(EmojiCatalog.CategoryIds, cats.Select(c => c.Id).ToArray());
        Assert.InRange(EmojiCatalog.Count, 1800, 2400);
        Assert.All(cats, c => Assert.NotEmpty(c.Items));
    }

    [Fact]
    public void Country_Flags_Are_In_And_Subdivision_Tag_Sequences_Are_Out()
    {
        var flags = EmojiCatalog.Categories.Single(c => c.Id == "flags").Items;

        Assert.Contains(flags, e => e.Emoji == "\U0001F1E9\U0001F1EA" && e.Name == "flag: Germany");
        Assert.DoesNotContain(EmojiCatalog.Categories.SelectMany(c => c.Items), e => e.Emoji.Contains("\U000E0067"));
    }

    [Fact]
    public void No_Emoji_Is_Listed_Twice_And_Skin_Variants_Are_Not_Listed_On_Their_Own()
    {
        var all = EmojiCatalog.Categories.SelectMany(c => c.Items).Select(e => e.Emoji).ToList();

        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.DoesNotContain(all, e => e.EnumerateRunes().Any(r => r.Value is >= 0x1F3FB and <= 0x1F3FF));
    }

    [Fact]
    public void ApplyTone_Inserts_The_Modifier_After_The_First_Code_Point()
    {
        var thumbs = EmojiCatalog.Find("\U0001F44D")!;
        Assert.True(thumbs.SupportsSkinTone);
        Assert.Equal("\U0001F44D\U0001F3FB", EmojiCatalog.ApplyTone(thumbs, 1));
        Assert.Equal("\U0001F44D\U0001F3FF", EmojiCatalog.ApplyTone(thumbs, 5));
        Assert.Equal("\U0001F44D", EmojiCatalog.ApplyTone(thumbs, 0));

        // A ZWJ sequence keeps its tail: woman health worker -> the tone sits right after the woman.
        var worker = EmojiCatalog.Find("\U0001F469‍⚕️")!;
        Assert.True(worker.SupportsSkinTone);
        Assert.Equal("\U0001F469\U0001F3FD‍⚕️", EmojiCatalog.ApplyTone(worker, 3));

        // A symbol without tone variants is returned unchanged.
        var heart = EmojiCatalog.Find("❤️")!;
        Assert.False(heart.SupportsSkinTone);
        Assert.Equal(heart.Emoji, EmojiCatalog.ApplyTone(heart, 4));
    }

    [Fact]
    public void Every_Tone_Variant_ApplyTone_Produces_Is_A_Real_Emoji_Sequence()
    {
        // Each tone-capable emoji must yield a well-formed sequence: exactly one modifier, still starting with the base.
        foreach (var e in EmojiCatalog.Categories.SelectMany(c => c.Items).Where(e => e.SupportsSkinTone))
            for (var tone = 1; tone <= 5; tone++)
            {
                var v = EmojiCatalog.ApplyTone(e, tone);
                Assert.Equal(tone, EmojiCatalog.ToneOf(v));
                Assert.Equal(e.Name, EmojiCatalog.Find(v)!.Name);
            }
    }

    [Fact]
    public void Find_Ignores_Variation_Selectors_And_Skin_Tones()
    {
        Assert.Equal("red heart", EmojiCatalog.Find("❤")!.Name);
        Assert.Equal("red heart", EmojiCatalog.Find("❤️")!.Name);
        Assert.Equal("thumbs up", EmojiCatalog.Find("\U0001F44D\U0001F3FE")!.Name);
        Assert.Null(EmojiCatalog.Find("not an emoji"));
    }

    [Fact]
    public void Search_Requires_Every_Token_And_Respects_The_Limit()
    {
        var hits = EmojiCatalog.Search("red heart", 5);

        Assert.True(hits.Count <= 5);
        Assert.Equal("red heart", hits[0].Name);
        Assert.Empty(EmojiCatalog.Search("   ", 10));
        Assert.Empty(EmojiCatalog.Search("heart zzzzqqq", 10));
    }
}
