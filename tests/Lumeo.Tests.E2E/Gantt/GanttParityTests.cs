using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;

namespace Lumeo.Tests.E2E.Gantt;

/// <summary>
/// GanttChart geometry harness (feat/gantt-v3, T4). Renders the 12-task fixture
/// (<c>GanttParityFixtures.SharedTasks</c>) through
/// <c>tests/Lumeo.Tests.ServerHost</c>'s <c>/e2e/gantt-v3</c> (<c>GanttChart</c>,
/// plain divs) and asserts every geometry value against
/// <see cref="GanttDayModeMath"/>'s independent re-derivation from the
/// fixture's own dates, so a rendering bug can't hide behind a self-comparison.
///
/// KNOWN INTENTIONAL LOOK: the milestone LABEL sits to the right of the diamond
/// (flex <c>ms-2</c> margin). The milestone DIAMOND geometry itself (bounding
/// box) is asserted strictly; the label's X position is not.
/// </summary>
public class GanttParityTests : GanttParityTestBase
{
    // ── Fixed row-slot indices the flattened row model assigns each task —
    // see GanttParityFixtures.SharedTasks' remarks: a synthetic GroupHeader row
    // is injected before each group's first task and occupies its own slot
    // (the Rows-list position advances for it), so
    // task row indices are offset by however many group headers precede them.
    private static readonly Dictionary<string, int> RowIndex = new()
    {
        ["fe1"] = 1, ["fe2"] = 2, ["fe-ms"] = 3, ["fe3"] = 4, ["fe4"] = 5, ["fe5"] = 6,
        ["be1"] = 8, ["be2"] = 9, ["be3"] = 10, ["be4"] = 11, ["be5"] = 12, ["be6"] = 13,
    };

    private static readonly DateTime Origin = GanttDayModeMath.Origin(new DateTime(2026, 2, 23)); // fe1.Start

    private const double PxTolerance = 1.0;

    // ── Bar count ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Bar_count_is_twelve()
    {
        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        var v3Count = await WaitAndCountV3Bars();

        Assert.Equal(12, v3Count);
    }

    // ── Bar geometry (regular bars) ──────────────────────────────────────────

    [Theory]
    [InlineData("fe1", "2026-02-23", "2026-03-01")]
    [InlineData("fe2", "2026-03-01", "2026-03-08")]
    [InlineData("fe3", "2026-03-08", "2026-03-15")]
    [InlineData("be1", "2026-03-01", "2026-03-10")]
    [InlineData("be2", "2026-03-05", "2026-03-18")]
    [InlineData("be6", "2026-03-28", "2026-04-03")]
    public async Task Bar_x_and_width_match_expected_within_tolerance(string taskId, string startIso, string endIso)
    {
        var start = DateTime.Parse(startIso, CultureInfo.InvariantCulture);
        var end = DateTime.Parse(endIso, CultureInfo.InvariantCulture);
        var (expectedX, expectedWidth) = GanttDayModeMath.BarGeometry(Origin, start, end, isMilestone: false);

        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        var (v3X, v3W) = await ReadV3BarGeometry(taskId);

        AssertClose(expectedX, v3X, PxTolerance, $"{taskId} v3.X");
        AssertClose(expectedWidth, v3W, PxTolerance, $"{taskId} v3.Width");
    }

    // ── Milestone geometry (diamond bounding box strict; label position pinned-not-asserted) ──

    [Fact]
    public async Task Milestone_diamond_bounding_box_matches_expected()
    {
        var (expectedX, expectedWidth) = GanttDayModeMath.BarGeometry(
            Origin, new DateTime(2026, 3, 8), new DateTime(2026, 3, 8), isMilestone: true);

        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Div = Page.Locator("[data-testid='gantt-v3-root'] [data-task-id='fe-ms'][data-milestone='true']");
        var (v3X, v3Width) = ParseBarStyle(await v3Div.GetAttributeAsync("style"));
        var v3Label = await Page.Locator("[data-testid='gantt-v3-root'] .lumeo-gantt-v3-milestone-label").TextContentAsync();

        AssertClose(expectedX, v3X, PxTolerance, "milestone v3.X");
        AssertClose(expectedWidth, v3Width, PxTolerance, "milestone v3.Width");

        // The milestone's name is rendered next to the diamond — the EXACT x offset
        // is a look detail (see class remarks), not asserted here.
        Assert.Equal("Design Sign-off", v3Label);
    }

    // ── Per-task custom colours ───────────────────────────────────────────────

    [Theory]
    [InlineData("fe3", "#f59e0b")]
    [InlineData("be1", "#22c55e")]
    public async Task Custom_bar_color_drives_the_bar_fill(string taskId, string expectedColor)
    {
        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Style = await Page.Locator($"[data-testid='gantt-v3-root'] [data-task-id='{taskId}'] .lumeo-gantt-v3-bar-bg").GetAttributeAsync("style");

        // G4b (2026-08-10 shadcn alignment): the bar-bg background-color now bakes
        // its ~16% tint into a color-mix() expression around the resolved color
        // (see GanttBar.BarBgStyle's own remarks) instead of the raw resolved
        // color plus a Tailwind opacity-* utility — this proves the per-task
        // colour drives the bar.
        Assert.Contains($"background-color:color-mix(in oklab, {expectedColor} 16%, transparent)", v3Style);
    }

    // ── Progress fill (rendered as a CSS % width) ──

    [Theory]
    [InlineData("fe1", 100)]
    [InlineData("fe2", 50)]
    [InlineData("fe3", 0)]
    public async Task Progress_fill_ratio_matches_task_progress(string taskId, int expectedProgress)
    {
        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Style = await Page.Locator($"[data-testid='gantt-v3-root'] [data-task-id='{taskId}'] .lumeo-gantt-v3-bar-progress").GetAttributeAsync("style");
        var v3Match = Regex.Match(v3Style ?? "", @"width:(\d+(?:\.\d+)?)%");
        Assert.True(v3Match.Success, $"progress style missing width%: {v3Style}");
        var v3Ratio = double.Parse(v3Match.Groups[1].Value, CultureInfo.InvariantCulture);

        Assert.Equal(expectedProgress, v3Ratio, 0.01);
    }

    // ── Dependency arrows ─────────────────────────────────────────────────────

    [Fact]
    public async Task Arrow_count_is_three()
    {
        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Arrows = await Page.Locator("[data-testid='gantt-v3-root'] path.lumeo-gantt-v3-arrow").CountAsync();

        Assert.Equal(3, v3Arrows);
    }

    [Theory]
    [InlineData("fe1", "fe2")] // forward, adjacent row
    [InlineData("fe1", "fe5")] // forward, distant row (substitutes for an impossible literal "same row" — see class/fixture remarks)
    [InlineData("be1", "be2")] // backward/target-left (be2 starts before be1 ends)
    public async Task Arrow_endpoints_connect_the_right_bars_within_tolerance(string fromId, string toId)
    {
        var fromRow = RowIndex[fromId];
        var toRow = RowIndex[toId];
        var (fromX, fromW) = ExpectedGeometry(fromId);
        var (toX, toW) = ExpectedGeometry(toId);
        // The arrow overlay's coordinate origin excludes the header height
        // (Codex round 2, P1 #3's sticky-header restructure — see
        // GanttDayModeMath.ArrowPath's own remarks).
        var expectedPoints = GanttDayModeMath.ArrowPath((fromX, fromW, fromRow), (toX, toW, toRow), includeHeaderHeight: false);

        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3D = await Page.Locator($"[data-testid='gantt-v3-root'] path.lumeo-gantt-v3-arrow[data-arrow-from='{fromId}'][data-arrow-to='{toId}']").GetAttributeAsync("d");
        Assert.NotNull(v3D);
        var v3Points = GanttDayModeMath.ParsePathD(v3D!);

        for (var i = 0; i < expectedPoints.Length; i++)
        {
            AssertClose(expectedPoints[i].X, v3Points[i].X, PxTolerance, $"{fromId}->{toId} point[{i}].X");
            AssertClose(expectedPoints[i].Y, v3Points[i].Y, PxTolerance, $"{fromId}->{toId} point[{i}].Y");
        }
    }

    // ── Header label runs, all view modes ────────────────────────────────────

    [Theory]
    [InlineData("QuarterDay")]
    [InlineData("HalfDay")]
    [InlineData("Week")]
    [InlineData("Month")]
    [InlineData("Year")]
    public async Task Header_renders_label_runs_for_every_view_mode(string viewMode)
    {
        await GotoHost($"/e2e/gantt-v3?viewMode={viewMode}&infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Lower = await ReadV3LowerLabelTexts();

        Assert.NotEmpty(v3Lower);
        Assert.All(v3Lower, t => Assert.False(string.IsNullOrWhiteSpace(t), $"{viewMode}: empty lower header cell"));
    }

    [Fact]
    public async Task Day_header_upper_is_an_ISO_week_band()
    {
        // Day mode's upper row is an ISO week band ("W29 Jul 12 - 18"-shaped),
        // its lower row the zero-padded day numbers.
        await GotoHost("/e2e/gantt-v3?viewMode=Day&infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Upper = await ReadV3UpperRunTexts();
        var v3Lower = await ReadV3LowerLabelTexts();

        Assert.NotEmpty(v3Upper);
        Assert.All(v3Upper, t => Assert.Matches(@"^W\d{1,2} ", t));
        Assert.NotEmpty(v3Lower);
        Assert.All(v3Lower, t => Assert.Matches(@"^\d{2}$", t));
    }

    // ── Quarter mode ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Quarter_view_mode_renders()
    {
        // Reachable via the same generic ?viewMode= query mechanism as the other modes.
        await GotoHost("/e2e/gantt-v3?viewMode=Quarter&infiniteScroll=0");
        await WaitAndCountV3Bars();
        var v3Lower = await ReadV3LowerLabelTexts();
        Assert.NotEmpty(v3Lower);
        Assert.All(v3Lower, t => Assert.Matches(@"^Q[1-4]$", t));
    }

    // ── Zoom switcher (interactive, Day/Week/Month/Year — the 4 toolbar buttons) ──

    [Fact]
    public async Task Toolbar_view_mode_switch_recomputes_header()
    {
        await GotoHost("/e2e/gantt-v3?infiniteScroll=0");
        await WaitAndCountV3Bars();
        // Codex round 2, P1 #3: .lumeo-gantt-v3-header wraps ONE extra
        // level (the scroll-synced _headerInnerRef div) before the upper/lower
        // row divs — see GanttTimeline.razor's own remarks for why.
        var v3LowerCellLocator = Page.Locator("[data-testid='gantt-v3-root'] .lumeo-gantt-v3-header > div > div:nth-child(2) > div");
        var v3InitialCount = await v3LowerCellLocator.CountAsync();
        await Page.Locator("[data-testid='gantt-v3-root'] button", new() { HasTextString = "Week" }).ClickAsync();
        // Week's 140px/7-day columns render FAR fewer header cells than Day's
        // 38px/1-day columns for the same fixture range — wait for the count to
        // actually change (a Blazor SERVER round-trip) rather than a blind delay.
        await Assertions.Expect(v3LowerCellLocator).Not.ToHaveCountAsync(v3InitialCount, new() { Timeout = 10000 });
        var v3Lower = await ReadV3LowerLabelTexts();

        // The mode switch recenters the new mode's window around wherever the
        // previous mode's viewport was centered (see
        // GanttChart.HandleViewModeChangedAsync's own remarks), so the header label
        // TEXT depends on the viewport. Verified instead: Week's "d/M" weekRange format.
        Assert.All(v3Lower, l => Assert.Matches(@"^\d{1,2}/\d{1,2}$", l));
    }

    // ── Today marker ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Today_marker_renders_at_expected_x()
    {
        var today = DateTime.Today;
        var origin = GanttDayModeMath.Origin(today.AddDays(-10)); // today-1.Start
        var expectedX = GanttDayModeMath.DateToX(origin, today);

        await GotoHost("/e2e/gantt-v3?fixture=today&infiniteScroll=0");
        await WaitAndCountV3Bars(expectedCountAtLeast: 1);
        // The today marker is a full-column tint (.lumeo-gantt-v3-today-tint) +
        // header dot + accent label. This asserts the tint's OWN left edge is the
        // correct pixel boundary for "today"'s column, cross-checked against the
        // independent ground-truth math (GanttDayModeMath) — structural position
        // only, not styling. State=Attached, not the default Visible, because the
        // tint can be zero-width for Playwright's actionability check.
        var v3Tint = Page.Locator("[data-testid='gantt-v3-root'] .lumeo-gantt-v3-today-tint");
        await v3Tint.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15000 });
        var v3Style = await v3Tint.GetAttributeAsync("style");
        var v3Match = Regex.Match(v3Style ?? "", @"left:(-?\d+(?:\.\d+)?)px");
        Assert.True(v3Match.Success);
        var v3X = double.Parse(v3Match.Groups[1].Value, CultureInfo.InvariantCulture);

        AssertClose(expectedX, v3X, PxTolerance, "today marker X");
    }

    // ── Initial viewport (P1, Codex review wave) ─────────────────────────────
    //
    // Regression: GanttChart.ComputeInitialRange pads ~60 Day-mode columns before
    // the earliest task, and nothing ever moved scrollLeft off its default 0 —
    // the committed Day visual baseline itself showed an empty grid on first
    // paint. Uses the today-anchored fixture (not the shared, date-fixed one):
    // the initial scroll centers on DateTime.Today, and the shared fixture's
    // fixed 2026-03 dates are nowhere near whatever today happens to be when this
    // runs. The today fixture's tasks straddle DateTime.Today by construction.

    [Fact]
    public async Task Initial_viewport_shows_at_least_one_bar()
    {
        await GotoHost("/e2e/gantt-v3?fixture=today&infiniteScroll=0");
        await WaitAndCountV3Bars(expectedCountAtLeast: 1);
        // This assertion polls the POSITIVE case (bar in viewport), so it is
        // immune to the race direction that hit the Today-button spec — a
        // late-landing scroll can only ever make it pass, never spuriously fail.
        // Asserting the scroll's own completion latch first just gives a clearer
        // failure message. Codex round 3, P2 #1: the latch lands on GanttChart's
        // shared outer pane — see GanttParityVisualTests' matching update.
        var v3Host = Page.Locator("[data-testid='gantt-v3-root'] div[style*='overflow']").First;
        await Assertions.Expect(v3Host).ToHaveAttributeAsync("data-gantt-v3-initial-scroll", "done", new() { Timeout = 15000 });
        var v3Bar = Page.Locator("[data-testid='gantt-v3-root'] [data-task-id]").First;
        await Assertions.Expect(v3Bar).ToBeInViewportAsync(new() { Timeout = 15000 });
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static (double X, double Width) ExpectedGeometry(string taskId)
    {
        var (start, end, isMilestone) = taskId switch
        {
            "fe1" => (new DateTime(2026, 2, 23), new DateTime(2026, 3, 1), false),
            "fe2" => (new DateTime(2026, 3, 1), new DateTime(2026, 3, 8), false),
            "fe5" => (new DateTime(2026, 3, 22), new DateTime(2026, 3, 29), false),
            "be1" => (new DateTime(2026, 3, 1), new DateTime(2026, 3, 10), false),
            "be2" => (new DateTime(2026, 3, 5), new DateTime(2026, 3, 18), false),
            _ => throw new ArgumentOutOfRangeException(nameof(taskId)),
        };
        return GanttDayModeMath.BarGeometry(Origin, start, end, isMilestone);
    }

    // Bug fix (CodeRabbit review — test smell): expectedCountAtLeast was
    // accepted but never actually used to wait for anything beyond the FIRST
    // element attaching — every call site happens to pass 1 (or the default),
    // which made the gap invisible, but the contract the parameter implies
    // ("wait until at least N bars exist") was dishonest. Polls CountAsync()
    // up to Playwright's default timeout (bounded, no unbounded retry) instead
    // of returning as soon as element [0] shows up.
    private async Task<int> WaitAndCountAtLeast(ILocator bars, int expectedCountAtLeast)
    {
        await bars.First.WaitForAsync(new() { State = WaitForSelectorState.Attached, Timeout = 15000 });
        var deadline = DateTime.UtcNow.AddMilliseconds(15000);
        int count;
        while ((count = await bars.CountAsync()) < expectedCountAtLeast && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        return count;
    }

    private Task<int> WaitAndCountV3Bars(int expectedCountAtLeast = 1) =>
        WaitAndCountAtLeast(Page.Locator("[data-testid='gantt-v3-root'] [data-task-id]"), expectedCountAtLeast);

    private async Task<(double X, double Width)> ReadV3BarGeometry(string taskId)
    {
        var div = Page.Locator($"[data-testid='gantt-v3-root'] [data-task-id='{taskId}']");
        var style = await div.GetAttributeAsync("style");
        return ParseBarStyle(style);
    }

    private static (double X, double Width) ParseBarStyle(string? style)
    {
        Assert.NotNull(style);
        var x = Regex.Match(style!, @"--lumeo-gantt-bar-x:(-?\d+(?:\.\d+)?)px");
        var w = Regex.Match(style!, @"--lumeo-gantt-bar-w:(-?\d+(?:\.\d+)?)px");
        Assert.True(x.Success && w.Success, $"style missing bar-x/bar-w custom properties: {style}");
        return (double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(w.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    private async Task<List<string>> ReadV3UpperRunTexts()
    {
        // Codex round 2, P1 #3: one extra nesting level — see
        // Toolbar_view_mode_switch_recomputes_header_identically's own note.
        var locator = Page.Locator("[data-testid='gantt-v3-root'] .lumeo-gantt-v3-header > div > div:nth-child(1) > div");
        var count = await locator.CountAsync();
        var result = new List<string>(count);
        for (var i = 0; i < count; i++) result.Add((await locator.Nth(i).TextContentAsync()) ?? "");
        return result;
    }

    private async Task<List<string>> ReadV3LowerLabelTexts()
    {
        var locator = Page.Locator("[data-testid='gantt-v3-root'] .lumeo-gantt-v3-header > div > div:nth-child(2) > div");
        var count = await locator.CountAsync();
        var result = new List<string>(count);
        for (var i = 0; i < count; i++) result.Add((await locator.Nth(i).TextContentAsync()) ?? "");
        return result;
    }

    private static void AssertClose(double expected, double actual, double tolerance, string what)
    {
        Assert.True(Math.Abs(expected - actual) <= tolerance,
            $"{what}: expected {expected}, got {actual} (tolerance {tolerance})");
    }
}
