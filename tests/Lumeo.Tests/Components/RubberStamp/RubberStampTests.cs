using System.Globalization;
using Bunit;
using Lumeo.Tests.Helpers;
using Microsoft.AspNetCore.Components;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.RubberStampTests;

/// <summary>Stamp state, withdraw, callbacks, the seeded look, culture formatting, read-only/disabled, uncontrolled stability, disposal. The drop animation and ink filter are CSS/SVG and are checked in a real browser.</summary>
public class RubberStampTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public RubberStampTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<L.RubberStamp> Render(Action<ComponentParameterCollectionBuilder<L.RubberStamp>>? p = null)
        => _ctx.Render<L.RubberStamp>(b =>
        {
            b.Add(c => c.Title, "Expense report 42")
             .Add(c => c.Approver, "J. Rivera")
             .Add(c => c.ChildContent, (RenderFragment)(t => t.AddContent(0, "Total: 128.00")));
            p?.Invoke(b);
        });

    private static string Decision(IRenderedComponent<L.RubberStamp> cut) => cut.Find("[data-slot=rubber-stamp]").GetAttribute("data-decision")!;

    // ---- look ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_Same_Seed_Gives_The_Same_Look_And_Values_Stay_In_Range()
    {
        Assert.Equal(StampLook.From(7), StampLook.From(7));
        for (var seed = 0; seed < 500; seed++)
        {
            var look = StampLook.From(seed);
            Assert.InRange(Math.Abs(look.Rotation), 2, 9);
            Assert.InRange(look.OffsetX, -12, 12);
            Assert.InRange(look.OffsetY, -8, 8);
            Assert.InRange(look.NoiseSeed, 1, 9999);
        }
        Assert.NotEqual(StampLook.From(1), StampLook.From(2));
    }

    [Fact]
    public void Date_And_Time_Follow_The_Culture()
    {
        var d = new DateTimeOffset(2026, 12, 18, 14, 32, 0, TimeSpan.Zero);
        Assert.Equal("18 DEC 2026", StampLook.DateText(d, new CultureInfo("en-US")));
        Assert.Equal("14:32", StampLook.TimeText(d, new CultureInfo("de-DE")));
        // ICU separates the designator with a narrow no-break space, NLS with a plain one
        Assert.Equal("2:32 PM", StampLook.TimeText(d, new CultureInfo("en-US")).Replace('\u202F', ' '));
        Assert.StartsWith("18 DÉC", StampLook.DateText(d, new CultureInfo("fr-FR")));
    }

    [Theory]
    [InlineData("APPROVED", 21, 188, null)]
    [InlineData("УТВЕРЖДЕНО", 21, 188, 188)]
    public void Long_Words_Are_Squeezed_Into_The_Stamp(string text, double per, double max, int? expected)
        => Assert.Equal(expected, L.RubberStamp.Fit(text, per, max));

    // ---- rendering -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Renders_The_Document_Reference_And_Both_Buttons_Without_A_Stamp()
    {
        var cut = Render(p => p.Add(c => c.Reference, "INV-2026-0042"));
        Assert.Equal("Expense report 42", cut.Find(".lumeo-rs-title").TextContent);
        Assert.Equal("INV-2026-0042", cut.Find("[data-part=reference]").TextContent);
        Assert.Contains("Total: 128.00", cut.Find(".lumeo-rs-body").TextContent);
        Assert.Equal("Approve", cut.Find("[data-kind=approve]").TextContent);
        Assert.Equal("Reject", cut.Find("[data-kind=reject]").TextContent);
        Assert.Empty(cut.FindAll("[data-part=impression]"));
        Assert.Empty(cut.FindAll("[data-kind=withdraw]"));
        Assert.Equal("none", Decision(cut));
    }

    [Fact]
    public void The_Reference_Is_Optional()
        => Assert.Empty(Render().FindAll("[data-part=reference]"));

    // ---- deciding ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Approve_Stamps_The_Page_And_Raises_Both_Callbacks()
    {
        L.RubberStamp.StampDecision? bound = null, via = null;
        var calls = 0;
        var cut = Render(p => p.Add(c => c.Seed, 11)
            .Add(c => c.Culture, new CultureInfo("en-US"))
            .Add(c => c.DecisionChanged, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, d => { bound = d; calls++; }))
            .Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, d => { via = d; calls++; })));
        cut.Find("[data-kind=approve]").Click();
        Assert.Equal(L.RubberStamp.StampDecision.Approved, bound);
        Assert.Equal(L.RubberStamp.StampDecision.Approved, via);
        Assert.Equal(2, calls);
        Assert.Equal("approved", Decision(cut));
        var look = StampLook.From(11);
        var impression = cut.Find("[data-part=impression]");
        Assert.Contains($"--lumeo-rs-rot:{look.Rotation.ToString("0.##", CultureInfo.InvariantCulture)}deg", impression.GetAttribute("style"));
        Assert.Contains("APPROVED", cut.Find(".lumeo-rs-word").TextContent);
        Assert.Contains("J. RIVERA", cut.FindAll(".lumeo-rs-line")[0].TextContent);
        Assert.Contains("FINANCE", cut.FindAll(".lumeo-rs-line")[0].TextContent);
        Assert.Contains(DateTimeOffset.Now.Year.ToString(), cut.FindAll(".lumeo-rs-line")[1].TextContent);
        Assert.Contains(look.NoiseSeed.ToString(), cut.Find("feTurbulence").GetAttribute("seed"));
        Assert.Contains("APPROVED", cut.Find("svg[role=img]").GetAttribute("aria-label"));
        Assert.Equal("true", cut.Find("[data-kind=approve]").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void Reject_Uses_The_Rejected_Word_And_Ink()
    {
        L.RubberStamp.StampDecision? via = null;
        var cut = Render(p => p.Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, d => via = d)));
        cut.Find("[data-kind=reject]").Click();
        Assert.Equal(L.RubberStamp.StampDecision.Rejected, via);
        Assert.Equal("REJECTED", cut.Find(".lumeo-rs-word").TextContent);
        Assert.Equal("rejected", cut.Find(".lumeo-rs-stamp").GetAttribute("data-ink"));
    }

    [Fact]
    public void Once_Stamped_The_Decision_Buttons_Are_Disabled_And_Withdraw_Appears()
    {
        var cut = Render();
        cut.Find("[data-kind=approve]").Click();
        Assert.NotNull(cut.Find("[data-kind=approve]").GetAttribute("disabled"));
        Assert.NotNull(cut.Find("[data-kind=reject]").GetAttribute("disabled"));
        Assert.Equal("Withdraw", cut.Find("[data-kind=withdraw]").TextContent);
        Assert.Equal("APPROVED by J. Rivera", cut.Find("[role=status]").TextContent);
    }

    [Fact]
    public void Each_Impression_Has_Its_Own_Filter_Id()
    {
        var cut = Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Approved));
        var first = cut.Find("filter").Id;
        Assert.Equal($"url(#{first})", cut.Find("g[filter]").GetAttribute("filter"));
    }

    // ---- withdraw -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Withdraw_Fades_The_Ink_Clears_The_Stamp_And_Reports_Null()
    {
        var seen = new List<L.RubberStamp.StampDecision?>();
        var cut = Render(p => p.Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, d => seen.Add(d))));
        cut.Find("[data-kind=reject]").Click();
        cut.Find("[data-kind=withdraw]").Click();
        Assert.NotNull(cut.Find("[data-slot=rubber-stamp]").GetAttribute("data-leaving"));
        cut.WaitForAssertion(() => Assert.Equal("none", Decision(cut)), TimeSpan.FromSeconds(3));
        Assert.Equal(new L.RubberStamp.StampDecision?[] { L.RubberStamp.StampDecision.Rejected, null }, seen);
        Assert.Empty(cut.FindAll("[data-kind=withdraw]"));
        Assert.Null(cut.Find("[data-kind=approve]").GetAttribute("disabled"));
        // and a new decision works again (the click may queue behind the end of the withdrawal)
        cut.Find("[data-kind=approve]").Click();
        cut.WaitForAssertion(() => Assert.Equal("approved", Decision(cut)), TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Withdraw_Returns_Focus_To_The_Decision_Buttons()
    {
        var cut = Render();
        cut.Find("[data-kind=approve]").Click();
        cut.Find("[data-kind=withdraw]").Click();
        cut.WaitForAssertion(() => Assert.Equal("none", Decision(cut)), TimeSpan.FromSeconds(3));
        cut.WaitForAssertion(() => Assert.Contains(_ctx.JSInterop.Invocations, i => i.Identifier == "Blazor._internal.domWrapper.focus"), TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Withdraw_Without_A_Decision_Does_Nothing()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, _ => calls++)));
        await cut.InvokeAsync(() => cut.Instance.WithdrawAsync());
        Assert.Equal(0, calls);
    }

    // ---- bound / uncontrolled -------------------------------------------------------------------------------------------------

    [Fact]
    public void A_Decision_Passed_In_Stamps_The_Page_Without_Raising_Callbacks()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Rejected)
            .Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, _ => calls++))
            .Add(c => c.DecisionChanged, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, _ => calls++)));
        Assert.Equal("rejected", Decision(cut));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void The_Parent_Changing_The_Decision_Updates_And_Clearing_It_Removes_The_Stamp()
    {
        var cut = Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Approved));
        cut.Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Rejected));
        Assert.Equal("rejected", Decision(cut));
        cut.Render(p => p.Add(c => c.Decision, (L.RubberStamp.StampDecision?)null));
        Assert.Equal("none", Decision(cut));
    }

    [Fact]
    public void An_Uncontrolled_Decision_Does_Not_Snap_Back_When_The_Parent_Re_Renders()
    {
        var cut = Render();
        cut.Find("[data-kind=approve]").Click();
        var id = cut.Find("[data-part=impression]").InnerHtml;
        cut.Render();
        cut.Render(p => p.Add(c => c.Title, "Expense report 43"));
        Assert.Equal("approved", Decision(cut));
        Assert.Equal(id, cut.Find("[data-part=impression]").InnerHtml); // not re-stamped either
    }

    [Fact]
    public void A_Bound_Parent_That_Echoes_The_Value_Does_Not_Restamp()
    {
        var cut = Render();
        cut.Find("[data-kind=approve]").Click();
        var before = cut.Find("[data-part=impression]").InnerHtml;
        cut.Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Approved));
        Assert.Equal(before, cut.Find("[data-part=impression]").InnerHtml);
    }

    // ---- department, read-only, disabled ---------------------------------------------------------------------------------------

    [Fact]
    public void Department_Defaults_To_The_Localised_Word_And_Can_Be_Set()
    {
        var def = Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Approved));
        Assert.Contains("FINANCE", def.FindAll(".lumeo-rs-line")[0].TextContent);
        var custom = Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Approved).Add(c => c.Department, "Legal"));
        Assert.Contains("LEGAL", custom.FindAll(".lumeo-rs-line")[0].TextContent);
    }

    [Fact]
    public async Task Disabled_And_ReadOnly_Block_Every_Change()
    {
        var calls = 0;
        var cb = EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, _ => calls++);
        foreach (var disabled in new[] { true, false })
        {
            var cut = Render(p =>
            {
                p.Add(c => c.OnDecision, cb).Add(c => c.DecisionChanged, cb);
                if (disabled) p.Add(c => c.Disabled, true); else p.Add(c => c.ReadOnly, true);
            });
            Assert.NotNull(cut.Find("[data-kind=approve]").GetAttribute("disabled"));
            Assert.NotNull(cut.Find("[data-kind=reject]").GetAttribute("disabled"));
            await cut.InvokeAsync(() => cut.Instance.WithdrawAsync());
            Assert.Equal("none", Decision(cut));
        }
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task A_Read_Only_Stamp_Cannot_Be_Withdrawn()
    {
        var calls = 0;
        var cut = Render(p => p.Add(c => c.Decision, L.RubberStamp.StampDecision.Approved).Add(c => c.ReadOnly, true)
            .Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, _ => calls++)));
        Assert.NotNull(cut.Find("[data-kind=withdraw]").GetAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Instance.WithdrawAsync());
        Assert.Equal("approved", Decision(cut));
        Assert.Equal(0, calls);
    }

    // ---- disposal -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Disposing_During_A_Withdraw_Does_Not_Raise_The_Callback()
    {
        var seen = new List<L.RubberStamp.StampDecision?>();
        var cut = Render(p => p.Add(c => c.OnDecision, EventCallback.Factory.Create<L.RubberStamp.StampDecision?>(this, d => seen.Add(d))));
        cut.Find("[data-kind=approve]").Click();
        var withdraw = cut.InvokeAsync(() => cut.Instance.WithdrawAsync());
        await cut.Instance.DisposeAsync();
        await cut.Instance.DisposeAsync();
        await withdraw;
        await Task.Delay(400);
        Assert.Equal(new L.RubberStamp.StampDecision?[] { L.RubberStamp.StampDecision.Approved }, seen);
    }

    [Fact]
    public void Caller_Class_And_Attributes_Land_On_The_Root()
    {
        var cut = Render(p => p.Add(c => c.Class, "mx-auto").AddUnmatched("style", "--lumeo-rubber-stamp-approved: blue").AddUnmatched("data-x", "1"));
        var root = cut.Find("[data-slot=rubber-stamp]");
        Assert.Contains("mx-auto", root.ClassName);
        Assert.Contains("--lumeo-rubber-stamp-approved: blue", root.GetAttribute("style"));
        Assert.Equal("1", root.GetAttribute("data-x"));
    }
}
