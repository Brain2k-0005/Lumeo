using System.Reflection;
using Bunit;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.ArcListTests;

/// <summary>
/// The glide, wheel, drag and autoplay live in arc-list.js and are checked in a real browser; here the .NET side is covered:
/// markup and listbox semantics, the options sent to the module, the active-index state machine (clicks, the key handler the
/// module calls, notifications from the module), callbacks, limits and disposal.
/// </summary>
public class ArcListTests : IAsyncLifetime
{
    private const string BarePath = "./_content/Lumeo.Motion/js/arc-list.js";

    private static string ModulePath()
    {
        var asm = typeof(ComponentInteropService).Assembly;
        var v = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? asm.GetName().Version?.ToString() ?? "";
        return $"{BarePath}?v={v}";
    }

    private readonly BunitContext _ctx = new();
    private readonly BunitJSModuleInterop _module;

    public ArcListTests()
    {
        _ctx.AddLumeoServices();
        _module = _ctx.JSInterop.SetupModule(ModulePath());
        _module.Mode = JSRuntimeMode.Loose;
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static IReadOnlyList<string> Names(int n) => Enumerable.Range(0, n).Select(i => $"Item {i}").ToList();

    private IRenderedComponent<L.ArcList<string>> Render(int n = 5, Action<ComponentParameterCollectionBuilder<L.ArcList<string>>>? p = null)
        => _ctx.Render<L.ArcList<string>>(b =>
        {
            b.Add(c => c.Items, Names(n));
            p?.Invoke(b);
        });

    private IDictionary<string, object?> InitOptions()
    {
        var inv = _module.Invocations.First(i => i.Identifier == "init");
        return Assert.IsAssignableFrom<IDictionary<string, object?>>(inv.Arguments[1]);
    }

    private static string ActiveText(IRenderedComponent<L.ArcList<string>> cut)
        => cut.Find(".lumeo-arc-item[data-active]").QuerySelector(".lumeo-arc-title")!.TextContent;

    private static string ListStyle(IRenderedComponent<L.ArcList<string>> cut) => cut.Find("[data-slot='arc-list']").GetAttribute("style") ?? "";

    // ---- markup -------------------------------------------------------------------

    [Fact]
    public void Without_Items_It_Renders_An_Empty_List_And_Loads_No_Module()
    {
        var cut = _ctx.Render<L.ArcList<string>>();
        Assert.Empty(cut.FindAll(".lumeo-arc-item"));
        Assert.Null(cut.Find(".lumeo-arc-list").GetAttribute("tabindex"));
        Assert.Null(cut.Find(".lumeo-arc-list").GetAttribute("aria-activedescendant"));
        Assert.DoesNotContain(_ctx.JSInterop.Invocations, i => i.Identifier == "import");
    }

    [Fact]
    public void The_List_Is_A_Labelled_Focusable_Listbox_And_The_Active_Option_Is_Selected()
    {
        var cut = Render(4, p => p.Add(c => c.Active, 2));
        var list = cut.Find(".lumeo-arc-list");
        Assert.Equal("listbox", list.GetAttribute("role"));
        Assert.Equal("0", list.GetAttribute("tabindex"));
        Assert.Equal("Items", list.GetAttribute("aria-label"));
        var options = cut.FindAll("[role='option']");
        Assert.Equal(4, options.Count);
        Assert.Equal(new[] { "false", "false", "true", "false" }, options.Select(o => o.GetAttribute("aria-selected")).ToArray());
        Assert.Equal(options[2].Id, list.GetAttribute("aria-activedescendant"));
        Assert.All(options, o => Assert.False(string.IsNullOrEmpty(o.Id)));
        Assert.Equal(4, options.Select(o => o.Id).Distinct().Count());
    }

    [Fact]
    public void AriaLabel_Overrides_The_Default()
    {
        var cut = Render(2, p => p.Add(c => c.AriaLabel, "Projects"));
        Assert.Equal("Projects", cut.Find(".lumeo-arc-list").GetAttribute("aria-label"));
    }

    [Fact]
    public void Titles_Use_The_Selector_Then_ToString_And_An_ItemTemplate_Wins()
    {
        var plain = Render(2);
        Assert.Equal("Item 0", plain.Find(".lumeo-arc-title").TextContent);

        var selected = Render(2, p => p.Add(c => c.TitleSelector, s => s.ToUpperInvariant()));
        Assert.Equal("ITEM 0", selected.Find(".lumeo-arc-title").TextContent);

        var templated = Render(2, p => p.Add(c => c.ItemTemplate, (RenderFragment<string>)(s => b => b.AddMarkupContent(0, $"<i class='t'>{s}!</i>"))));
        Assert.Equal("Item 0!", templated.Find(".lumeo-arc-title i.t").TextContent);
    }

    [Fact]
    public void Subtitles_Render_Only_When_Present()
    {
        var cut = Render(2, p => p.Add(c => c.SubtitleSelector, s => s == "Item 0" ? "first one" : null));
        Assert.Single(cut.FindAll(".lumeo-arc-subtitle"));
        Assert.Equal("first one", cut.Find(".lumeo-arc-subtitle").TextContent);
    }

    [Fact]
    public void More_Than_The_Maximum_Number_Of_Items_Are_Cut_Off()
    {
        var cut = Render(L.ArcList<string>.MaxItems + 30);
        Assert.Equal(L.ArcList<string>.MaxItems, cut.FindAll(".lumeo-arc-item").Count);
    }

    // ---- preview ---------------------------------------------------------------------

    [Fact]
    public void No_Preview_Is_Rendered_Without_An_Image_Source_Or_Template()
    {
        Assert.Empty(Render(3).FindAll(".lumeo-arc-preview"));
    }

    [Fact]
    public void The_Preview_Holds_One_Slide_Per_Item_With_An_Image_And_Marks_The_Active_One()
    {
        var cut = Render(3, p =>
        {
            p.Add(c => c.ImageSelector, s => s == "Item 1" ? null : $"img/{s}.jpg");
            p.Add(c => c.Active, 2);
        });
        var preview = cut.Find(".lumeo-arc-preview");
        Assert.Equal("true", preview.GetAttribute("aria-hidden"));
        var slides = cut.FindAll(".lumeo-arc-slide");
        Assert.Equal(2, slides.Count);                                    // the item without an image has none
        Assert.Equal("img/Item 2.jpg", cut.Find(".lumeo-arc-slide[data-active] img").GetAttribute("src"));
        Assert.Equal(string.Empty, cut.Find(".lumeo-arc-img").GetAttribute("alt"));
    }

    [Fact]
    public void Alt_Text_Comes_From_The_Alt_Selector()
    {
        var cut = Render(2, p =>
        {
            p.Add(c => c.ImageSelector, s => "x.jpg");
            p.Add(c => c.ImageAltSelector, s => $"Photo of {s}");
        });
        Assert.Equal("Photo of Item 0", cut.Find(".lumeo-arc-img").GetAttribute("alt"));
    }

    [Fact]
    public void A_Preview_Template_Replaces_The_Image()
    {
        var cut = Render(2, p => p.Add(c => c.PreviewTemplate, (RenderFragment<string>)(s => b => b.AddMarkupContent(0, $"<div class='pv'>{s}</div>"))));
        Assert.Equal(2, cut.FindAll(".lumeo-arc-slide .pv").Count);
        Assert.Empty(cut.FindAll(".lumeo-arc-img"));
    }

    [Fact]
    public void PreviewSide_None_Renders_No_Preview_And_Right_Is_A_Data_Attribute()
    {
        var none = Render(2, p => { p.Add(c => c.ImageSelector, s => "x.jpg"); p.Add(c => c.PreviewSide, L.ArcListPreviewSide.None); });
        Assert.Empty(none.FindAll(".lumeo-arc-preview"));
        Assert.Equal("none", none.Find("[data-slot='arc-list']").GetAttribute("data-side"));
        var right = Render(2, p => p.Add(c => c.PreviewSide, L.ArcListPreviewSide.Right));
        Assert.Equal("right", right.Find("[data-slot='arc-list']").GetAttribute("data-side"));
        Assert.Equal("left", Render(2).Find("[data-slot='arc-list']").GetAttribute("data-side"));
    }

    [Theory]
    [InlineData(L.ArcListTransition.Fade, "fade")]
    [InlineData(L.ArcListTransition.Blur, "blur")]
    [InlineData(L.ArcListTransition.Slide, "slide")]
    public void Transition_Is_A_Data_Attribute(L.ArcListTransition t, string expected)
    {
        var cut = Render(2, p => p.Add(c => c.Transition, t));
        Assert.Equal(expected, cut.Find("[data-slot='arc-list']").GetAttribute("data-transition"));
    }

    // ---- parameters ---------------------------------------------------------------------

    [Fact]
    public void Geometry_Parameters_Become_Style_Variables_Within_Their_Limits()
    {
        var cut = Render(5, p =>
        {
            p.Add(c => c.ItemHeight, 50);
            p.Add(c => c.Gap, 10);
            p.Add(c => c.PreviewWidth, 200);
            p.Add(c => c.PreviewAspect, 1);
            p.Add(c => c.PreviewRadius, 8);
            p.Add(c => c.Smoothing, 0.2);
        });
        var s = ListStyle(cut);
        Assert.Contains("--lumeo-arc-item-height:50px;", s);
        Assert.Contains("--lumeo-arc-gap:10px;", s);
        Assert.Contains("--lumeo-arc-preview-width:200px;", s);
        Assert.Contains("--lumeo-arc-preview-aspect:1;", s);
        Assert.Contains("--lumeo-arc-preview-radius:8px;", s);
        Assert.Contains("--lumeo-arc-smoothing:0.2s;", s);

        var wild = ListStyle(Render(5, p =>
        {
            p.Add(c => c.ItemHeight, 1);
            p.Add(c => c.Gap, 99999);
            p.Add(c => c.PreviewWidth, double.NaN);
            p.Add(c => c.Smoothing, -4);
        }));
        Assert.Contains("--lumeo-arc-item-height:28px;", wild);
        Assert.Contains("--lumeo-arc-gap:300px;", wild);
        Assert.Contains("--lumeo-arc-preview-width:320px;", wild);
        Assert.Contains("--lumeo-arc-smoothing:0s;", wild);
    }

    [Fact]
    public void The_List_Height_Follows_The_Number_Of_Titles_That_Fit_On_The_Arc()
    {
        // 64px per item on a 320px radius is 0.2 rad (11.5 deg) a step; 3 visible per side fit into the 60 deg arc.
        Assert.Contains("--lumeo-arc-height:448px;", ListStyle(Render(9)));                    // 7 * 64
        Assert.Contains("--lumeo-arc-height:192px;", ListStyle(Render(9, p => p.Add(c => c.VisibleCount, 1))));    // 3 * 64
        // a narrow arc angle shows fewer: 25 deg fits two steps
        Assert.Contains("--lumeo-arc-height:320px;", ListStyle(Render(9, p => p.Add(c => c.ArcAngle, 25))));      // 5 * 64
        // and a count above the cap is cut to 6 per side
        Assert.Contains("--lumeo-arc-height:832px;", ListStyle(Render(30, p => { p.Add(c => c.VisibleCount, 50); p.Add(c => c.ArcAngle, 120); p.Add(c => c.Radius, 2000); })));   // 13 * 64
    }

    [Fact]
    public void A_Caller_Style_Is_Merged_With_The_Component_Variables()
    {
        var cut = _ctx.Render<L.ArcList<string>>(b => b
            .Add(c => c.Items, Names(2))
            .AddUnmatched("style", "--lumeo-arc-list-active: red")
            .AddUnmatched("data-test", "yes")
            .Add(c => c.Class, "mine"));
        var root = cut.Find("[data-slot='arc-list']");
        Assert.Contains("--lumeo-arc-gap:48px;", ListStyle(cut));
        Assert.Contains("--lumeo-arc-list-active: red", ListStyle(cut));
        Assert.Equal("yes", root.GetAttribute("data-test"));
        Assert.Contains("mine", root.ClassList);
        Assert.Contains("lumeo-arc-list-root", root.ClassList);
    }

    [Fact]
    public void Items_Start_At_Their_Static_Position_Around_The_Active_Item()
    {
        var cut = Render(5, p => p.Add(c => c.Active, 1));
        var items = cut.FindAll(".lumeo-arc-item");
        Assert.Contains("translate3d(0px,0px,0)", items[1].GetAttribute("style"));              // the active item sits at the origin
        Assert.Contains("opacity:1;", items[1].GetAttribute("style"));
        var below = items[2].GetAttribute("style")!;
        Assert.Matches(@"translate3d\([0-9.]+px,6[0-9.]+px,0\)", below);                         // bends away and drops one step
        var above = items[0].GetAttribute("style")!;
        Assert.Contains("translate3d(", above);
        Assert.Contains(",-6", above);                                                           // and rises one step on the other side
    }

    [Fact]
    public void Items_Bend_The_Other_Way_When_The_Preview_Is_On_The_Right()
    {
        var left = Render(3, p => p.Add(c => c.Active, 0)).FindAll(".lumeo-arc-item")[1].GetAttribute("style")!;
        var right = Render(3, p => { p.Add(c => c.Active, 0); p.Add(c => c.PreviewSide, L.ArcListPreviewSide.Right); }).FindAll(".lumeo-arc-item")[1].GetAttribute("style")!;
        Assert.DoesNotContain("translate3d(-", left);
        Assert.Contains("translate3d(-", right);
    }

    [Fact]
    public void Items_Far_From_The_Active_One_Start_Hidden()
    {
        var cut = Render(20, p => p.Add(c => c.VisibleCount, 2));
        var far = cut.FindAll(".lumeo-arc-item")[10].GetAttribute("style")!;
        Assert.Contains("visibility:hidden", far);
        Assert.Contains("opacity:0;", far);
    }

    // ---- options sent to the module -----------------------------------------------------

    [Fact]
    public void The_Module_Is_Initialised_Once_With_The_Clamped_Options()
    {
        var cut = Render(6, p =>
        {
            p.Add(c => c.Radius, 99999);
            p.Add(c => c.ItemHeight, 70);
            p.Add(c => c.Autoplay, true);
            p.Add(c => c.IntervalSeconds, 0.01);
            p.Add(c => c.Loop, false);
            p.Add(c => c.Inertia, 4);
            p.Add(c => c.Active, 3);
            p.Add(c => c.PreviewSide, L.ArcListPreviewSide.Right);
        });
        Assert.Single(_module.Invocations, i => i.Identifier == "init");
        var o = InitOptions();
        Assert.Equal(2000d, o["radius"]);
        Assert.Equal(70d, o["itemHeight"]);
        Assert.Equal(true, o["autoplay"]);
        Assert.Equal(500d, o["interval"]);                                 // 0.5 s minimum, in milliseconds
        Assert.Equal(false, o["loop"]);
        Assert.Equal(1d, o["inertia"]);
        Assert.Equal(3, o["active"]);
        Assert.Equal("right", o["side"]);
        cut.Find(".lumeo-arc-item").Click();                                // re-renders must not re-initialise
        Assert.Single(_module.Invocations, i => i.Identifier == "init");
    }

    [Fact]
    public void Changing_A_Geometry_Parameter_Reconfigures_The_Module_But_An_Unchanged_Render_Does_Not()
    {
        var cut = Render(5);
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.AriaLabel, "again"));
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "configure");
        cut.Render(p => p.Add(c => c.Radius, 500));
        Assert.Single(_module.Invocations, i => i.Identifier == "configure");
    }

    // ---- active item -------------------------------------------------------------------------

    [Fact]
    public void Active_Is_Clamped_Into_The_List()
    {
        Assert.Equal("Item 4", ActiveText(Render(5, p => p.Add(c => c.Active, 99))));
        Assert.Equal("Item 0", ActiveText(Render(5, p => p.Add(c => c.Active, -7))));
    }

    [Fact]
    public void Clicking_Another_Item_Activates_It_And_Asks_The_Module_To_Glide_There()
    {
        var changed = -1;
        var cut = Render(5, p => p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<int>(this, i => changed = i)));
        cut.FindAll(".lumeo-arc-item")[3].Click();
        Assert.Equal("Item 3", ActiveText(cut));
        Assert.Equal(3, changed);
        var go = _module.Invocations.Last(i => i.Identifier == "goTo");
        Assert.Equal(3, go.Arguments[1]);
    }

    [Fact]
    public void Clicking_The_Active_Item_Selects_It_Without_Moving()
    {
        var selected = new List<string>();
        var changes = 0;
        var cut = Render(5, p =>
        {
            p.Add(c => c.Active, 2);
            p.Add(c => c.OnSelect, EventCallback.Factory.Create<string>(this, s => selected.Add(s)));
            p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<int>(this, _ => changes++));
        });
        cut.FindAll(".lumeo-arc-item")[2].Click();
        Assert.Equal(new[] { "Item 2" }, selected);
        Assert.Equal(0, changes);
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "goTo");
    }

    [Fact]
    public void An_Unchanged_Active_Parameter_Does_Not_Undo_A_Click_On_Re_Render()
    {
        var cut = Render(5, p => p.Add(c => c.Active, 0));
        cut.FindAll(".lumeo-arc-item")[2].Click();
        cut.Render(p => p.Add(c => c.AriaLabel, "x"));
        Assert.Equal("Item 2", ActiveText(cut));
    }

    [Fact]
    public void A_Changed_Active_Parameter_Moves_The_List_And_Glides_The_Module()
    {
        var cut = Render(5, p => p.Add(c => c.Active, 0));
        cut.Render(p => p.Add(c => c.Active, 4));
        Assert.Equal("Item 4", ActiveText(cut));
        Assert.Equal(4, _module.Invocations.Last(i => i.Identifier == "goTo").Arguments[1]);
    }

    [Fact]
    public async Task The_Module_Reporting_A_New_Index_Updates_State_And_Callback_Without_Echoing_A_GoTo()
    {
        var changed = new List<int>();
        var cut = Render(5, p => p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<int>(this, i => changed.Add(i))));
        await cut.InvokeAsync(() => cut.Instance.NotifyActive(3));
        Assert.Equal("Item 3", ActiveText(cut));
        Assert.Equal(new[] { 3 }, changed);
        await cut.InvokeAsync(() => cut.Instance.NotifyActive(3));          // same again: ignored
        Assert.Equal(new[] { 3 }, changed);
        Assert.DoesNotContain(_module.Invocations, i => i.Identifier == "goTo");
        await cut.InvokeAsync(() => cut.Instance.NotifyActive(99));          // clamped
        Assert.Equal("Item 4", ActiveText(cut));
    }

    [Fact]
    public async Task Public_Methods_Step_Jump_And_Wrap_When_Looping()
    {
        var cut = Render(4);
        await cut.InvokeAsync(() => cut.Instance.PreviousAsync());
        Assert.Equal("Item 3", ActiveText(cut));                            // wrapped to the end
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal("Item 0", ActiveText(cut));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(2));
        Assert.Equal("Item 2", ActiveText(cut));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(40));
        Assert.Equal("Item 3", ActiveText(cut));
    }

    [Fact]
    public async Task Without_Looping_The_Ends_Hold()
    {
        var cut = Render(3, p => p.Add(c => c.Loop, false));
        await cut.InvokeAsync(() => cut.Instance.PreviousAsync());
        Assert.Equal("Item 0", ActiveText(cut));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(2));
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        Assert.Equal("Item 2", ActiveText(cut));
    }

    [Fact]
    public async Task Moving_To_The_Active_Item_Raises_No_Callback()
    {
        var hits = 0;
        var cut = Render(3, p => p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<int>(this, _ => hits++)));
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(0));
        Assert.Equal(0, hits);
    }

    [Fact]
    public void Replacing_The_Items_Keeps_Active_In_Range()
    {
        var cut = Render(6, p => p.Add(c => c.Active, 5));
        cut.Render(p => p.Add(c => c.Items, Names(3)));
        Assert.Equal("Item 2", ActiveText(cut));
    }

    // ---- keyboard (the module forwards the keys it handles) ------------------------------------

    [Theory]
    [InlineData("ArrowDown", 2, "Item 3")]
    [InlineData("ArrowRight", 2, "Item 3")]
    [InlineData("ArrowUp", 2, "Item 1")]
    [InlineData("ArrowLeft", 2, "Item 1")]
    [InlineData("Home", 4, "Item 0")]
    [InlineData("End", 1, "Item 7")]
    [InlineData("PageDown", 0, "Item 3")]
    [InlineData("PageUp", 5, "Item 2")]
    [InlineData("ArrowDown", 7, "Item 0")]           // wraps
    [InlineData("ArrowUp", 0, "Item 7")]
    [InlineData("x", 3, "Item 3")]
    public async Task The_Key_Handler_Moves_The_Active_Item(string key, int start, string expected)
    {
        var cut = Render(8, p => p.Add(c => c.Active, start));
        await cut.InvokeAsync(() => cut.Instance.HandleKey(key));
        Assert.Equal(expected, ActiveText(cut));
    }

    [Fact]
    public async Task Page_Keys_Stop_At_The_Ends_When_The_List_Does_Not_Loop()
    {
        var cut = Render(8, p => { p.Add(c => c.Active, 6); p.Add(c => c.Loop, false); });
        await cut.InvokeAsync(() => cut.Instance.HandleKey("PageDown"));
        Assert.Equal("Item 7", ActiveText(cut));
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData(" ")]
    public async Task Enter_And_Space_Select_The_Active_Item(string key)
    {
        var selected = new List<string>();
        var cut = Render(4, p =>
        {
            p.Add(c => c.Active, 1);
            p.Add(c => c.OnSelect, EventCallback.Factory.Create<string>(this, s => selected.Add(s)));
        });
        await cut.InvokeAsync(() => cut.Instance.HandleKey(key));
        Assert.Equal(new[] { "Item 1" }, selected);
        Assert.Equal("Item 1", ActiveText(cut));
    }

    [Fact]
    public async Task Keys_On_An_Empty_List_Do_Nothing()
    {
        var cut = _ctx.Render<L.ArcList<string>>();
        var ex = await Record.ExceptionAsync(() => cut.InvokeAsync(() => cut.Instance.HandleKey("Enter")));
        Assert.Null(ex);
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
    }

    [Fact]
    public void Emptying_The_List_Releases_The_Module()
    {
        var cut = Render(3);
        cut.Render(p => p.Add(c => c.Items, Array.Empty<string>()));
        Assert.Contains(_module.Invocations, i => i.Identifier == "dispose");
    }

    // ---- disposal ------------------------------------------------------------------------------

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
    public async Task Dispose_Without_Items_Does_Not_Touch_The_Module()
    {
        var cut = _ctx.Render<L.ArcList<string>>();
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
    public async Task Calls_From_The_Module_Or_The_Keyboard_After_Dispose_Are_Ignored()
    {
        var hits = 0;
        var cut = Render(4, p => p.Add(c => c.ActiveChanged, EventCallback.Factory.Create<int>(this, _ => hits++)));
        await cut.Instance.DisposeAsync();
        await cut.InvokeAsync(() => cut.Instance.NotifyActive(2));
        await cut.InvokeAsync(() => cut.Instance.HandleKey("ArrowDown"));
        await cut.InvokeAsync(() => cut.Instance.NextAsync());
        await cut.InvokeAsync(() => cut.Instance.GoToAsync(3));
        Assert.Equal(0, hits);
    }
}
