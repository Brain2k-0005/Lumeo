using System.Globalization;
using Microsoft.Playwright;
using Xunit;

namespace Lumeo.Tests.E2E.Gantt;

/// <summary>
/// v3-ONLY: <c>GanttNav</c>'s Today/Previous/Next period controls (feat/gantt-v3,
/// T4). This is NOT a "delta to pin" like the milestone label offset — v2's
/// <c>Gantt.razor</c> has no navigation controls of any kind. It only exposes the
/// Day/Week/Month/Year zoom toolbar (shared with v3, covered by
/// <c>GanttParityTests.Toolbar_view_mode_switch_recomputes_header_identically</c>)
/// and relies on native horizontal scroll plus a ONE-TIME auto-center-on-today at
/// init (legacy-gantt.js's <c>tryScroll</c>, lines 679-693) — there is no explicit
/// "shift the visible window" or "recenter on today" affordance to click. GanttNav
/// (<c>Today</c>/prev/next buttons + a windowed <c>VisibleRange</c>) is new v3
/// functionality per the design spec, not a rendering-equivalence gap — so this
/// spec has no v2 counterpart and asserts v3's own behavior against the
/// <c>PeriodLabel</c> text GanttNav renders.
///
/// Month view is used throughout: <c>PeriodLabel</c> for Month mode is exactly
/// <c>range.Start:"MMMM yyyy"</c> (GanttChart.razor's <c>PeriodLabel</c> getter), a
/// single unambiguous "MMMM yyyy" string, and Month's <c>GanttScale</c> step is
/// exactly 1 calendar month — both make the shift assertions exact string/date
/// arithmetic instead of pixel-tolerance comparisons.
/// </summary>
public class GanttV3NavTests : GanttParityTestBase
{
    private static DateTime ParseLabel(string label) =>
        DateTime.ParseExact(label, "MMMM yyyy", CultureInfo.InvariantCulture);

    private ILocator PeriodLabelLocator => Page.Locator("[data-testid='gantt-v3-root'] span.text-sm.font-medium");

    // Unlike v3's pure client-side rendering everywhere else in this harness,
    // a GanttNav button click round-trips through this Blazor SERVER host's
    // real SignalR circuit before the label updates — reading the label
    // immediately after ClickAsync races that round-trip. Poll (via
    // Playwright's auto-retrying Assertions.Expect) until it differs from the
    // pre-click text, then read the settled value.
    private async Task<string> ClickAndAwaitLabelChange(ILocator button, string previousText)
    {
        await button.ClickAsync();
        await Assertions.Expect(PeriodLabelLocator).Not.ToHaveTextAsync(previousText, new() { Timeout = 10000 });
        return (await PeriodLabelLocator.TextContentAsync())!;
    }

    [Fact]
    public async Task Next_and_previous_shift_the_period_label_by_exactly_one_month()
    {
        await GotoHost("/e2e/gantt-v3?viewMode=Month&infiniteScroll=0");
        await PeriodLabelLocator.WaitForAsync(new() { Timeout = 15000 });

        var initialText = (await PeriodLabelLocator.TextContentAsync())!;
        var initial = ParseLabel(initialText);

        var next = Page.GetByRole(AriaRole.Button, new() { Name = "Next period" });
        var previous = Page.GetByRole(AriaRole.Button, new() { Name = "Previous period" });

        var afterNextText = await ClickAndAwaitLabelChange(next, initialText);
        var afterNext = ParseLabel(afterNextText);
        Assert.Equal(initial.AddMonths(1), afterNext);

        var afterNext2Text = await ClickAndAwaitLabelChange(next, afterNextText);
        var afterNext2 = ParseLabel(afterNext2Text);
        Assert.Equal(initial.AddMonths(2), afterNext2);

        var afterPrevText = await ClickAndAwaitLabelChange(previous, afterNext2Text);
        var afterPrev2Text = await ClickAndAwaitLabelChange(previous, afterPrevText);
        var backToStart = ParseLabel(afterPrev2Text);
        Assert.Equal(initial, backToStart);
    }

    [Fact]
    public async Task Today_recenters_the_current_window_on_today_preserving_its_width()
    {
        await GotoHost("/e2e/gantt-v3?viewMode=Month&infiniteScroll=0");
        await PeriodLabelLocator.WaitForAsync(new() { Timeout = 15000 });

        // Reproduces GanttChart.ComputeInitialRange's Month branch + GanttParityFixtures.SharedTasks'
        // known min/max dates: minDate = fe1.Start (2026-02-23), maxDate = be6.End (2026-04-03)
        // — the LATEST of every task's (IsMilestone ? Start : End), and be6.End postdates
        // fe-ms's milestone Start (2026-03-08). PadBefore/PadAfter = 12 months for Month mode.
        var rangeStart = new DateTime(2026, 2, 1).AddMonths(-12);
        var rangeEnd = new DateTime(2026, 4, 1).AddMonths(12);
        var width = rangeEnd - rangeStart;

        var initialText = (await PeriodLabelLocator.TextContentAsync())!;
        var initial = ParseLabel(initialText);
        Assert.Equal(rangeStart, initial); // sanity check on the reproduced formula before using it below

        var todayButton = Page.GetByRole(AriaRole.Button, new() { Name = "Today", Exact = true });
        var afterTodayText = await ClickAndAwaitLabelChange(todayButton, initialText);

        var expectedStart = DateTime.Today - new TimeSpan(width.Ticks / 2);
        var afterToday = ParseLabel(afterTodayText);
        Assert.Equal(new DateTime(expectedStart.Year, expectedStart.Month, 1), afterToday);
    }

    // P1 fix (Codex review wave): v3-only — GanttNav's Today button is new v3
    // functionality (see class remarks), so there's no v2 counterpart to
    // compare against here, only v3's own behavior: clicking Today must
    // actually scroll the DOM's horizontal scroll position so the marker is
    // visible, not just recompute VisibleRange (a state change that, on its
    // own, never touches scrollLeft — see GanttTimeline.OnAfterRenderAsync's
    // remarks).
    [Fact]
    public async Task Today_button_scrolls_the_today_marker_into_view()
    {
        await GotoHost("/e2e/gantt-v3?fixture=today&infiniteScroll=0");
        // Codex round 3, P2 #1: GanttChart's shared outer pane is now the scroll
        // owner (and latch target) — see GanttParityVisualTests' matching
        // update for the full reasoning.
        var host = Page.Locator("[data-testid='gantt-v3-root'] div[style*='overflow']").First;
        await host.WaitForAsync(new() { Timeout = 15000 });

        var todayLine = Page.Locator("[data-testid='gantt-v3-root'] .lumeo-gantt-v3-today-tint");
        await todayLine.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15000 });

        // Deflake (CI-only race, review wave round 3): wait for the
        // mount-time scroll-to-today to actually LAND (gantt-v3.js's centerOn
        // stamps this attribute atomically with the scroll itself) BEFORE
        // forcing the viewport away below. Without this, a slow runner could
        // have the component's own initial scroll fire AFTER the manual
        // scroll-away, dragging the marker back into view and failing the
        // very next assertion non-deterministically — invisible locally,
        // where the interop always lands well before this line executes.
        await Assertions.Expect(host).ToHaveAttributeAsync("data-gantt-v3-initial-scroll", "done", new() { Timeout = 15000 });

        // Force the viewport away from today first, so the Today CLICK's own
        // scroll effect is what's actually asserted below — not just the
        // separate auto-center-on-mount behavior this same P1 fix also adds.
        //
        // Deflake round 2 (merge onto master post-#388, diagnosed via a JS
        // scrollLeft/attribute-write log injected into a throwaway repro
        // loop, ~15-20% local repro rate): the "done" wait above only proves
        // the FIRST mount-time centerOn landed — it does not prove no MORE
        // are pending. GanttTimeline.OnAfterRenderAsync updates its own
        // dedup sentinels (_lastSeenScrollHostId/_lastConsumedScrollRequestId/
        // _lastSeenToday) only AFTER several awaited interop round-trips
        // earlier in the same method (SyncDragRegistrationAsync etc.) — on a
        // live Blazor Server/SignalR circuit, a second render can be
        // dispatched and run its OWN OnAfterRenderAsync while the first
        // invocation is still suspended on one of those awaits, reading the
        // still-stale (unset) sentinels and independently deciding a
        // scroll-to-today is still needed. Both calls resolve to the SAME
        // target (harmless for steady-state correctness) but the second,
        // later requestAnimationFrame-scheduled write can land a few
        // milliseconds AFTER this test's own scrollLeft=0 override — same
        // symptom as the single-call race the "done" latch above already
        // guards, just a second occurrence the latch can't see coming since
        // it only fires once. Confirmed pre-existing (present identically on
        // the prior merge commit — GanttTimeline/GanttChart source is byte-for-
        // byte unchanged across this merge), not a geometry/viewport
        // regression from master. Retrying the override absorbs that one
        // extra, already-in-flight write without weakening the assertion
        // itself or the precondition it protects.
        for (var attempt = 0; ; attempt++)
        {
            await host.EvaluateAsync("el => el.scrollLeft = 0");
            try
            {
                await Assertions.Expect(todayLine).Not.ToBeInViewportAsync(new() { Timeout = attempt == 0 ? 1000 : 5000 });
                break;
            }
            catch (PlaywrightException) when (attempt < 2)
            {
                // A still-in-flight duplicate mount-time scroll clobbered our
                // override; it only ever fires once more, so retrying wins.
            }
        }

        await Page.GetByRole(AriaRole.Button, new() { Name = "Today", Exact = true }).ClickAsync();

        await Assertions.Expect(todayLine).ToBeInViewportAsync(new() { Timeout = 10000 });
    }
}
