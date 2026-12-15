using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.ReactionsTests;

public class ReactionsTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    private const string Grinning = "\U0001F600";
    private const string ThumbsUp = "\U0001F44D";
    private const string Heart = "❤️";
    private const string Party = "\U0001F389";

    public ReactionsTests()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var v = typeof(ComponentInteropService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion
            ?? typeof(ComponentInteropService).Assembly.GetName().Version?.ToString()
            ?? "0";
        var module = _ctx.JSInterop.SetupModule($"./_content/Lumeo/js/components.js?v={v}");
        module.Mode = JSRuntimeMode.Loose;
        _ctx.AddLumeoServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static Lumeo.Reactions.Reaction R(string emoji, int count, bool mine = false) => new(emoji, count, mine);

    private readonly List<string> _toggled = new();

    private IRenderedComponent<Lumeo.Reactions> Render(
        IReadOnlyList<Lumeo.Reactions.Reaction>? items = null,
        Action<ComponentParameterCollectionBuilder<Lumeo.Reactions>>? more = null) =>
        _ctx.Render<Lumeo.Reactions>(p =>
        {
            p.Add(c => c.Items, items)
             .Add(c => c.OnToggle, EventCallback.Factory.Create<string>(this, e => _toggled.Add(e)))
             .AddChildContent("<p data-testid=\"message\">Hello there</p>");
            more?.Invoke(p);
        });

    // ---- the counts -------------------------------------------------------------------------------------------

    [Fact]
    public void Renders_The_Message_And_One_Chip_Per_Reaction_With_A_Count()
    {
        var cut = Render(new[] { R(ThumbsUp, 3), R(Heart, 1) });

        Assert.Equal("Hello there", cut.Find("[data-testid=message]").TextContent);
        var chips = cut.FindAll("[data-slot=reactions-chip]");
        Assert.Equal(2, chips.Count);
        Assert.Equal("3", chips[0].QuerySelector("[data-slot=reactions-count]")!.TextContent);
        Assert.Contains(ThumbsUp, chips[0].TextContent);
    }

    [Fact]
    public void A_Reaction_At_Zero_Is_Not_Shown()
    {
        var cut = Render(new[] { R(ThumbsUp, 0), R(Heart, 2), R(Party, -1) });

        var chips = cut.FindAll("[data-slot=reactions-chip]");
        Assert.Single(chips);
        Assert.Contains(Heart, chips[0].TextContent);
    }

    [Fact]
    public void A_Chip_Is_A_Toggle_Button_Pressed_When_Mine()
    {
        var cut = Render(new[] { R(ThumbsUp, 3, mine: true), R(Heart, 1) });

        var chips = cut.FindAll("[data-slot=reactions-chip]");
        Assert.Equal("button", chips[0].TagName.ToLowerInvariant());
        Assert.Equal("true", chips[0].GetAttribute("aria-pressed"));
        Assert.Equal("true", chips[0].GetAttribute("data-mine"));
        Assert.Equal("false", chips[1].GetAttribute("aria-pressed"));
        Assert.Equal("false", chips[1].GetAttribute("data-mine"));
    }

    [Fact]
    public void A_Chip_Is_Labelled_With_Emoji_Count_And_Whether_You_Reacted()
    {
        var cut = Render(new[] { R(ThumbsUp, 3, mine: true), R(Heart, 1), R(Party, 12) });

        var chips = cut.FindAll("[data-slot=reactions-chip]");
        Assert.Equal($"{ThumbsUp} 3 reactions, you reacted", chips[0].GetAttribute("aria-label"));
        Assert.Equal($"{Heart} 1 reaction", chips[1].GetAttribute("aria-label"));
        Assert.Equal($"{Party} 12 reactions", chips[2].GetAttribute("aria-label"));
    }

    [Fact]
    public void Clicking_A_Chip_Raises_OnToggle_With_Its_Emoji_And_Never_Changes_The_List()
    {
        var items = new[] { R(ThumbsUp, 3, mine: true), R(Heart, 1) };
        var cut = Render(items);

        cut.FindAll("[data-slot=reactions-chip]")[0].Click();
        cut.FindAll("[data-slot=reactions-chip]")[1].Click();

        Assert.Equal(new[] { ThumbsUp, Heart }, _toggled);
        // The app owns the counts: nothing changed in what was passed in or in what is rendered.
        Assert.Equal(R(ThumbsUp, 3, mine: true), items[0]);
        Assert.Equal("3", cut.FindAll("[data-slot=reactions-chip]")[0].QuerySelector("[data-slot=reactions-count]")!.TextContent);
        Assert.Equal("true", cut.FindAll("[data-slot=reactions-chip]")[0].GetAttribute("aria-pressed"));
    }

    [Fact]
    public void Counts_Follow_The_List_The_App_Passes_Next()
    {
        var cut = Render(new[] { R(ThumbsUp, 3) });

        cut.Render(p => p.Add(c => c.Items, new[] { R(ThumbsUp, 4, mine: true) }));

        var chip = cut.Find("[data-slot=reactions-chip]");
        Assert.Equal("4", chip.QuerySelector("[data-slot=reactions-count]")!.TextContent);
        Assert.Equal("true", chip.GetAttribute("aria-pressed"));
    }

    [Fact]
    public void The_Counts_Are_A_Labelled_Group()
    {
        var cut = Render(new[] { R(ThumbsUp, 1) });

        var group = cut.Find("[data-slot=reactions-list]");
        Assert.Equal("group", group.GetAttribute("role"));
        Assert.Equal("Reactions", group.GetAttribute("aria-label"));
    }

    // ---- the bar ----------------------------------------------------------------------------------------------

    [Fact]
    public void The_Bar_Offers_Six_Default_Quick_Reactions_In_A_Toolbar_Inside_The_Message()
    {
        var cut = Render();

        var bar = cut.Find("[data-slot=reactions-message] [data-slot=reactions-bar]");
        Assert.Equal("toolbar", bar.GetAttribute("role"));
        var quick = bar.QuerySelectorAll("[data-slot=reactions-quick]");
        Assert.Equal(new[] { ThumbsUp, Heart, "\U0001F602", Party, "\U0001F62E", "\U0001F64F" }, quick.Select(q => q.TextContent.Trim()).ToArray());
    }

    [Fact]
    public void Quick_Replaces_The_Default_Set()
    {
        var cut = Render(more: p => p.Add(c => c.Quick, new[] { Grinning, Party }));

        Assert.Equal(new[] { Grinning, Party }, cut.FindAll("[data-slot=reactions-quick]").Select(q => q.TextContent.Trim()).ToArray());
    }

    [Fact]
    public void Quick_Buttons_Are_Tabbable_So_The_Bar_Is_Reachable_By_Keyboard()
    {
        var cut = Render();

        Assert.All(cut.FindAll("[data-slot=reactions-quick]"), q =>
        {
            Assert.Equal("button", q.TagName.ToLowerInvariant());
            Assert.Null(q.GetAttribute("tabindex"));
            Assert.Null(q.GetAttribute("hidden"));
            Assert.NotNull(q.GetAttribute("aria-label"));
        });
    }

    [Fact]
    public void A_Quick_Button_Reflects_Mine_And_Raises_OnToggle()
    {
        var cut = Render(new[] { R(ThumbsUp, 2, mine: true) });

        var quick = cut.FindAll("[data-slot=reactions-quick]");
        Assert.Equal("true", quick[0].GetAttribute("aria-pressed"));
        Assert.Equal("false", quick[1].GetAttribute("aria-pressed"));
        quick[0].Click();
        cut.FindAll("[data-slot=reactions-quick]")[1].Click();

        Assert.Equal(new[] { ThumbsUp, Heart }, _toggled);
    }

    [Fact]
    public void A_Quick_Reaction_Counts_As_Mine_Regardless_Of_A_Variation_Selector()
    {
        var cut = Render(new[] { R("❤", 1, mine: true) }); // the heart without U+FE0F

        Assert.Equal("true", cut.FindAll("[data-slot=reactions-quick]")[1].GetAttribute("aria-pressed"));
    }

    [Fact]
    public void ShowBar_False_Renders_No_Bar()
    {
        var cut = Render(new[] { R(ThumbsUp, 1) }, p => p.Add(c => c.ShowBar, false));

        Assert.Empty(cut.FindAll("[data-slot=reactions-bar]"));
        Assert.Empty(cut.FindAll("[data-slot=reactions-quick]"));
        Assert.Single(cut.FindAll("[data-slot=reactions-chip]"));
    }

    // ---- the smile / panel ------------------------------------------------------------------------------------

    [Fact]
    public void ShowAdd_Puts_A_Smile_In_The_Bar_And_After_The_Counts()
    {
        var cut = Render(new[] { R(ThumbsUp, 1) });

        Assert.Single(cut.FindAll("[data-slot=reactions-bar] [data-slot=reactions-add]"));
        Assert.Single(cut.FindAll("[data-slot=reactions-list] [data-slot=reactions-add]"));
        Assert.All(cut.FindAll("[data-slot=reactions-add]"), a =>
        {
            Assert.Equal("Add reaction", a.GetAttribute("aria-label"));
            Assert.Equal("false", a.GetAttribute("aria-expanded"));
        });
    }

    [Fact]
    public void ShowAdd_False_Removes_Both_Smiles()
    {
        var cut = Render(new[] { R(ThumbsUp, 1) }, p => p.Add(c => c.ShowAdd, false));

        Assert.Empty(cut.FindAll("[data-slot=reactions-add]"));
    }

    [Fact]
    public void The_Panel_Is_Closed_Until_A_Smile_Is_Pressed()
    {
        var cut = Render(new[] { R(ThumbsUp, 1) });
        Assert.Empty(cut.FindAll("[data-slot=emoji-picker]"));

        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        Assert.Single(cut.FindAll("[data-slot=emoji-picker]"));
        Assert.Equal("true", cut.FindAll("[data-slot=reactions-add]")[0].GetAttribute("aria-expanded"));
        Assert.Equal("true", cut.Find("[data-slot=reactions-bar]").GetAttribute("data-open")); // the bar stays up while its panel is open
    }

    [Fact]
    public void The_Smile_After_The_Counts_Opens_The_Same_Panel()
    {
        var cut = Render(new[] { R(ThumbsUp, 1) });

        cut.Find("[data-slot=reactions-list] [data-slot=reactions-add]").Click();

        Assert.Single(cut.FindAll("[data-slot=emoji-picker]"));
        Assert.Null(cut.Find("[data-slot=reactions-bar]").GetAttribute("data-open"));
    }

    [Fact]
    public void Picking_An_Emoji_Not_Yet_Reacted_With_Toggles_It_And_Closes_The_Panel()
    {
        var cut = Render(new[] { R(Heart, 1, mine: true) });
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click(); // 😀

        Assert.Equal(new[] { Grinning }, _toggled);
        Assert.Empty(cut.FindAll("[data-slot=emoji-picker]"));
    }

    [Fact]
    public void Picking_An_Emoji_Already_Mine_Does_Not_Take_It_Back()
    {
        var cut = Render(new[] { R(Grinning, 2, mine: true) });
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click(); // 😀, which the viewer already used

        Assert.Empty(_toggled);
        Assert.Empty(cut.FindAll("[data-slot=emoji-picker]")); // still closes
    }

    [Fact]
    public void Picking_An_Emoji_Others_Used_But_Not_Me_Joins_That_Reaction()
    {
        var cut = Render(new[] { R(Grinning, 2, mine: false) });
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.Equal(new[] { Grinning }, _toggled);
    }

    [Fact]
    public void Options_Flow_Into_The_Panel_And_Changes_Flow_Back_Out()
    {
        Lumeo.EmojiPicker.EmojiOptions? changed = null;
        var cut = Render(null, p => p
            .Add(c => c.Options, new Lumeo.EmojiPicker.EmojiOptions { Frequent = new[] { Party } })
            .Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => changed = o)));
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        Assert.Equal(Party, cut.FindAll("[data-slot=emoji-picker-emoji]")[0].TextContent); // frequent tab first
        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.NotNull(changed);
        Assert.Equal(new[] { Party }, changed!.Frequent);
    }

    [Fact]
    public void A_Picked_Emoji_Is_Remembered_As_Frequent_Even_When_Mine()
    {
        Lumeo.EmojiPicker.EmojiOptions? changed = null;
        var cut = Render(new[] { R(Grinning, 1, mine: true) }, p => p
            .Add(c => c.OptionsChanged, EventCallback.Factory.Create<Lumeo.EmojiPicker.EmojiOptions>(this, o => changed = o)));
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        cut.FindAll("[data-slot=emoji-picker-emoji]")[0].Click();

        Assert.Equal(new[] { Grinning }, changed!.Frequent);
        Assert.Empty(_toggled);
    }

    // ---- words, class, attributes -----------------------------------------------------------------------------

    [Fact]
    public void Text_Overrides_Replace_The_Localised_Words()
    {
        var cut = Render(new[] { R(ThumbsUp, 2, mine: true) }, p => p.Add(c => c.Text, new Lumeo.Reactions.ReactionsText
        {
            Label = "Emoji reactions",
            Bar = "Quick pick",
            AddReaction = "More",
            React = "Send {0}",
            ReactionCount = "{1}x {0}",
            YouReacted = "{0} (me)",
        }));

        Assert.Equal("Emoji reactions", cut.Find("[data-slot=reactions-list]").GetAttribute("aria-label"));
        Assert.Equal("Quick pick", cut.Find("[data-slot=reactions-bar]").GetAttribute("aria-label"));
        Assert.All(cut.FindAll("[data-slot=reactions-add]"), a => Assert.Equal("More", a.GetAttribute("aria-label")));
        Assert.Equal($"Send {ThumbsUp}", cut.FindAll("[data-slot=reactions-quick]")[0].GetAttribute("aria-label"));
        Assert.Equal($"2x {ThumbsUp} (me)", cut.Find("[data-slot=reactions-chip]").GetAttribute("aria-label"));
    }

    [Fact]
    public void Picker_Text_Overrides_Reach_The_Panel()
    {
        var cut = Render(null, p => p.Add(c => c.Text, new Lumeo.Reactions.ReactionsText
        {
            Picker = new Lumeo.EmojiPicker.EmojiPickerText { Search = "Look up" },
        }));
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        Assert.Equal("Look up", cut.Find("input[data-slot=emoji-picker-search]").GetAttribute("aria-label"));
    }

    [Fact]
    public void The_Panel_Search_Box_Is_The_Popover_Focus_Target()
    {
        var cut = Render();
        cut.FindAll("[data-slot=reactions-add]")[0].Click();

        var searchId = cut.Find("input[data-slot=emoji-picker-search]").Id;
        Assert.EndsWith("-search", searchId);
        Assert.StartsWith(cut.Find("[data-slot=emoji-picker]").Id, searchId);
    }

    [Fact]
    public void Class_And_Unmatched_Attributes_Reach_The_Root()
    {
        var cut = Render(null, p => p.Add(c => c.Class, "msg").AddUnmatched("data-testid", "r"));

        var root = cut.Find("[data-slot=reactions]");
        Assert.Contains("msg", root.ClassName);
        Assert.Contains("lumeo-reactions", root.ClassName);
        Assert.Equal("r", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void No_Reactions_And_No_Smile_Renders_Just_The_Message()
    {
        var cut = Render(null, p => p.Add(c => c.ShowAdd, false).Add(c => c.ShowBar, false));

        Assert.Equal("Hello there", cut.Find("[data-testid=message]").TextContent);
        Assert.Empty(cut.FindAll("[data-slot=reactions-list]"));
    }

    [Fact]
    public void The_List_Is_Marked_Empty_When_There_Are_No_Counts_So_CSS_Can_Hide_A_Duplicate_Smile()
    {
        var cut = Render();

        var list = cut.Find("[data-slot=reactions-list]");
        Assert.Equal("true", list.GetAttribute("data-empty"));
        Assert.Equal("true", list.GetAttribute("data-bar"));
    }
}
