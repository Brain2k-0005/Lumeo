using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Lumeo.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Lumeo.Tests.Components.AppShell;

public class AppShellTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public AppShellTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.AppShell> Shell(Action<ComponentParameterCollectionBuilder<Lumeo.AppShell>>? configure = null, RenderFragment? body = null)
        => _ctx.Render<Lumeo.AppShell>(p =>
        {
            configure?.Invoke(p);
            p.AddChildContent(body ?? (b =>
            {
                b.OpenComponent<Lumeo.AppHeader>(0);
                b.AddAttribute(1, "ChildContent", (RenderFragment)(c => c.AddContent(0, "header")));
                b.CloseComponent();
                b.OpenComponent<Lumeo.AppMain>(2);
                b.AddAttribute(3, "ChildContent", (RenderFragment)(c => c.AddContent(0, "main")));
                b.CloseComponent();
                b.OpenComponent<Lumeo.AppAside>(4);
                b.AddAttribute(5, "Label", "Details");
                b.AddAttribute(6, "ChildContent", (RenderFragment)(c => c.AddContent(0, "aside")));
                b.CloseComponent();
                b.OpenComponent<Lumeo.AppFooter>(7);
                b.AddAttribute(8, "ChildContent", (RenderFragment)(c => c.AddContent(0, "footer")));
                b.CloseComponent();
            }));
        });

    // ---- structure & landmarks -------------------------------------------------

    [Fact]
    public void Renders_The_Four_Landmarks()
    {
        var cut = Shell();

        Assert.NotNull(cut.Find("[data-slot=app-shell] > header"));
        Assert.NotNull(cut.Find("[data-slot=app-shell] > main"));
        Assert.Equal("Details", cut.Find("[data-slot=app-shell] > aside").GetAttribute("aria-label"));
        Assert.NotNull(cut.Find("[data-slot=app-shell] > footer"));
    }

    [Fact]
    public void Aside_Without_A_Label_Has_No_Aria_Label()
    {
        var cut = Shell(body: b =>
        {
            b.OpenComponent<Lumeo.AppAside>(0);
            b.CloseComponent();
        });
        Assert.Null(cut.Find("aside").GetAttribute("aria-label"));
    }

    [Fact]
    public void Content_Is_Wrapped_So_ContentWidth_Can_Centre_It()
    {
        var cut = Shell();
        Assert.Equal(4, cut.FindAll("[data-slot=app-shell-content]").Count);
    }

    [Fact]
    public void Class_And_Attributes_Land_On_The_Root()
    {
        var cut = Shell(p => p.Add(a => a.Class, "my-shell").AddUnmatched("data-testid", "root"));
        var root = cut.Find("[data-slot=app-shell]");
        Assert.Contains("my-shell", root.GetAttribute("class"));
        Assert.Equal("root", root.GetAttribute("data-testid"));
    }

    [Fact]
    public void Caller_Style_Is_Kept_Next_To_The_Generated_Custom_Property()
    {
        var cut = Shell(p => p.Add(a => a.ContentWidth, "60rem").AddUnmatched("style", "--lumeo-shell-height: 24rem"));
        var style = cut.Find("[data-slot=app-shell]").GetAttribute("style")!;
        Assert.Contains("--lumeo-shell-content-w:60rem", style);
        Assert.Contains("--lumeo-shell-height: 24rem", style);
    }

    // ---- variants, scroll, dividers --------------------------------------------

    [Fact]
    public void Defaults_Are_Page_Scroll_Tinted_With_Dividers()
    {
        var root = Shell().Find("[data-slot=app-shell]");
        Assert.Equal("page", root.GetAttribute("data-scroll"));
        Assert.Equal("tinted", root.GetAttribute("data-variant"));
        Assert.Equal("true", root.GetAttribute("data-dividers"));
    }

    [Theory]
    [InlineData(Lumeo.AppShell.ShellVariant.Tinted, "tinted")]
    [InlineData(Lumeo.AppShell.ShellVariant.Inset, "inset")]
    [InlineData(Lumeo.AppShell.ShellVariant.Flat, "flat")]
    [InlineData(Lumeo.AppShell.ShellVariant.Canvas, "canvas")]
    public void Variant_Maps_To_Data_Attribute(Lumeo.AppShell.ShellVariant variant, string expected)
    {
        var root = Shell(p => p.Add(a => a.Variant, variant)).Find("[data-slot=app-shell]");
        Assert.Equal(expected, root.GetAttribute("data-variant"));
    }

    [Fact]
    public void ScrollMode_Main_And_Dividers_Off_Reach_The_Root()
    {
        var root = Shell(p => p.Add(a => a.ScrollMode, Lumeo.AppShell.ShellScroll.Main).Add(a => a.Dividers, false)).Find("[data-slot=app-shell]");
        Assert.Equal("main", root.GetAttribute("data-scroll"));
        Assert.Equal("false", root.GetAttribute("data-dividers"));
    }

    [Fact]
    public void Header_Is_Sticky_By_Default_And_Footer_Is_Not()
    {
        var cut = Shell();
        Assert.Equal("true", cut.Find("header").GetAttribute("data-sticky"));
        Assert.Equal("false", cut.Find("footer").GetAttribute("data-sticky"));
    }

    [Fact]
    public void Sticky_Can_Be_Flipped_On_Both_Bars()
    {
        var cut = Shell(body: b =>
        {
            b.OpenComponent<Lumeo.AppHeader>(0);
            b.AddAttribute(1, "Sticky", false);
            b.CloseComponent();
            b.OpenComponent<Lumeo.AppFooter>(2);
            b.AddAttribute(3, "Sticky", true);
            b.CloseComponent();
        });
        Assert.Equal("false", cut.Find("header").GetAttribute("data-sticky"));
        Assert.Equal("true", cut.Find("footer").GetAttribute("data-sticky"));
    }

    [Fact]
    public void Dark_ColorScheme_Scopes_The_Dark_Class_To_The_Part_Only()
    {
        var cut = Shell(body: b =>
        {
            b.OpenComponent<Lumeo.AppHeader>(0);
            b.AddAttribute(1, "ColorScheme", Lumeo.AppShell.ShellColorScheme.Dark);
            b.CloseComponent();
            b.OpenComponent<Lumeo.AppMain>(2);
            b.CloseComponent();
        });
        Assert.Contains("dark", cut.Find("header").GetAttribute("class")!.Split(' '));
        Assert.DoesNotContain("dark", (cut.Find("main").GetAttribute("class") ?? "").Split(' '));
    }

    // ---- skip link & main id ---------------------------------------------------

    [Fact]
    public void Skip_Link_Is_The_First_Focusable_And_Targets_Main()
    {
        var cut = Shell();
        var first = cut.Find("[data-slot=app-shell]").FirstElementChild!;
        Assert.Equal("app-shell-skip", first.GetAttribute("data-slot"));
        Assert.EndsWith("#main", first.GetAttribute("href"));
        Assert.Equal("Skip to content", first.TextContent.Trim());
        Assert.Equal("main", cut.Find("main").Id);
    }

    [Fact]
    public void Skip_Link_Text_Can_Be_Overridden_Or_Removed()
    {
        Assert.Equal("Jump", Shell(p => p.Add(a => a.SkipLinkLabel, "Jump")).Find("[data-slot=app-shell-skip]").TextContent.Trim());
        Assert.Empty(Shell(p => p.Add(a => a.SkipLink, false)).FindAll("[data-slot=app-shell-skip]"));
    }

    [Fact]
    public void Skip_Link_Is_Localised()
    {
        var prev = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("de");
            Assert.Equal("Zum Inhalt springen", Shell().Find("[data-slot=app-shell-skip]").TextContent.Trim());
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = prev; }
    }

    [Fact]
    public void MainId_Sets_The_Main_Id_And_The_Skip_Target()
    {
        var cut = Shell(p => p.Add(a => a.MainId, "content"));
        Assert.Equal("content", cut.Find("main").Id);
        Assert.EndsWith("#content", cut.Find("[data-slot=app-shell-skip]").GetAttribute("href"));
    }

    [Fact]
    public void AppMain_With_The_Same_Id_Is_Accepted()
    {
        var cut = Shell(p => p.Add(a => a.MainId, "content"), b =>
        {
            b.OpenComponent<Lumeo.AppMain>(0);
            b.AddAttribute(1, "Id", "content");
            b.CloseComponent();
        });
        Assert.Equal("content", cut.Find("main").Id);
    }

    [Fact]
    public void AppMain_With_A_Different_Id_Throws_A_Clear_Error()
    {
        var ex = Assert.ThrowsAny<Exception>(() => Shell(body: b =>
        {
            b.OpenComponent<Lumeo.AppMain>(0);
            b.AddAttribute(1, "Id", "other");
            b.CloseComponent();
        }));
        var inner = ex is InvalidOperationException ? ex : ex.InnerException ?? ex;
        Assert.IsType<InvalidOperationException>(inner);
        Assert.Contains("MainId", inner.Message);
        Assert.Contains("other", inner.Message);
    }

    [Fact]
    public void AppMain_Outside_A_Shell_Uses_Its_Own_Id_Or_Main()
    {
        Assert.Equal("page", _ctx.Render<Lumeo.AppMain>(p => p.Add(a => a.Id, "page")).Find("main").Id);
        Assert.Equal("main", _ctx.Render<Lumeo.AppMain>().Find("main").Id);
    }

    [Fact]
    public void MainId_With_Whitespace_Is_Refused()
    {
        Assert.ThrowsAny<Exception>(() => Shell(p => p.Add(a => a.MainId, "my main")));
    }

    // ---- content width ---------------------------------------------------------

    [Theory]
    [InlineData("72rem")]
    [InlineData("960px")]
    [InlineData("80ch")]
    [InlineData("min(100%, 70rem)")]
    [InlineData("calc(100% - 2rem)")]
    [InlineData("var(--page-w)")]
    [InlineData("0")]
    public void Valid_ContentWidth_Sets_The_Custom_Property(string width)
    {
        var style = Shell(p => p.Add(a => a.ContentWidth, width)).Find("[data-slot=app-shell]").GetAttribute("style");
        Assert.Contains("--lumeo-shell-content-w:" + width, style);
    }

    [Theory]
    [InlineData("72rem; background:red")]
    [InlineData("url(javascript:alert(1))")]
    [InlineData("calc(1px")]
    [InlineData("wide")]
    [InlineData("72 rem")]
    [InlineData("expression(1)")]
    public void Invalid_ContentWidth_Throws(string width)
    {
        var ex = Assert.ThrowsAny<Exception>(() => Shell(p => p.Add(a => a.ContentWidth, width)));
        var inner = ex is ArgumentException ? ex : ex.InnerException ?? ex;
        Assert.IsType<ArgumentException>(inner);
    }

    [Fact]
    public void Part_ContentWidth_Overrides_The_Shell()
    {
        var cut = Shell(p => p.Add(a => a.ContentWidth, "60rem"), b =>
        {
            b.OpenComponent<Lumeo.AppHeader>(0);
            b.AddAttribute(1, "ContentWidth", "90rem");
            b.CloseComponent();
            b.OpenComponent<Lumeo.AppMain>(2);
            b.CloseComponent();
        });
        Assert.Contains("--lumeo-shell-content-w:90rem", cut.Find("header").GetAttribute("style"));
        Assert.Null(cut.Find("main").GetAttribute("style"));
    }

    [Fact]
    public void Invalid_Part_ContentWidth_And_Aside_Width_Throw()
    {
        Assert.ThrowsAny<Exception>(() => _ctx.Render<Lumeo.AppFooter>(p => p.Add(a => a.ContentWidth, "x;y")));
        Assert.ThrowsAny<Exception>(() => _ctx.Render<Lumeo.AppAside>(p => p.Add(a => a.Width, "x;y")));
    }

    // ---- aside -----------------------------------------------------------------

    [Fact]
    public void Aside_Defaults_Are_Id_Aside_Lg_Hidden_15rem()
    {
        var aside = Shell().Find("aside");
        Assert.Equal("aside", aside.Id);
        Assert.Equal("lg", aside.GetAttribute("data-bp"));
        Assert.Equal("hidden", aside.GetAttribute("data-small"));
        Assert.Contains("--lumeo-shell-aside-w:15rem", aside.GetAttribute("style"));
        Assert.Empty(Shell().FindAll("[data-slot=app-aside-scrim]"));
    }

    [Theory]
    [InlineData(Lumeo.Services.Breakpoint.Xs, "xs")]
    [InlineData(Lumeo.Services.Breakpoint.Sm, "sm")]
    [InlineData(Lumeo.Services.Breakpoint.Md, "md")]
    [InlineData(Lumeo.Services.Breakpoint.Lg, "lg")]
    [InlineData(Lumeo.Services.Breakpoint.Xl, "xl")]
    [InlineData(Lumeo.Services.Breakpoint.Xxl, "2xl")]
    public void Aside_Breakpoint_Maps_To_Data_Attribute(Lumeo.Services.Breakpoint bp, string expected)
    {
        var aside = _ctx.Render<Lumeo.AppAside>(p => p.Add(a => a.Breakpoint, bp)).Find("aside");
        Assert.Equal(expected, aside.GetAttribute("data-bp"));
    }

    [Fact]
    public void Aside_Below_Mode_Has_No_Drawer_Parts()
    {
        var cut = _ctx.Render<Lumeo.AppAside>(p => p.Add(a => a.SmallScreen, Lumeo.AppAside.AsideSmallScreen.Below));
        Assert.Equal("below", cut.Find("aside").GetAttribute("data-small"));
        Assert.Empty(cut.FindAll("[data-slot=app-aside-scrim]"));
        Assert.Empty(cut.FindAll("[data-slot=app-aside-bar]"));
    }

    [Fact]
    public void Aside_Custom_Id_And_Width_Are_Used()
    {
        var aside = _ctx.Render<Lumeo.AppAside>(p => p.Add(a => a.Id, "details").Add(a => a.Width, "20rem")).Find("aside");
        Assert.Equal("details", aside.Id);
        Assert.Contains("--lumeo-shell-aside-w:20rem", aside.GetAttribute("style"));
    }

    private IRenderedComponent<Lumeo.AppShell> DrawerShell(string? toggleFor = null) => Shell(body: b =>
    {
        b.OpenComponent<Lumeo.AppHeader>(0);
        b.AddAttribute(1, "ChildContent", (RenderFragment)(c =>
        {
            c.OpenComponent<Lumeo.AsideToggle>(0);
            if (toggleFor is not null) c.AddAttribute(1, "For", toggleFor);
            c.CloseComponent();
        }));
        b.CloseComponent();
        b.OpenComponent<Lumeo.AppAside>(2);
        b.AddAttribute(3, "SmallScreen", Lumeo.AppAside.AsideSmallScreen.Drawer);
        if (toggleFor is not null) b.AddAttribute(4, "Id", toggleFor);
        b.AddAttribute(5, "ChildContent", (RenderFragment)(c => c.AddContent(0, "panel body")));
        b.CloseComponent();
    });

    [Fact]
    public void Drawer_Renders_Scrim_Close_And_Content_And_Starts_Closed()
    {
        var cut = DrawerShell();
        var aside = cut.Find("aside");
        Assert.Equal("drawer", aside.GetAttribute("data-small"));
        Assert.Equal("false", aside.GetAttribute("data-open"));
        Assert.NotNull(cut.Find("[data-slot=app-aside-scrim]"));
        Assert.Equal("Close panel", cut.Find("#aside-close").GetAttribute("aria-label"));
        Assert.Contains("panel body", cut.Find("[data-slot=app-aside-panel]").TextContent);
    }

    [Fact]
    public void Toggle_Is_A_Button_With_Aria_Once_Interactive()
    {
        var cut = DrawerShell();
        var btn = cut.Find("[data-slot=aside-toggle] button");
        Assert.Equal("Open panel", btn.GetAttribute("aria-label"));
        Assert.Equal("aside", btn.GetAttribute("aria-controls"));
        Assert.Equal("false", btn.GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Toggle_Opens_And_Close_Button_Closes_The_Drawer()
    {
        var cut = DrawerShell();
        cut.Find("[data-slot=aside-toggle] button").Click();
        Assert.Equal("true", cut.Find("aside").GetAttribute("data-open"));
        Assert.Equal("true", cut.Find("[data-slot=aside-toggle] button").GetAttribute("aria-expanded"));

        cut.Find("#aside-close").Click();
        Assert.Equal("false", cut.Find("aside").GetAttribute("data-open"));
        Assert.Equal("false", cut.Find("[data-slot=aside-toggle] button").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Scrim_Click_And_Escape_Close_The_Drawer()
    {
        var cut = DrawerShell();
        cut.Find("[data-slot=aside-toggle] button").Click();
        cut.Find("[data-slot=app-aside-scrim]").Click();
        Assert.Equal("false", cut.Find("aside").GetAttribute("data-open"));

        cut.Find("[data-slot=aside-toggle] button").Click();
        cut.Find("aside").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal("false", cut.Find("aside").GetAttribute("data-open"));
    }

    [Fact]
    public void Other_Keys_Do_Not_Close_The_Drawer()
    {
        var cut = DrawerShell();
        cut.Find("[data-slot=aside-toggle] button").Click();
        cut.Find("aside").KeyDown(new KeyboardEventArgs { Key = "a" });
        Assert.Equal("true", cut.Find("aside").GetAttribute("data-open"));
    }

    [Fact]
    public async Task Opening_The_Drawer_Locks_Scroll_And_Closing_Releases_It()
    {
        var interop = new TrackingInteropService();
        await using var ctx = new BunitContext();
        ctx.AddLumeoServices();
        ctx.Services.AddSingleton<Lumeo.Services.IComponentInteropService>(interop);
        var cut = ctx.Render<Lumeo.AppShell>(p => p.AddChildContent(b =>
        {
            b.OpenComponent<Lumeo.AsideToggle>(0);
            b.CloseComponent();
            b.OpenComponent<Lumeo.AppAside>(1);
            b.AddAttribute(2, "SmallScreen", Lumeo.AppAside.AsideSmallScreen.Drawer);
            b.CloseComponent();
        }));
        cut.Find("[data-slot=aside-toggle] button").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, interop.LockScrollCallCount));
        cut.Find("#aside-close").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, interop.UnlockScrollCallCount));
    }

    [Fact]
    public void Toggle_Targets_A_Custom_Aside_Id()
    {
        var cut = DrawerShell("details");
        Assert.Equal("details", cut.Find("[data-slot=aside-toggle] button").GetAttribute("aria-controls"));
        Assert.Equal("details", cut.Find("aside").Id);
    }

    [Fact]
    public void Toggle_Label_And_Variant_Are_Parameters()
    {
        var cut = _ctx.Render<Lumeo.AsideToggle>(p => p.Add(a => a.Label, "Show details"));
        Assert.Equal("Show details", cut.Find("a").GetAttribute("aria-label"));
    }

    [Fact]
    public void Close_Label_Is_A_Parameter()
    {
        var cut = _ctx.Render<Lumeo.AppAside>(p => p
            .Add(a => a.SmallScreen, Lumeo.AppAside.AsideSmallScreen.Drawer)
            .Add(a => a.CloseLabel, "Done"));
        Assert.Equal("Done", cut.Find("[data-slot=app-aside-bar] [aria-label]").GetAttribute("aria-label"));
    }

    [Fact]
    public void Outside_A_Shell_The_Drawer_Falls_Back_To_Plain_Links()
    {
        // No shell, so nothing is interactive: the close control and scrim are links, which is
        // what makes the drawer work with JavaScript off.
        var cut = _ctx.Render<Lumeo.AppAside>(p => p.Add(a => a.SmallScreen, Lumeo.AppAside.AsideSmallScreen.Drawer));
        Assert.Equal("a", cut.Find("#aside-close").TagName.ToLowerInvariant());
        Assert.EndsWith("#", cut.Find("#aside-close").GetAttribute("href"));
        Assert.EndsWith("#", cut.Find("[data-slot=app-aside-scrim]").GetAttribute("href"));
        var toggle = _ctx.Render<Lumeo.AsideToggle>();
        Assert.EndsWith("#aside", toggle.Find("a").GetAttribute("href"));
    }

    // ---- brand -----------------------------------------------------------------

    [Fact]
    public void Brand_With_Href_Is_A_Link_Without_Is_Plain()
    {
        var link = _ctx.Render<Lumeo.AppBrand>(p => p.Add(a => a.Label, "Acme").Add(a => a.Href, "/"));
        Assert.Equal("/", link.Find("a[data-slot=app-brand]").GetAttribute("href"));
        Assert.Contains("Acme", link.Find("a").TextContent);

        var plain = _ctx.Render<Lumeo.AppBrand>(p => p.Add(a => a.Label, "Acme"));
        Assert.Empty(plain.FindAll("a"));
        Assert.Contains("Acme", plain.Find("[data-slot=app-brand]").TextContent);
    }

    [Fact]
    public void Brand_Description_And_Truncation()
    {
        var cut = _ctx.Render<Lumeo.AppBrand>(p => p.Add(a => a.Label, "Acme").Add(a => a.Description, "Team space"));
        Assert.Equal("Team space", cut.Find("[data-slot=app-brand-description]").TextContent.Trim());
        Assert.Contains("truncate", cut.Find("[data-slot=app-brand-label]").GetAttribute("class"));
    }

    [Fact]
    public void Brand_Folds_Its_Text_Away_In_A_Collapsed_Sidebar_Rail()
    {
        var cut = _ctx.Render<Lumeo.AppBrand>(p => p.Add(a => a.Label, "Acme"));
        var wrap = cut.Find("[data-slot=app-brand-label]").ParentElement!;
        Assert.Contains("group-data-[collapsible=icon]:sr-only", wrap.GetAttribute("class"));
    }

    [Fact]
    public void Brand_HideLabel_Keeps_The_Name_For_Screen_Readers()
    {
        var cut = _ctx.Render<Lumeo.AppBrand>(p => p.Add(a => a.Label, "Acme").Add(a => a.HideLabel, true).Add(a => a.Href, "/"));
        var wrap = cut.Find("[data-slot=app-brand-label]").ParentElement!;
        Assert.Contains("sr-only", wrap.GetAttribute("class")!.Split(' '));
        Assert.Contains("Acme", cut.Find("a").TextContent);
    }

    [Fact]
    public void Brand_Icon_And_Logo_Slots()
    {
        var withIcon = _ctx.Render<Lumeo.AppBrand>(p => p.Add(a => a.Label, "Acme").Add(a => a.Icon, LumeoIcons.Menu));
        Assert.NotNull(withIcon.Find("[data-slot=app-brand-icon] svg"));

        var withLogo = _ctx.Render<Lumeo.AppBrand>(p => p
            .Add(a => a.Label, "Acme").Add(a => a.Icon, LumeoIcons.Menu)
            .Add(a => a.Logo, (RenderFragment)(b => b.AddMarkupContent(0, "<img alt='' src='x.png'>"))));
        Assert.NotNull(withLogo.Find("[data-slot=app-brand-logo] img"));
        Assert.Empty(withLogo.FindAll("[data-slot=app-brand-icon]"));
    }

    // ---- sidebar composition ---------------------------------------------------

    [Fact]
    public void An_Existing_Sidebar_Is_A_Direct_Child_Of_The_Shell_Grid()
    {
        var cut = _ctx.Render<SidebarProvider>(p => p.AddChildContent(b =>
        {
            b.OpenComponent<Lumeo.AppShell>(0);
            b.AddAttribute(1, "ChildContent", (RenderFragment)(c =>
            {
                c.OpenComponent<SidebarComponent>(0);
                c.AddAttribute(1, "ChildContent", (RenderFragment)(d => d.AddContent(0, "nav")));
                c.CloseComponent();
                c.OpenComponent<Lumeo.AppMain>(2);
                c.CloseComponent();
            }));
            b.CloseComponent();
        }));
        Assert.NotNull(cut.Find("[data-slot=sidebar-wrapper] > [data-slot=app-shell] > [data-slot=sidebar]"));
    }
}
