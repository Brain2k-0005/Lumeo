using System.Globalization;

namespace Lumeo.GanttV3;

/// <summary>
/// The unit of a <see cref="GanttViewMode"/>'s date grid columns. Mirrors the
/// <c>unit</c> field of legacy-gantt.js's <c>VIEW_MODES</c> table
/// (wwwroot/js/legacy-gantt.js, lines 29-36).
/// </summary>
internal enum GanttScaleUnit
{
    Hour,
    Day,
    Month,
    Year,

    /// <summary>
    /// 3-calendar-month columns, aligned to real quarter boundaries
    /// (Jan/Apr/Jul/Oct 1) — backs <see cref="GanttViewMode.Quarter"/> (design
    /// spec Phase 3, T2). Deliberately a SEPARATE unit from <see cref="Month"/>
    /// rather than reusing it with <c>Step=3</c>: <see cref="GanttScale.DateToPixel"/>'s
    /// Month formula has no <c>/cfg.Step</c> division (unlike <see cref="Day"/>'s),
    /// since every mode that has ever used the Month unit (only <see cref="GanttViewMode.Month"/>
    /// itself) has Step=1 — introducing a Step-aware division there purely to
    /// support Quarter would be an unverified, blast-radius-widening change to
    /// already-shipped Month-mode pixel math. A dedicated unit keeps every
    /// Month-mode formula untouched and lets Quarter's own math simply divide
    /// the (already-existing) Month formula's result by 3 — see each method's
    /// own Quarter branch below.
    /// </summary>
    Quarter,
}

/// <summary>
/// The upper (grouping) header row's label kind. Mirrors the
/// <c>headerFmt.upper</c> values in legacy-gantt.js's <c>VIEW_MODES</c> table and the
/// <c>switch (cfg.headerFmt.upper)</c> in <c>render()</c> (legacy-gantt.js lines 386-392).
/// <see cref="None"/> mirrors the empty-string upper format used by
/// <see cref="GanttViewMode.Year"/>, which renders no upper row at all — v2's
/// <c>if (upperText &amp;&amp; ...)</c> guard treats an empty string as falsy and skips it.
/// </summary>
internal enum GanttHeaderUpperKind
{
    /// <summary>No upper row (v2 <c>headerFmt.upper: ''</c>, <see cref="GanttViewMode.Year"/>).</summary>
    None,
    /// <summary>Full month name, e.g. "January" (v2 <c>'month'</c> -&gt; <c>fmtMonth</c>).</summary>
    Month,
    /// <summary>4-digit year, e.g. "2026" (v2 <c>'year'</c> -&gt; <c>fmtYear</c>).</summary>
    Year,
    /// <summary>"{month} {day}", e.g. "January 5" (v2 <c>'day'</c> -&gt; <c>`${fmtMonth(d)} ${d.getDate()}`</c>).</summary>
    Day,

    /// <summary>
    /// ISO-8601 week band, e.g. "W29 Jul 12 – 18" (design spec Phase 3, T2 —
    /// "Upper header week bands with ISO week numbers"). v3-ONLY: v2 has no
    /// equivalent format string anywhere in <c>legacy-gantt.js</c>'s <c>VIEW_MODES</c>
    /// table. Replaces <see cref="Month"/> as <see cref="GanttViewMode.Day"/>'s
    /// own upper-header kind (a deliberate, pinned v2-look-delta — see
    /// <see cref="GanttScale.ViewModes"/>'s remarks on that specific entry);
    /// every OTHER mode's upper kind is unchanged. See
    /// <see cref="GanttScale.UpperRuns"/>'s own remarks for the band-boundary/
    /// week-number computation.
    /// </summary>
    Week,
}

/// <summary>
/// The lower (per-column) header row's label kind. Mirrors the
/// <c>headerFmt.lower</c> values in legacy-gantt.js's <c>VIEW_MODES</c> table and the
/// <c>switch (cfg.headerFmt.lower)</c> in <c>render()</c> (legacy-gantt.js lines 366-375).
/// </summary>
internal enum GanttHeaderLowerKind
{
    /// <summary>2-digit day-of-month, e.g. "05" (v2 <c>fmtDayNum</c>).</summary>
    DayNum,
    /// <summary>"{day}/{month}" (no leading zeros), e.g. "5/1" (v2 <c>`${d.getDate()}/${d.getMonth() + 1}`</c>).</summary>
    WeekRange,
    /// <summary>Short month name, e.g. "Jan" (v2 <c>fmtMonthShort</c>).</summary>
    MonthName,
    /// <summary>4-digit year, e.g. "2026" (v2 <c>fmtYear</c>).</summary>
    YearNum,
    /// <summary>"{hour}:00", 6-hour columns (v2 <c>time6h</c> — same rendering as <see cref="Time12h"/>).</summary>
    Time6h,
    /// <summary>"{hour}:00", 12-hour columns (v2 <c>time12h</c> — same rendering as <see cref="Time6h"/>).</summary>
    Time12h,

    /// <summary>"Q1".."Q4" (design spec Phase 3, T2 — <see cref="GanttViewMode.Quarter"/>'s own lower-row kind). v3-ONLY, no v2 equivalent.</summary>
    QuarterNum,
}

/// <summary>
/// Per-<see cref="GanttViewMode"/> scale configuration: column width, snap unit/step,
/// window padding, and the two header rows' label kinds. Value type mirroring one row
/// of legacy-gantt.js's <c>VIEW_MODES</c> table (wwwroot/js/legacy-gantt.js, lines 29-36) —
/// see <see cref="GanttScale.ViewModes"/> for the exact port of that table.
/// </summary>
internal readonly record struct GanttScaleConfig(
    int ColumnWidth,
    GanttScaleUnit Unit,
    int Step,
    int PadBefore,
    int PadAfter,
    GanttHeaderUpperKind HeaderUpper,
    GanttHeaderLowerKind HeaderLower);

/// <summary>
/// One run of identical, consecutive upper-row labels — e.g. every "Day" column
/// that falls in January collapses into a single "January" run spanning those
/// columns, instead of repeating the label per column. Mirrors v2's
/// <c>lastUpperLabel</c> de-duplication in <c>render()</c>'s header-label loop
/// (legacy-gantt.js lines 351-404: <c>if (upperText &amp;&amp; upperText !== lastUpperLabel)</c>).
/// </summary>
/// <param name="StartIndex">Index into the date-units array (see <see cref="GanttScale.BuildDateUnits"/>) where the run starts.</param>
/// <param name="Span">Number of consecutive columns the run covers.</param>
/// <param name="Label">The upper-row text shared by every column in the run.</param>
internal readonly record struct GanttHeaderRun(int StartIndex, int Span, string Label);

/// <summary>
/// Pure, static date/pixel math for the Gantt v3 timeline — the behavioral
/// source is legacy-gantt.js's <c>VIEW_MODES</c> table plus the <c>render()</c>
/// date-unit generation (lines 166-190), <c>dateToX</c>/<c>xToDate</c> closures
/// (lines 209-256), and the standalone <c>pixelsPerDay()</c> helper (lines
/// 727-734) used to snap drag deltas. Every method here is a faithful C# port
/// of that JS math — no Blazor/JS-interop dependency, so it is unit-testable
/// (and reusable by the v3 render tree, drag math, and parity harness) without
/// a browser.
///
/// TZ/DST safety: every method below operates purely on the <see cref="DateTime"/>
/// values it is given via calendar arithmetic (<c>AddHours</c>/<c>AddDays</c>/
/// <c>AddMonths</c>/<c>AddYears</c>) and calendar-field reads (<c>Year</c>/<c>Month</c>/
/// <c>Day</c>/<c>Hour</c>). None of it ever calls <c>ToLocalTime</c>, <c>ToUniversalTime</c>,
/// or touches <see cref="TimeZoneInfo"/> — so <see cref="DateTime.Kind"/> is irrelevant
/// to the results and no local-timezone DST transition (spring-forward/fall-back) can
/// perturb the math, unlike JS's <c>Date</c> arithmetic (v2's <c>addDays</c>/<c>addMonths</c>
/// construct calendar dates via the local-timezone-aware <c>Date</c> constructor and
/// setters). Callers/tests should still prefer <see cref="DateTimeKind.Utc"/>
/// consistently — not because the math needs it, but so a stray <c>ToLocalTime()</c>
/// introduced later would visibly change values instead of silently matching by
/// accident on a UTC-configured CI box.
/// </summary>
internal static class GanttScale
{
    /// <summary>Row height in pixels for a single task row. Mirrors v2's <c>ROW_HEIGHT</c> (legacy-gantt.js line 38).</summary>
    internal const int RowHeight = 36;

    /// <summary>Default task-bar height in pixels. Mirrors v2's <c>DEFAULT_BAR_HEIGHT</c> (legacy-gantt.js line 39).</summary>
    internal const int DefaultBarHeight = 22;

    /// <summary>Header block height in pixels (both rows combined). Mirrors v2's <c>HEADER_HEIGHT</c> (legacy-gantt.js line 40).</summary>
    internal const int HeaderHeight = 56;

    /// <summary>
    /// Height in pixels of a summary-rollup envelope strip (design spec Phase
    /// 3, T3 — "thin bar spanning children range"; no v2 equivalent, v2 has no
    /// hierarchy at all). Deliberately much thinner than <see cref="DefaultBarHeight"/>
    /// (22px) — it renders flush against the row's OWN bottom edge (see
    /// <c>GanttTimeline.SummaryTop</c>) so it never visually competes with a
    /// hierarchy-parent row's own, independently-dated <c>GanttBar</c>, which
    /// stays centered in the row exactly as before.
    /// </summary>
    internal const int SummaryBarHeight = 8;

    /// <summary>
    /// GanttTree's DEFAULT pane width in pixels (Codex round 4, P2 #2) — the
    /// starting value for the pinned name column before design spec Phase 3,
    /// T5 made it resizable via <c>GanttChart.TreePaneWidth</c>/the tree/timeline
    /// splitter (see <see cref="MinTreePaneWidth"/>/<see cref="MaxTreePaneWidth"/>
    /// for the drag clamps). Renamed from the former fixed `TreePaneWidth`
    /// constant name now that the width genuinely varies at runtime — every
    /// call site that used to read the constant directly now reads the LIVE
    /// effective width instead (see <c>GanttChart.EffectiveTreePaneWidth</c>),
    /// falling back to this default only when uncontrolled and never resized.
    /// </summary>
    internal const int DefaultTreePaneWidth = 224;

    /// <summary>
    /// Floor for the tree pane's pinned name column (design spec Phase 3, T5
    /// — "min/max clamps... justify"). 160px is the smallest width that still
    /// comfortably fits the deepest indent this codebase renders in practice
    /// (a few hierarchy levels * 16px/level — see <c>GanttTree.IndentStyle</c>)
    /// plus the 16px expander/toggle glyph plus a genuinely readable (not
    /// single-character) truncated task name — chosen empirically against
    /// <c>GanttParityFixtures.TreeTasks</c>'s own 3-level hierarchy (depth-2
    /// rows: 32px indent + 16px toggle + name), not an arbitrary round number.
    /// </summary>
    internal const int MinTreePaneWidth = 160;

    /// <summary>
    /// Ceiling for the tree pane's pinned name column (design spec Phase 3,
    /// T5). 640px (roughly 3x the 224px default) is generous enough for a
    /// long task name plus a couple of extra <see cref="Lumeo.GanttV3.GanttTreeColumn"/>
    /// cells' worth of visual breathing room, while still guaranteeing the
    /// timeline pane is never squeezed out of a typical viewport: the shared
    /// scroll pane itself has no hard width ceiling (it scrolls horizontally
    /// without bound), so this cap exists purely to stop a user from dragging
    /// the name column wide enough to push the ENTIRE visible timeline
    /// off-screen on an ordinary (&gt;640px-wide) viewport — a resizable-panel
    /// UX guard, not a layout-correctness requirement.
    /// </summary>
    internal const int MaxTreePaneWidth = 640;

    /// <summary>
    /// Reserved trailing width (px) for <c>GanttChart.TreeHeaderMenu</c> (design
    /// spec Phase 3, T5) when one is supplied — bug fix (Codex review, P2
    /// #8): the tree pane's own total width used to be exactly <see
    /// cref="DefaultTreePaneWidth"/>/<c>TreePaneWidth</c> plus <c>TreeColumns</c>'
    /// widths, with NO allowance for the header menu slot at all, and every
    /// header cell (name column, each TreeColumns cell, the menu itself) is
    /// <c>shrink-0</c> — so the menu, pushed to the trailing edge via
    /// <c>ms-auto</c>, simply had nowhere to fit and was clipped by the
    /// header row's own <c>overflow-hidden</c> (present but genuinely
    /// invisible; only reachable by a script directly scrolling the
    /// otherwise-non-scrollbar'd container, never by a real user). 32px
    /// comfortably fits a single icon-button trigger (this codebase's own
    /// icon-button footprint — see e.g. <c>GanttTree</c>'s own toggle/grip
    /// glyphs at 16px plus padding) — the documented, supported shape
    /// (<c>GanttV3TreePage.razor</c>'s own fixture: a plain "..." trigger
    /// button). A caller supplying meaningfully wider content may still see
    /// clipping; that's a content-sizing concern for THEM to manage (e.g. a
    /// narrower icon-only trigger opening a popover), not a broken default.
    /// </summary>
    internal const int TreeHeaderMenuWidth = 32;

    /// <summary>
    /// Minimum bar pixel width (design spec Phase 3, T7) below which an
    /// in-bar task label falls back to rendering BESIDE the bar instead —
    /// same idea as <see cref="Lumeo.GanttBar"/>'s existing milestone label,
    /// which always renders outside its (small, fixed-size) diamond. v2
    /// (legacy-gantt.js) has NO equivalent narrow-bar threshold to port for
    /// parity: its own regular-bar label (legacy-gantt.js lines 540-550) is an
    /// unconditional SVG &lt;text&gt; node at a fixed x1+PADDING_X offset —
    /// no width comparison, no clipping, no outside-fallback branch anywhere
    /// in that file (verified by a full-file search for "big"/"outside"/
    /// "clip"/"getBBox"/"measureText" — zero matches; the milestone-only
    /// outside-label branch, legacy-gantt.js lines 486-495, is unconditional too,
    /// never width-gated). v2's own label is simply left to visually overflow
    /// a too-narrow bar with nothing protecting it — not a behavior worth
    /// porting for "parity" (parity doctrine: v2 asserts only apply where v2
    /// actually HAS the feature; this is v3-only, REUI-referenced only in
    /// spirit, no REUI pixel spec available). 40px is roughly what's needed
    /// to show 2-3 characters plus an ellipsis at the label's own 12px
    /// (text-xs) font size, given the label's existing 8px-per-side (px-2)
    /// padding — empirically chosen the same way <see cref="MinTreePaneWidth"/>
    /// was (a concrete minimum-readable-content floor), not an arbitrary
    /// round number picked without reasoning.
    /// </summary>
    internal const int MinInBarLabelWidth = 40;

    /// <summary>
    /// Hard ceiling on the rendered date-unit count (<see cref="BuildDateUnits"/>'s
    /// own return list length) <c>GanttChart.HandleRangeExtensionRequestAsync</c>
    /// (design spec Phase 3, T9) will grow <c>VisibleRange</c> to via infinite
    /// scroll, in EITHER direction. DECISION (T9's own explicit "hard cap,
    /// far-side trimming, or documented unbounded? say what breaks first"):
    /// a hard cap — once reached, the affected edge simply stops extending
    /// (identical UX to <c>InfiniteScroll=false</c>'s own v2-parity dead-end,
    /// just reached later), never far-side trimming (trimming the OPPOSITE
    /// edge while extending this one would itself be a SECOND coordinate-
    /// origin shift per extension, on top of the leading-edge one this task
    /// already has to get pixel-exact — doubling the same-frame-correction
    /// surface for a memory saving nothing in this codebase's actual usage
    /// pattern currently needs) and never silently-documented-unbounded.
    ///
    /// WHAT BREAKS FIRST, and why this specific number: <c>GanttTimeline</c>'s
    /// own header row (its <c>@for (var i = 0; i....Units.Count; i++)</c> loops)
    /// renders ONE DOM element PER DATE UNIT, unconditionally — UNLIKE the
    /// row/bar canvas below it (T1's own <c>Virtualize</c>-based fix), the
    /// header has no windowing at all, so it is the first thing to visibly
    /// and measurably degrade under sustained one-directional scrolling, long
    /// before <see cref="DateToPixel"/>'s own double-precision arithmetic
    /// shows any drift (that arithmetic is exact calendar-field math per
    /// <see cref="GanttScale"/>'s own class remarks, not iterative
    /// floating-point accumulation — it does not degrade with range width at
    /// all). 2000 is chosen the same way <see cref="MinInBarLabelWidth"/> was
    /// (a concrete, defensible floor/ceiling, not a round number picked
    /// without reasoning): comfortably generous for ordinary use (Day mode's
    /// own 60-unit-per-extension page means roughly 33 consecutive
    /// leading-edge extensions — many more than one continuous scroll gesture
    /// would ever trigger — before the cap engages; Month/Year/Quarter modes
    /// reach it far later still, since their PadBefore/PadAfter magnitudes
    /// are smaller units-per-page), while still bounding the header to, at
    /// most, a low-thousands DOM node count — an order of magnitude below
    /// where unvirtualized-list rendering typically becomes perceptible.
    /// </summary>
    internal const int MaxInfiniteScrollRangeUnits = 2000;

    /// <summary>
    /// Faithful port of legacy-gantt.js's <c>VIEW_MODES</c> table (lines 29-36). Every
    /// field below is copied verbatim from the corresponding JS literal; see each
    /// <see cref="GanttScaleUnit"/>/<see cref="GanttHeaderUpperKind"/>/<see cref="GanttHeaderLowerKind"/>
    /// member for the v2 string it replaces.
    /// </summary>
    internal static readonly IReadOnlyDictionary<GanttViewMode, GanttScaleConfig> ViewModes =
        new Dictionary<GanttViewMode, GanttScaleConfig>
        {
            // QuarterDay: { columnWidth: 38, unit: 'hour', step: 6,  padBefore: 24, padAfter: 24, headerFmt: { upper: 'day',   lower: 'time6h' } },
            [GanttViewMode.QuarterDay] = new GanttScaleConfig(38, GanttScaleUnit.Hour, 6, 24, 24, GanttHeaderUpperKind.Day, GanttHeaderLowerKind.Time6h),
            // HalfDay:    { columnWidth: 38, unit: 'hour', step: 12, padBefore: 24, padAfter: 24, headerFmt: { upper: 'day',   lower: 'time12h' } },
            [GanttViewMode.HalfDay] = new GanttScaleConfig(38, GanttScaleUnit.Hour, 12, 24, 24, GanttHeaderUpperKind.Day, GanttHeaderLowerKind.Time12h),
            // Day: columnWidth/unit/step/pad are still the exact v2 port (38, day,
            // 1, 60, 60) — ONLY headerFmt.upper deviates from v2's own 'month'.
            // DELIBERATE, PINNED v2 delta (design spec Phase 3, T2 "Look &
            // configurability audit" — "Upper header week bands... in day-level
            // modes"; see gantt-v3-ledger.md): v2's Day-mode upper row groups
            // columns by MONTH ("January" spanning every day column in January);
            // v3's now groups them by ISO-8601 WEEK BAND ("W29 Jul 12 – 18" —
            // see GanttHeaderUpperKind.Week's own remarks and GanttScale.UpperRuns'
            // week-band computation). QuarterDay/HalfDay above are UNCHANGED
            // (still Day-kind, "January 5" per-day upper grouping) — this delta
            // is Day-mode-only, matching the design spec's literal wording.
            [GanttViewMode.Day] = new GanttScaleConfig(38, GanttScaleUnit.Day, 1, 60, 60, GanttHeaderUpperKind.Week, GanttHeaderLowerKind.DayNum),
            // Week:       { columnWidth: 140, unit: 'day', step: 7,  padBefore: 16, padAfter: 16, headerFmt: { upper: 'month', lower: 'weekRange' } },
            [GanttViewMode.Week] = new GanttScaleConfig(140, GanttScaleUnit.Day, 7, 16, 16, GanttHeaderUpperKind.Month, GanttHeaderLowerKind.WeekRange),
            // Month:      { columnWidth: 120, unit: 'month', step: 1, padBefore: 12, padAfter: 12, headerFmt: { upper: 'year', lower: 'monthName' } },
            [GanttViewMode.Month] = new GanttScaleConfig(120, GanttScaleUnit.Month, 1, 12, 12, GanttHeaderUpperKind.Year, GanttHeaderLowerKind.MonthName),
            // Year:       { columnWidth: 120, unit: 'year', step: 1, padBefore: 4,  padAfter: 6,  headerFmt: { upper: '',     lower: 'yearNum' } },
            [GanttViewMode.Year] = new GanttScaleConfig(120, GanttScaleUnit.Year, 1, 4, 6, GanttHeaderUpperKind.None, GanttHeaderLowerKind.YearNum),
            // Quarter (design spec Phase 3, T2 — v3-ONLY, no v2 counterpart, so
            // no "faithful port" comment applies here). Column width/pad chosen
            // to mirror this codebase's own Month/Year convention rather than an
            // external reference: ColumnWidth=120 matches Month/Year's own value
            // (both already settled on 120px as "enough room for a short label at
            // this zoom tier" — Quarter's own lower label, "Q1".."Q4", is even
            // shorter than a month/year number, so 120px is comfortably enough,
            // not a new magic number). PadBefore/PadAfter=4 quarters (1 calendar
            // year) each side — deliberately SYMMETRIC (unlike Year's own 4/6):
            // Year's asymmetry has no documented rationale in this codebase
            // either, and a symmetric one-year window each side is the simplest
            // defensible default for a mode with no v2 precedent to match.
            // Snap unit: Step=1 "quarter" (GanttScaleUnit.Quarter's own
            // 3-calendar-month stride — see its remarks for why this is a
            // dedicated unit instead of Month+Step=3).
            [GanttViewMode.Quarter] = new GanttScaleConfig(120, GanttScaleUnit.Quarter, 1, 4, 4, GanttHeaderUpperKind.Year, GanttHeaderLowerKind.QuarterNum),
        };

    /// <summary>Looks up the <see cref="GanttScaleConfig"/> for a view mode.</summary>
    internal static GanttScaleConfig GetConfig(GanttViewMode mode) => ViewModes[mode];

    /// <summary>
    /// Builds the list of column-start dates covering <paramref name="rangeStart"/>..<paramref name="rangeEnd"/>
    /// (inclusive of both ends where the unit's step lands on them), one entry per
    /// rendered timeline column. Faithful port of the per-unit date-unit generation
    /// in v2's <c>render()</c> (legacy-gantt.js lines 166-190) — <paramref name="rangeStart"/>/
    /// <paramref name="rangeEnd"/> here correspond to v2's already-padded
    /// <c>startDate</c>/<c>endDate</c> locals (padding itself is the windowing caller's
    /// concern — GanttState/GanttTimeline in later tasks — not this pure helper's).
    /// </summary>
    internal static IReadOnlyList<DateTime> BuildDateUnits(GanttViewMode mode, DateTime rangeStart, DateTime rangeEnd, CalendarSystem system = CalendarSystem.Gregorian)
    {
        var cfg = GetConfig(mode);
        var units = new List<DateTime>();

        switch (cfg.Unit)
        {
            case GanttScaleUnit.Day:
            {
                // totalDays = dayDiff(startDate, endDate) + 1; totalColumns = ceil(totalDays / step)
                var totalDays = (int)Math.Round((rangeEnd - rangeStart).TotalDays) + 1;
                var totalColumns = (int)Math.Ceiling(totalDays / (double)cfg.Step);
                for (var i = 0; i < totalColumns; i++)
                    units.Add(rangeStart.AddDays(i * cfg.Step));
                break;
            }
            case GanttScaleUnit.Month:
            {
                // for (let d = startDate; d <= endDate; d = addMonths(d, 1))
                // v2 hardcodes +1 here (legacy-gantt.js:176) rather than reading cfg.step —
                // Month is the only mode using this unit and its VIEW_MODES step is 1,
                // so `cfg.Step` and the literal 1 are equivalent today. Using cfg.Step
                // instead of a hardcoded 1 is a deliberate generalization (keeps this
                // branch correct if a future step-2+ month mode is ever added) that
                // stays byte-identical to v2 for every currently-shipped view mode.
                for (var d = rangeStart; d <= rangeEnd; d = GanttCalendar.AddMonths(system, d, cfg.Step))
                    units.Add(d);
                break;
            }
            case GanttScaleUnit.Year:
            {
                // for (let y = startYear; y <= endYear; y++) dateUnits.push(new Date(y, 0, 1));
                // v2 hardcodes +1 here too (legacy-gantt.js:180) — same note as the Month
                // branch above: Year's VIEW_MODES step is 1, so cfg.Step === 1 today.
                for (var y = GanttCalendar.Year(system, rangeStart); y <= GanttCalendar.Year(system, rangeEnd); y += cfg.Step)
                    units.Add(GanttCalendar.YearStartOf(system, y, rangeStart.Kind));
                break;
            }
            case GanttScaleUnit.Hour:
            {
                // const totalHours = (endDate - startDate) / 3_600_000; for (i = 0; i < totalHours; i += step)
                var totalHours = (rangeEnd - rangeStart).TotalHours;
                for (var i = 0.0; i < totalHours; i += cfg.Step)
                    units.Add(rangeStart.AddHours(i));
                break;
            }
            case GanttScaleUnit.Quarter:
            {
                // No v2 counterpart (Quarter is v3-only — see GanttScaleUnit.Quarter's
                // own remarks). Same "walk by whole units, cfg.Step at a time" shape
                // as the Month branch above, just striding 3*cfg.Step months (one
                // quarter per step) instead of cfg.Step months. rangeStart is
                // assumed quarter-aligned (Jan/Apr/Jul/Oct 1) by the same
                // aligned-origin invariant every other unit-column mode relies on
                // (see AlignToUnitStart's own remarks) — callers construct
                // GanttDateRange accordingly (GanttChart.ApplyPadding's Quarter branch).
                for (var d = rangeStart; d <= rangeEnd; d = GanttCalendar.AddMonths(system, d, 3 * cfg.Step))
                    units.Add(d);
                break;
            }
        }

        return units;
    }

    /// <summary>
    /// Maps a date to its pixel X offset relative to <paramref name="origin"/> (the
    /// first date unit — v2's <c>dateUnits[0]</c>). Faithful port of v2's <c>dateToX</c>
    /// closure (legacy-gantt.js lines 209-230). <paramref name="columnWidthOverride"/>
    /// (default null) scales the result by a caller-supplied column width instead of
    /// the view mode's own config width — v2 threads its <c>columnWidth</c> option
    /// (<c>inst.columnWidth</c>, legacy-gantt.js's <c>render()</c> <c>cfg</c> override,
    /// line 145) through EVERY use of <c>colW</c> including <c>dateToX</c> itself; this
    /// port originally only exposed the override on <see cref="BarGeometry"/>'s
    /// milestone-center term, silently leaving bar/today-marker pixel math on the
    /// mode's DEFAULT width whenever a caller overrode <c>ColumnWidth</c> (Codex
    /// review wave finding) — bars/today visibly misaligned against a
    /// correctly-rescaled header/grid. Callers now pass their EFFECTIVE column width
    /// (override ?? mode default) here explicitly.
    /// </summary>
    internal static double DateToPixel(GanttViewMode mode, DateTime origin, DateTime date, int? columnWidthOverride = null, CalendarSystem system = CalendarSystem.Gregorian)
    {
        var cfg = GetConfig(mode);
        var colW = columnWidthOverride ?? cfg.ColumnWidth;
        if (system == CalendarSystem.Jalali)
            return DateToPixelJalali(cfg, origin, date, colW);
        return cfg.Unit switch
        {
            // if (cfg.unit === 'day') { const days = dayDiff(dateUnits[0], d); return (days / cfg.step) * colW; }
            GanttScaleUnit.Day => ((date.Date - origin.Date).TotalDays / cfg.Step) * colW,
            // if (cfg.unit === 'month') { months = (d.Year-o.Year)*12 + (d.Month-o.Month); dayFraction = (d.getDate()-1)/30; return (months+dayFraction)*colW; }
            GanttScaleUnit.Month => (((date.Year - origin.Year) * 12 + (date.Month - origin.Month)) + (date.Day - 1) / 30.0) * colW,
            // if (cfg.unit === 'year') { years = d.Year-o.Year; dayFraction = (d.getMonth()*30 + d.getDate())/365; return (years+dayFraction)*colW; }
            GanttScaleUnit.Year => ((date.Year - origin.Year) + ((date.Month - 1) * 30 + date.Day) / 365.0) * colW,
            // if (cfg.unit === 'hour') { hours = (d - dateUnits[0]) / 3_600_000; return (hours / cfg.step) * colW; }
            GanttScaleUnit.Hour => ((date - origin).TotalHours / cfg.Step) * colW,
            // No v2 counterpart. Exactly the Month branch's own formula (monthsDiff
            // + dayFraction, in MONTH units) divided by 3 to convert to QUARTER
            // units — a quarter is 3 months, so 3 whole months of offset is
            // exactly 1 quarter-column of pixel distance. Kept as an explicit
            // division of the Month formula (not a separately-derived one) so a
            // future change to Month's own approximation (the /30.0 day-fraction
            // term) can never silently diverge between the two.
            GanttScaleUnit.Quarter => ((((date.Year - origin.Year) * 12 + (date.Month - origin.Month)) + (date.Day - 1) / 30.0) / 3.0) * colW,
            _ => 0,
        };
    }

    /// <summary>
    /// Maps a pixel X offset (relative to <paramref name="origin"/>) back to a date.
    /// Faithful port of v2's <c>xToDate</c> closure (legacy-gantt.js lines 232-252).
    /// Rounds to the nearest whole unit exactly as v2's <c>Math.round</c> does. JS
    /// <c>Math.round</c> rounds an exact half-integer tie toward POSITIVE infinity
    /// (<c>Math.round(-0.5) === -0</c>, <c>Math.round(-2.5) === -2</c>) — NOT away from
    /// zero (that would give -1/-3 for those two examples). <see cref="RoundToInt"/>
    /// mirrors that exact tie-breaking direction; see its own comment for the
    /// implementation. Ties matter here whenever a drag lands on an exact half-column
    /// pixel offset (e.g. Day mode, -19px = half of a 38px column).
    /// </summary>
    internal static DateTime PixelToDate(GanttViewMode mode, DateTime origin, double pixel, int? columnWidthOverride = null, CalendarSystem system = CalendarSystem.Gregorian)
    {
        var cfg = GetConfig(mode);
        var colW = columnWidthOverride ?? cfg.ColumnWidth;
        if (system == CalendarSystem.Jalali)
            return PixelToDateJalali(cfg, origin, pixel, colW);
        return cfg.Unit switch
        {
            // if (cfg.unit === 'day') { days = Math.round((x/colW)*step); return addDays(dateUnits[0], days); }
            GanttScaleUnit.Day => origin.AddDays(RoundToInt((pixel / colW) * cfg.Step)),
            // if (cfg.unit === 'month') { months = Math.round(x/colW); return addMonths(dateUnits[0], months); }
            GanttScaleUnit.Month => origin.AddMonths(RoundToInt(pixel / colW)),
            // if (cfg.unit === 'year') { years = Math.round(x/colW); return new Date(dateUnits[0].getFullYear()+years, 0, 1); }
            GanttScaleUnit.Year => new DateTime(origin.Year + RoundToInt(pixel / colW), 1, 1, 0, 0, 0, origin.Kind),
            // if (cfg.unit === 'hour') { hours = Math.round((x/colW)*step); d.setHours(d.getHours()+hours); return d; }
            GanttScaleUnit.Hour => origin.AddHours(RoundToInt((pixel / colW) * cfg.Step)),
            // No v2 counterpart. Rounds to the nearest WHOLE quarter (mirrors the
            // Month branch's "round to nearest whole month" snapping), then
            // converts quarters -> months (*3) for AddMonths.
            GanttScaleUnit.Quarter => origin.AddMonths(RoundToInt(pixel / colW) * 3),
            _ => origin,
        };
    }

    /// <summary>
    /// Continuous (unsnapped) inverse of <see cref="DateToPixel"/> — LINEARLY
    /// interpolates a date WITHIN its scale unit instead of rounding to the
    /// nearest whole one (Codex round 6, P1 #1). <see cref="PixelToDate"/>'s
    /// rounding is deliberate and load-bearing for DRAG math (a user dragging
    /// a bar in Month/Year view SHOULD snap to whole months/years — that's
    /// the intended UX, and nothing here changes it), but the SAME rounding
    /// used for GanttChart's view-mode-switch center-preservation read
    /// (its <c>ResolveCurrentCenterDateAsync</c> call site) had
    /// a much coarser side effect there: Month/Year's unit is huge relative to
    /// typical scroll-pixel deltas, so reading the live scroll center through
    /// <see cref="PixelToDate"/> snapped it to whichever whole month/year
    /// boundary happened to be nearest — repeated mode switches could visibly
    /// jump the preserved center by up to half a month/year instead of
    /// tracking the actual scrolled-to position. This method is that
    /// non-snapping counterpart, used ONLY by the center-preservation path;
    /// <see cref="PixelToDate"/> itself is UNCHANGED and still backs every
    /// drag/resize computation.
    /// </summary>
    internal static DateTime PixelToDateContinuous(GanttViewMode mode, DateTime origin, double pixel, int? columnWidthOverride = null, CalendarSystem system = CalendarSystem.Gregorian)
    {
        var cfg = GetConfig(mode);
        var colW = columnWidthOverride ?? cfg.ColumnWidth;
        if (system == CalendarSystem.Jalali)
            return PixelToDateContinuousJalali(cfg, origin, pixel, colW);
        return cfg.Unit switch
        {
            // Day/Hour's own DateToPixel formulas are already linear in whole
            // days/hours (TotalDays/TotalHours), so simply not rounding here
            // (AddDays/AddHours both accept fractional values directly) is
            // already the exact continuous inverse — no separate helper needed.
            GanttScaleUnit.Day => origin.Date.AddDays((pixel / colW) * cfg.Step),
            GanttScaleUnit.Month => AddContinuousMonths(origin, pixel / colW),
            GanttScaleUnit.Year => AddContinuousYears(origin, pixel / colW),
            GanttScaleUnit.Hour => origin.AddHours((pixel / colW) * cfg.Step),
            // No v2 counterpart. Reuses AddContinuousMonths (its own bijective,
            // never-collapsing fix from cx6b/cx7 — see its remarks) by converting
            // "pixel/colW" QUARTERS into MONTHS (*3) before delegating — the
            // exact same "divide/multiply by 3" relationship DateToPixel's own
            // Quarter branch above uses, so this stays a genuine inverse of it.
            GanttScaleUnit.Quarter => AddContinuousMonths(origin, (pixel / colW) * 3.0),
            _ => origin,
        };
    }

    // DateToPixel's Month formula is `monthsDiff + (day-1)/30.0` — a FIXED,
    // v2-parity approximation applied to EVERY month regardless of its
    // actual length (legacy-gantt.js's own `dayFraction = (d.getDate()-1)/30`,
    // ported verbatim). Origin is always day-1 of its month here (GanttScale's
    // own aligned-origin invariant — see BuildDateUnits/AlignToUnitStart's
    // remarks), so AddMonths lands on day-1 of the target month too.
    //
    // Bug fix (Codex round 6 review / cx6b, Important #1): a literal analytic
    // inverse of that /30.0 divisor (`dayOffset = fraction*30.0`) overflows a
    // month SHORTER than 30 days (February) past its own last valid day, and
    // a plain `AddDays` let .NET's calendar arithmetic silently roll into the
    // NEXT month (a February 30th doesn't exist) — confirmed live: origin=
    // Jan 1 2026, totalMonths=1.99 landed on 2026-03-02 instead of within
    // February. cx6b's own fix clamped the day offset to [0, daysInMonth-1],
    // which stopped the overflow but introduced a DIFFERENT bug (Codex round
    // 7, P2 #1): every fraction above the month's own saturation point
    // (daysInMonth-1)/30.0 clamps to the SAME offset, so distinct pixel
    // positions in that "unreachable gap" collapse onto the identical date —
    // a real round-trip degeneracy for a live scroll-position probe (which
    // has no guarantee of landing inside the reachable sub-range).
    //
    // Fix (round 7): stop trying to invert DateToPixel's fixed /30.0 divisor
    // at all in the gap region. Instead, scale the fractional part against
    // the TARGET month's own actual day count — `fraction*daysInMonth` — so
    // the WHOLE [0, 1) unit maps bijectively (strictly monotonic, no
    // collapsing) onto that month's whole day range [0, daysInMonth). This
    // can never overflow (fraction<1 implies dayOffset<daysInMonth, always
    // inside the month), needs no clamp, and is exact — round-trips through
    // DateToPixel with zero error — for any month whose length happens to BE
    // 30 (April, June, September, November); for other month lengths it
    // trades a small amount of round-trip fidelity against DateToPixel's own
    // fixed-30 approximation (worst case a handful of pixels, growing with
    // |daysInMonth-30| and with how far into the month the fraction reaches)
    // in exchange for never losing information about the input position.
    // Continuous is a live-probe interpretation, not the same contract as
    // DateToPixel's own forward math, so this trade is the right one.
    private static DateTime AddContinuousMonths(DateTime origin, double totalMonths)
    {
        var whole = Math.Floor(totalMonths);
        var fraction = totalMonths - whole;
        var monthStart = origin.AddMonths((int)whole);
        var daysInMonth = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
        var dayOffset = fraction * daysInMonth;
        return monthStart.AddDays(dayOffset);
    }

    // Same reasoning as AddContinuousMonths, for DateToPixel's Year formula
    // (`yearsDiff + ((month-1)*30+day)/365.0`) — origin is always Jan 1 here.
    //
    // Confirmed SAFE without a clamp (Codex round 6 review / cx6b, Important
    // #1's own follow-up check): DateToPixel's Year formula divides by a
    // FIXED 365.0 regardless of whether the target year is a leap year — it
    // NEVER checks leap-ness, so its own day-of-year term can reach at most
    // 365 (Dec 31 of a non-leap year) and never more. A leap year has 366
    // days, i.e. MORE room than the fixed 365 divisor ever assumes exists —
    // so a fraction approaching (but never reaching) 1.0 here can only ever
    // UNDERSHOOT a leap year's actual Dec 31 (landing a fraction of a day
    // short of it), never overshoot into the following year the way a SHORT
    // month could overshoot into the next month above. No overflow risk, no
    // clamp needed.
    private static DateTime AddContinuousYears(DateTime origin, double totalYears)
    {
        var whole = Math.Floor(totalYears);
        var fraction = totalYears - whole;
        var yearStart = new DateTime(origin.Year + (int)whole, 1, 1, 0, 0, 0, origin.Kind);
        return yearStart.AddDays(fraction * 365.0);
    }

    /// <summary>
    /// Rounds like JS <c>Math.round</c>: half-integer ties round toward POSITIVE
    /// infinity (<c>Math.round(-0.5) === -0</c>, <c>Math.round(2.5) === 3</c>,
    /// <c>Math.round(-2.5) === -2</c>) — .NET's <see cref="Math.Round(double, MidpointRounding)"/>
    /// with <see cref="MidpointRounding.AwayFromZero"/> instead rounds ties away from
    /// zero (would give -1/-3 for the negative examples above), which silently
    /// diverges from v2 at exact half-column pixel offsets (battle-tested review
    /// finding: Day mode, pixel -19 — half of a 38px column — landed one day earlier
    /// in v3 than v2). <c>Math.Floor(value + 0.5)</c> reproduces the JS behavior
    /// exactly: adding 0.5 turns every tie into an exact integer that Floor then
    /// resolves toward positive infinity, same as Math.round's tie-break. Doubles
    /// have 52 bits of mantissa (~15-17 significant decimal digits); the pixel
    /// magnitudes this method ever sees (single/low-double-digit thousands, per the
    /// windowed-range design) are nowhere near where +0.5 could lose precision, so
    /// there is no large-magnitude edge case to worry about here.
    /// </summary>
    // ---- Jalali (Solar Hijri) scale math --------------------------------------------------
    // Month / Quarter / Year columns are one column wide each, exactly like the Gregorian path
    // (a month column is ColumnWidth regardless of its length). Inside a column the position of a
    // date is proportional to the REAL day count of that Jalali month (29/30/31) / year (365/366)
    // instead of the Gregorian path's fixed /30 and /365 approximation, so a bar ending on the last
    // day of Esfand never overshoots (or undershoots) its column.
    private static double DateToPixelJalali(GanttScaleConfig cfg, DateTime origin, DateTime date, int colW)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        double MonthFraction() =>
            (GanttCalendar.MonthsBetween(J, origin, date)) + (GanttCalendar.Day(J, date) - 1) / (double)GanttCalendar.DaysInMonth(J, date);
        return cfg.Unit switch
        {
            GanttScaleUnit.Day => ((date.Date - origin.Date).TotalDays / cfg.Step) * colW,
            GanttScaleUnit.Month => MonthFraction() * colW,
            GanttScaleUnit.Quarter => (MonthFraction() / 3.0) * colW,
            GanttScaleUnit.Year => ((GanttCalendar.Year(J, date) - GanttCalendar.Year(J, origin))
                + (date.Date - GanttCalendar.YearStart(J, date).Date).Days / (double)GanttCalendar.DaysInYear(J, date)) * colW,
            GanttScaleUnit.Hour => ((date - origin).TotalHours / cfg.Step) * colW,
            _ => 0,
        };
    }

    private static DateTime PixelToDateJalali(GanttScaleConfig cfg, DateTime origin, double pixel, int colW)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        return cfg.Unit switch
        {
            GanttScaleUnit.Day => origin.AddDays(RoundToInt((pixel / colW) * cfg.Step)),
            GanttScaleUnit.Month => GanttCalendar.AddMonths(J, origin, RoundToInt(pixel / colW)),
            GanttScaleUnit.Year => GanttCalendar.YearStartOf(J, GanttCalendar.Year(J, origin) + RoundToInt(pixel / colW), origin.Kind),
            GanttScaleUnit.Hour => origin.AddHours(RoundToInt((pixel / colW) * cfg.Step)),
            GanttScaleUnit.Quarter => GanttCalendar.AddMonths(J, origin, RoundToInt(pixel / colW) * 3),
            _ => origin,
        };
    }

    private static DateTime PixelToDateContinuousJalali(GanttScaleConfig cfg, DateTime origin, double pixel, int colW)
    {
        return cfg.Unit switch
        {
            GanttScaleUnit.Day => origin.Date.AddDays((pixel / colW) * cfg.Step),
            GanttScaleUnit.Month => AddContinuousJalaliMonths(origin, pixel / colW),
            GanttScaleUnit.Quarter => AddContinuousJalaliMonths(origin, (pixel / colW) * 3.0),
            GanttScaleUnit.Year => AddContinuousJalaliYears(origin, pixel / colW),
            GanttScaleUnit.Hour => origin.AddHours((pixel / colW) * cfg.Step),
            _ => origin,
        };
    }

    private static DateTime AddContinuousJalaliMonths(DateTime origin, double totalMonths)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        var whole = Math.Floor(totalMonths);
        var monthStart = GanttCalendar.AddMonths(J, origin, (int)whole);
        return monthStart.AddDays((totalMonths - whole) * GanttCalendar.DaysInMonth(J, monthStart));
    }

    private static DateTime AddContinuousJalaliYears(DateTime origin, double totalYears)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        var whole = Math.Floor(totalYears);
        var yearStart = GanttCalendar.YearStartOf(J, GanttCalendar.Year(J, origin) + (int)whole, origin.Kind);
        return yearStart.AddDays((totalYears - whole) * GanttCalendar.DaysInYear(J, yearStart));
    }

    private static int RoundToInt(double value) => (int)Math.Floor(value + 0.5);

    /// <summary>
    /// Snaps <paramref name="date"/> to the start of its scale unit for
    /// <paramref name="mode"/> — day-1 of the month for <see cref="GanttScaleUnit.Month"/>,
    /// Jan-1 for <see cref="GanttScaleUnit.Year"/>, unchanged for
    /// <see cref="GanttScaleUnit.Day"/>/<see cref="GanttScaleUnit.Hour"/> (every date is
    /// already a valid unit start at day/hour granularity).
    /// </summary>
    /// <remarks>
    /// Bug fix (Codex round 3, P2 #6): <see cref="DateToPixel"/>'s Month/Year branches
    /// (above) compute a fractional-unit offset from its own <c>origin</c> parameter,
    /// assuming origin itself sits exactly on a unit boundary — an invariant <c>GanttChart.ComputeInitialRange</c>
    /// establishes explicitly (its own Month/Year branches snap to day-1/Jan-1 before ever
    /// building a <see cref="GanttDateRange"/>), but a naive <c>TimeSpan</c>-based recenter
    /// (e.g. "today ± half the window") lands the new origin mid-month or mid-year,
    /// silently breaking every subsequent pixel computation in that mode. This is the
    /// SAME snapping logic <c>ComputeInitialRange</c> already applies to its own
    /// min/max dates, hoisted here so a caller recentering an EXISTING range (rather
    /// than computing a fresh one from task min/max) can reuse it instead of
    /// re-deriving a second, potentially-diverging copy.
    /// </remarks>
    internal static DateTime AlignToUnitStart(GanttViewMode mode, DateTime date, CalendarSystem system = CalendarSystem.Gregorian, DayOfWeek? firstDayOfWeek = null)
    {
        var cfg = GetConfig(mode);
        if (system == CalendarSystem.Jalali)
        {
            return cfg.Unit switch
            {
                GanttScaleUnit.Month => GanttCalendar.MonthStart(system, date),
                GanttScaleUnit.Year => GanttCalendar.YearStart(system, date),
                GanttScaleUnit.Quarter => GanttCalendar.QuarterStart(system, date),
                GanttScaleUnit.Hour => new DateTime(date.Year, date.Month, date.Day, (date.Hour / cfg.Step) * cfg.Step, 0, 0, date.Kind),
                // Week mode (Day unit, Step 7): columns begin on the week's first day.
                GanttScaleUnit.Day when cfg.Step == 7 => GanttCalendar.WeekStart(date, firstDayOfWeek ?? DayOfWeek.Saturday),
                _ => date,
            };
        }
        return cfg.Unit switch
        {
            GanttScaleUnit.Month => new DateTime(date.Year, date.Month, 1, 0, 0, 0, date.Kind),
            GanttScaleUnit.Year => new DateTime(date.Year, 1, 1, 0, 0, 0, date.Kind),
            // Bug fix (Codex round 11 review, P2 #2): sub-day modes (QuarterDay/
            // HalfDay, Hour unit) previously fell through to the `_ => date`
            // default below — a live-scroll-captured continuous center carries
            // arbitrary minutes/seconds (PixelToDateContinuous's Hour branch is
            // `origin.AddHours(...)`, no rounding), so re-centering on it left the
            // new range's own start (and therefore every subsequent column
            // boundary BuildDateUnits generates from it) sitting at, say,
            // 14:37 instead of a clean 6-/12-hour boundary — every rendered
            // Time6h/Time12h header label would show the wrong time, offset by
            // that same arbitrary remainder. Floors the hour to the nearest
            // multiple of the mode's own step (6 for QuarterDay, 12 for HalfDay)
            // and drops minutes/seconds/sub-second ticks entirely, mirroring
            // the Month/Year branches' own "snap down to the unit's own
            // boundary" semantics.
            GanttScaleUnit.Hour => new DateTime(date.Year, date.Month, date.Day, (date.Hour / cfg.Step) * cfg.Step, 0, 0, date.Kind),
            // Snaps to the start of the date's CALENDAR quarter (Jan/Apr/Jul/Oct
            // 1) — the quarter-granularity analog of the Month branch's "snap to
            // day 1" above. No v2 counterpart.
            GanttScaleUnit.Quarter => new DateTime(date.Year, ((date.Month - 1) / 3) * 3 + 1, 1, 0, 0, 0, date.Kind),
            _ => date,
        };
    }

    /// <summary>
    /// Pixels-per-calendar-day for the given view mode — used to snap a raw drag
    /// pixel delta to whole-day increments regardless of column granularity (e.g.
    /// Week's 140px columns represent 7 days, so 1 day = 20px). Faithful port of
    /// v2's standalone <c>pixelsPerDay()</c> helper (legacy-gantt.js lines 727-734),
    /// used by <c>commitDrag</c> to convert a mouse-move delta into whole days.
    /// </summary>
    internal static double PixelsPerDay(GanttViewMode mode, int? columnWidthOverride = null)
    {
        var cfg = GetConfig(mode);
        var colW = columnWidthOverride ?? cfg.ColumnWidth;
        return cfg.Unit switch
        {
            GanttScaleUnit.Day => colW / (double)cfg.Step,       // Day:1, Week:20
            GanttScaleUnit.Hour => (colW * 24.0) / cfg.Step,
            GanttScaleUnit.Month => colW / 30.0,
            GanttScaleUnit.Year => colW / 365.0,
            // Same fixed 30-day-per-month approximation the Month branch above
            // uses (kept internally self-consistent with DateToPixel's own
            // Quarter formula, which is exactly the Month formula / 3 — see its
            // remarks), times 3 months per quarter-column. No v2 counterpart.
            GanttScaleUnit.Quarter => colW / (30.0 * 3),
            _ => colW,
        };
    }

    /// <summary>
    /// Top pixel offset (relative to the row canvas, i.e. below the header) of a
    /// bar rendered in row slot <paramref name="rowIndex"/> at the given
    /// <paramref name="barHeight"/> — the bar is vertically centered within its
    /// <see cref="RowHeight"/>-tall row. Faithful port of the inline computation
    /// duplicated across v2's regular-bar and milestone branches (legacy-gantt.js:
    /// <c>const barY = rowY + (ROW_HEIGHT - BAR_HEIGHT) / 2;</c>, line 455, where
    /// <c>rowY = HEADER_HEIGHT + idx * ROW_HEIGHT</c>, line 454 — the
    /// <c>HEADER_HEIGHT</c> term is the row CANVAS's own top offset, added by the
    /// caller when it positions the canvas itself, not by this helper). Hoisted
    /// out of GanttBar.razor's own <c>WrapperStyle</c> (T2) so <c>GanttArrowRouting</c>
    /// (T3) can recover the exact same bar-center Y a rendered <c>GanttBar</c> uses,
    /// without a second, potentially-diverging copy of the formula.
    /// </summary>
    internal static double BarTop(int rowIndex, int barHeight) =>
        (rowIndex * RowHeight) + (RowHeight - barHeight) / 2.0;

    /// <summary>
    /// Left pixel offset and width of a task's bar (or, for a milestone, its
    /// diamond's square bounding box) within the timeline canvas. Faithful port
    /// of v2's per-task geometry: milestone branch <c>cx = dateToX(task.start) +
    /// colW/2; half = BAR_HEIGHT/2</c> (legacy-gantt.js lines 461-463, bounding-box
    /// left edge <c>cx - half</c>); regular-bar branch <c>x1 = dateToX(task.start);
    /// x2 = dateToX(addDays(task.end, 1)); barW = max(8, x2 - x1)</c> (legacy-gantt.js
    /// lines 508-510 — the end-date's +1 day makes an inclusive end date render
    /// as a full day-wide segment rather than a zero-width sliver). Hoisted out of
    /// GanttTimeline.razor's own <c>RowItems</c> (T2) so <c>GanttArrowLayer</c> (T3)
    /// computes dependency-arrow endpoints from the IDENTICAL geometry a rendered
    /// <c>GanttBar</c> occupies — one shared formula, not two copies that could
    /// silently drift apart. <paramref name="columnWidth"/> is <c>GanttTimeline</c>'s
    /// own <c>EffectiveColumnWidth</c> (the view mode's column width, or the caller's
    /// override) and is now threaded into EVERY <see cref="DateToPixel"/> call below,
    /// not just the milestone center-of-column offset (Codex review wave fix —
    /// previously only the milestone offset honored a <c>ColumnWidth</c> override;
    /// bar/arrow X positions silently stayed on the mode's DEFAULT width, visibly
    /// misaligned against a correctly-rescaled header/grid). Sharing this helper
    /// keeps arrows and bars equally affected by the override, never just one of
    /// them.
    /// </summary>
    internal static (double X, double Width) BarGeometry(GanttTask task, GanttViewMode mode, DateTime origin, int columnWidth, int barHeight, CalendarSystem system = CalendarSystem.Gregorian)
    {
        // Bug fix (Codex round 8 review, P2 #4): v2's normalizeTasks/parseDate
        // (legacy-gantt.js) truncate every task's Start/End to a plain calendar
        // date — `d.getFullYear()/getMonth()/getDate()`, ALWAYS, unconditional
        // on view mode — BEFORE the renderer ever sees them; v2 has no notion
        // of a sub-day task time anywhere. v3 never had an equivalent
        // truncation step, so a task carrying a real time-of-day (e.g.
        // Start=2026-03-04 14:37) rendered at that exact fractional pixel
        // offset instead of snapping to the day boundary — invisible in Day
        // mode's own coarse columns but visibly wrong in QuarterDay/HalfDay,
        // where a task is supposed to occupy whole quarter/half-day columns
        // starting exactly at their boundary, not wherever a stray time
        // happens to land. Truncated HERE — the single shared geometry
        // formula bars AND arrows both go through (see this method's own
        // remarks) — rather than on GanttTask itself, so a consumer's own
        // Start/End (round-tripped through OnTaskClick, a drag commit, etc.)
        // keeps whatever time-of-day they actually supplied; only the
        // RENDERED POSITION is date-truncated, mirroring v2's own semantic
        // layer (its renderer never sees the untruncated value at all,
        // either) without touching the public data model.
        var start = task.Start.Date;
        var end = task.End.Date;

        if (task.IsMilestone)
        {
            var center = DateToPixel(mode, origin, start, columnWidth, system) + columnWidth / 2.0;
            var half = barHeight / 2.0;
            return (center - half, barHeight);
        }

        var x1 = DateToPixel(mode, origin, start, columnWidth, system);
        var x2 = DateToPixel(mode, origin, end.AddDays(1), columnWidth, system);
        return (x1, Math.Max(8, x2 - x1));
    }

    /// <summary>
    /// The lower (per-column) header row's label for every date unit, in order.
    /// Faithful port of the <c>switch (cfg.headerFmt.lower)</c> block in v2's
    /// <c>render()</c> (legacy-gantt.js lines 366-375).
    /// </summary>
    internal static IReadOnlyList<string> LowerLabels(GanttViewMode mode, IReadOnlyList<DateTime> units, CalendarSystem system = CalendarSystem.Gregorian, CultureInfo? culture = null)
    {
        var cfg = GetConfig(mode);
        var labels = new string[units.Count];
        for (var i = 0; i < units.Count; i++)
            labels[i] = system == CalendarSystem.Jalali
                ? LowerLabelJalali(cfg.HeaderLower, units[i], culture)
                : LowerLabel(cfg.HeaderLower, units[i], culture);
        return labels;
    }

    private static readonly string[] JalaliSeasonNamesFa = ["بهار", "تابستان", "پاییز", "زمستان"];

    private static string LowerLabelJalali(GanttHeaderLowerKind kind, DateTime d, CultureInfo? culture)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        return kind switch
        {
            GanttHeaderLowerKind.DayNum => GanttCalendar.Num(J, GanttCalendar.Day(J, d), culture, 2),
            GanttHeaderLowerKind.WeekRange => $"{GanttCalendar.Num(J, GanttCalendar.Day(J, d), culture)}/{GanttCalendar.Num(J, GanttCalendar.Month(J, d), culture)}",
            GanttHeaderLowerKind.MonthName => GanttCalendar.MonthName(J, d, culture, abbreviated: true),
            GanttHeaderLowerKind.YearNum => GanttCalendar.Num(J, GanttCalendar.Year(J, d), culture),
            // The four Jalali quarters are the four seasons (Farvardin-Khordad = spring, ...).
            GanttHeaderLowerKind.QuarterNum => GanttCalendar.IsPersian(culture)
                ? JalaliSeasonNamesFa[GanttCalendar.QuarterOf(J, d) - 1]
                : $"Q{GanttCalendar.QuarterOf(J, d)}",
            GanttHeaderLowerKind.Time6h or GanttHeaderLowerKind.Time12h => $"{GanttCalendar.Num(J, d.Hour, culture)}:00",
            _ => string.Empty,
        };
    }

    private static string LowerLabel(GanttHeaderLowerKind kind, DateTime d, CultureInfo? culture = null) => kind switch
    {
        // case 'dayNum': lowerText = fmtDayNum(d); -> String(d.getDate()).padStart(2, '0')
        // Locale-independent (plain digits, no month/day NAME involved) — matches
        // v2's own locale-independent String.padStart, so InvariantCulture stays
        // correct here (see the MonthName case below for the case that ISN'T).
        GanttHeaderLowerKind.DayNum => d.Day.ToString("D2", CultureInfo.InvariantCulture),
        // case 'weekRange': lowerText = `${d.getDate()}/${d.getMonth() + 1}`;
        GanttHeaderLowerKind.WeekRange => $"{d.Day}/{d.Month}",
        // case 'monthName': lowerText = fmtMonthShort(d);
        // Bug fix (Codex round 2, P2 #4): v2's fmtMonthShort is
        // `d.toLocaleString(undefined, { month: 'short' })` — the `undefined`
        // locale argument means "the BROWSER's own locale", not hardcoded
        // English. InvariantCulture here forced every v3 chart to always show
        // English month abbreviations regardless of the visiting user's locale,
        // a real parity gap (not a "v2 hardcodes English" case, which was the
        // other hypothesis raised for this finding — checked and ruled out:
        // v2 is locale-AWARE, v3 was locale-BLIND). CurrentCulture mirrors the
        // ASP.NET Core request culture (typically derived from Accept-Language,
        // the server-side equivalent of "the browser's locale"), matching
        // GanttChart.PeriodLabel's own existing CurrentCulture usage.
        GanttHeaderLowerKind.MonthName => d.ToString("MMM", GanttCalendar.Culture(culture)),
        // case 'yearNum': lowerText = fmtYear(d); — plain digits, locale-independent.
        GanttHeaderLowerKind.YearNum => d.Year.ToString(CultureInfo.InvariantCulture),
        // case 'time6h': case 'time12h': lowerText = `${d.getHours()}:00`; — plain digits.
        GanttHeaderLowerKind.Time6h or GanttHeaderLowerKind.Time12h => $"{d.Hour}:00",
        // "Q1".."Q4" — no v2 counterpart (Quarter is v3-only). Locale-independent
        // (a literal "Q" + digit, same precedent as YearNum/DayNum above — no
        // locale renders quarter numbers differently).
        GanttHeaderLowerKind.QuarterNum => $"Q{(d.Month - 1) / 3 + 1}",
        _ => string.Empty,
    };

    /// <summary>
    /// The upper (grouping) header row's label runs — consecutive date units that
    /// share the same upper-row text collapse into one <see cref="GanttHeaderRun"/>.
    /// Empty upper text (<see cref="GanttHeaderUpperKind.None"/>, i.e.
    /// <see cref="GanttViewMode.Year"/>) never starts a run, mirroring v2's
    /// <c>if (upperText &amp;&amp; upperText !== lastUpperLabel)</c> guard (legacy-gantt.js
    /// lines 386-404) — an empty string is falsy in JS and is never emitted.
    /// </summary>
    /// <param name="firstDayOfWeek">
    /// Design spec Phase 3, T2 — the day a <see cref="GanttHeaderUpperKind.Week"/>
    /// band starts on (only <see cref="GanttViewMode.Day"/> uses that kind today).
    /// Null (the default) derives it from <see cref="CultureInfo.CurrentCulture"/>'s
    /// own <c>DateTimeFormat.FirstDayOfWeek</c> — same "culture unless the caller
    /// overrides" precedent as every other culture-derived default in this
    /// codebase (e.g. <c>GanttTimeline.Today</c>'s doc remarks). Ignored entirely
    /// by every OTHER <see cref="GanttHeaderUpperKind"/> — it only ever reaches
    /// <see cref="WeekBandLabel"/>.
    /// </param>
    internal static IReadOnlyList<GanttHeaderRun> UpperRuns(GanttViewMode mode, IReadOnlyList<DateTime> units, DayOfWeek? firstDayOfWeek = null, CalendarSystem system = CalendarSystem.Gregorian, CultureInfo? culture = null)
    {
        var cfg = GetConfig(mode);
        var runs = new List<GanttHeaderRun>();
        if (cfg.HeaderUpper == GanttHeaderUpperKind.None) return runs;

        var effectiveFirstDayOfWeek = firstDayOfWeek ?? CalendarSystemMath.DefaultFirstDayOfWeek(system, GanttCalendar.Culture(culture));
        var runStart = -1;
        string? runLabel = null;
        for (var i = 0; i < units.Count; i++)
        {
            var label = system == CalendarSystem.Jalali
                ? UpperLabelJalali(cfg.HeaderUpper, units[i], effectiveFirstDayOfWeek, culture)
                : UpperLabel(cfg.HeaderUpper, units[i], effectiveFirstDayOfWeek, culture);
            if (label != runLabel)
            {
                if (runStart >= 0) runs.Add(new GanttHeaderRun(runStart, i - runStart, runLabel!));
                runStart = i;
                runLabel = label;
            }
        }
        if (runStart >= 0) runs.Add(new GanttHeaderRun(runStart, units.Count - runStart, runLabel!));
        return runs;
    }

    private static string UpperLabel(GanttHeaderUpperKind kind, DateTime d, DayOfWeek firstDayOfWeek, CultureInfo? culture = null) => kind switch
    {
        // case 'month': upperText = fmtMonth(d); -> d.toLocaleString(undefined, { month: 'long' })
        // Bug fix (Codex round 2, P2 #4) — same v2-parity fix as LowerLabel's
        // MonthName case above: v2's `undefined` locale argument follows the
        // BROWSER's locale, so InvariantCulture's hardcoded English diverged
        // from v2 for any non-English locale.
        GanttHeaderUpperKind.Month => d.ToString("MMMM", GanttCalendar.Culture(culture)),
        // case 'year': upperText = fmtYear(d); — plain digits, locale-independent.
        GanttHeaderUpperKind.Year => d.Year.ToString(CultureInfo.InvariantCulture),
        // case 'day': upperText = `${fmtMonth(d)} ${d.getDate()}`;
        GanttHeaderUpperKind.Day => $"{d.ToString("MMMM", GanttCalendar.Culture(culture))} {d.Day}",
        // No v2 counterpart — see WeekBandLabel's own remarks.
        GanttHeaderUpperKind.Week => WeekBandLabel(d, firstDayOfWeek, culture),
        _ => string.Empty,
    };

    private static string UpperLabelJalali(GanttHeaderUpperKind kind, DateTime d, DayOfWeek firstDayOfWeek, CultureInfo? culture)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        return kind switch
        {
            GanttHeaderUpperKind.Month => GanttCalendar.MonthName(J, d, culture, abbreviated: false),
            GanttHeaderUpperKind.Year => GanttCalendar.Num(J, GanttCalendar.Year(J, d), culture),
            GanttHeaderUpperKind.Day => $"{GanttCalendar.MonthName(J, d, culture, abbreviated: false)} {GanttCalendar.Num(J, GanttCalendar.Day(J, d), culture)}",
            GanttHeaderUpperKind.Week => WeekBandLabelJalali(d, firstDayOfWeek, culture),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Jalali week-band label, e.g. "W29 Mor 12 – 18" ("هفته ۲۹ مرداد ۱۲ – ۱۸" under fa). Band
    /// boundaries follow <paramref name="firstDayOfWeek"/> (Saturday by default under Jalali). The
    /// week number is the Jalali week-of-year: week 1 is the band containing 1 Farvardin, and a band
    /// belongs to the Jalali year its last day falls in (see <see cref="GanttCalendar.JalaliWeekOfYear"/>).
    /// </summary>
    private static string WeekBandLabelJalali(DateTime d, DayOfWeek firstDayOfWeek, CultureInfo? culture)
    {
        const CalendarSystem J = CalendarSystem.Jalali;
        var bandStart = GanttCalendar.WeekStart(d, firstDayOfWeek);
        var bandEnd = bandStart.AddDays(6);
        var week = GanttCalendar.Num(J, GanttCalendar.JalaliWeekOfYear(bandStart, firstDayOfWeek), culture);
        var startMonth = GanttCalendar.MonthName(J, bandStart, culture, abbreviated: true);
        var startDay = GanttCalendar.Num(J, GanttCalendar.Day(J, bandStart), culture);
        var endDay = GanttCalendar.Num(J, GanttCalendar.Day(J, bandEnd), culture);
        var range = GanttCalendar.Month(J, bandStart) == GanttCalendar.Month(J, bandEnd)
            ? $"{startMonth} {startDay} – {endDay}"
            : $"{startMonth} {startDay} – {GanttCalendar.MonthName(J, bandEnd, culture, abbreviated: true)} {endDay}";
        return $"{(GanttCalendar.IsPersian(culture) ? "هفته " : "W")}{week} {range}";
    }

    /// <summary>
    /// Builds one ISO-8601-numbered week-band label, e.g. "W29 Jul 12 – 18" (or
    /// "W1 Dec 29 – Jan 4" when the band spans a month boundary — see below).
    /// Design spec Phase 3, T2 — no v2 counterpart.
    ///
    /// <b>Band boundaries</b> are computed purely from <paramref name="firstDayOfWeek"/>
    /// (the caller's explicit override, or the culture default — see
    /// <see cref="UpperRuns"/>'s own remarks): <paramref name="d"/> is walked back
    /// to the most recent <paramref name="firstDayOfWeek"/> to get the band's
    /// start; the band always spans exactly 7 days. Every date within the SAME
    /// band produces the IDENTICAL label string (both endpoints and the week
    /// number below are derived from the band's own fixed start, never from
    /// <paramref name="d"/> itself beyond locating that start) — required for
    /// <see cref="UpperRuns"/>' consecutive-equal-label merge to collapse an
    /// entire week's worth of Day-mode columns into one run, the same way it
    /// already collapses a month's worth of columns under
    /// <see cref="GanttHeaderUpperKind.Month"/>.
    ///
    /// <b>Week NUMBER</b> is a SEPARATE decision from the band boundary (design
    /// spec constraint: "use the ISO rule ... unless the culture explicitly
    /// overrides it, and make FirstDayOfWeek actually shift the band
    /// boundaries" — two independent knobs). See <see cref="GetWeekNumber"/>.
    /// </summary>
    private static string WeekBandLabel(DateTime d, DayOfWeek firstDayOfWeek, CultureInfo? culture = null)
    {
        var diff = ((int)d.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        var bandStart = d.Date.AddDays(-diff);
        var bandEnd = bandStart.AddDays(6);

        // The week-NUMBER anchor: day 4 of the 7-day band (bandStart+3) — a
        // generalization of ISO 8601's own "a week belongs to the year/week
        // containing its Thursday" rule (Thursday IS day 4 of an ISO week,
        // which always starts on Monday) to a band that may start on a
        // DIFFERENT day when firstDayOfWeek is overridden. Using a single,
        // fixed offset from bandStart (rather than d itself) keeps the
        // computed number IDENTICAL for every date inside the same band, per
        // this method's own "one label per band" contract above.
        var week = GetWeekNumber(bandStart.AddDays(3), culture);

        var range = bandStart.Month == bandEnd.Month
            // Band stays within one month: "Jul 12 – 18" (no need to repeat the
            // month name — this is the common case for a 7-day band).
            ? $"{bandStart.ToString("MMM", GanttCalendar.Culture(culture))} {bandStart.Day} – {bandEnd.Day}"
            // Band crosses a month (or year) boundary: show both endpoints'
            // own month, e.g. "Dec 29 – Jan 4" — omitting the second month
            // here would silently read as "Dec 29 – 4", implying Dec 4 (before
            // Dec 29), which is wrong.
            : $"{bandStart.ToString("MMM d", GanttCalendar.Culture(culture))} – {bandEnd.ToString("MMM d", GanttCalendar.Culture(culture))}";

        return $"W{week} {range}";
    }

    /// <summary>
    /// ISO-8601 week-of-year for <paramref name="date"/> — design spec constraint:
    /// "ISO-8601 week numbers are not <c>Calendar.GetWeekOfYear</c> with default
    /// rules. Use the ISO rule (first week containing the first Thursday) unless
    /// the culture explicitly overrides it."
    ///
    /// When <see cref="CultureInfo.CurrentCulture"/>'s own <c>DateTimeFormat</c>
    /// ALREADY specifies the ISO convention (<see cref="CalendarWeekRule.FirstFourDayWeek"/>
    /// + <see cref="DayOfWeek.Monday"/> — the combination that DEFINES "first
    /// week containing the first Thursday"), this routes through
    /// <see cref="System.Globalization.ISOWeek"/> specifically rather than
    /// <c>Calendar.GetWeekOfYear(date, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday)</c>
    /// directly: .NET's own <c>Calendar.GetWeekOfYear</c> has a documented,
    /// long-standing bug with <see cref="CalendarWeekRule.FirstFourDayWeek"/> for
    /// dates whose ISO week belongs to the ADJACENT calendar year (e.g. Jan 1st
    /// landing in the previous year's week 52/53, or Dec 29th-31st landing in
    /// the next year's week 1) — exactly the "ISO week 1 starts in the previous
    /// December" scenario this task's own test list calls out.
    /// <see cref="System.Globalization.ISOWeek"/> exists specifically to give a
    /// correct answer for that case and is the documented, recommended
    /// replacement.
    ///
    /// Otherwise, the culture has EXPLICITLY chosen a different, non-ISO
    /// week-numbering convention (e.g. <c>en-US</c>: <see cref="CalendarWeekRule.FirstDay"/>
    /// + <see cref="DayOfWeek.Sunday"/>) — honored via the framework's own
    /// <c>Calendar.GetWeekOfYear</c> using THAT culture's own rule/first-day,
    /// matching how a browser rendering that locale would number weeks.
    /// </summary>
    private static int GetWeekNumber(DateTime date, CultureInfo? culture = null)
    {
        var dtfi = (GanttCalendar.Culture(culture)).DateTimeFormat;
        if (dtfi.CalendarWeekRule == CalendarWeekRule.FirstFourDayWeek && dtfi.FirstDayOfWeek == DayOfWeek.Monday)
            return System.Globalization.ISOWeek.GetWeekOfYear(date);
        return dtfi.Calendar.GetWeekOfYear(date, dtfi.CalendarWeekRule, dtfi.FirstDayOfWeek);
    }

    /// <summary>
    /// The culture-appropriate weekend day set — design spec Phase 3, T2's
    /// <c>OffDays</c> parameter default ("region-aware set of off days,
    /// default Sat/Sun by culture"). Constraint: "Off days are region-aware:
    /// default = the culture's weekend, not hardcoded Sat+Sun. If
    /// <see cref="CultureInfo"/> cannot express it directly, derive sensibly and
    /// document the rule" — .NET's <see cref="CultureInfo"/>/<see cref="RegionInfo"/>
    /// have NO "weekend days" API at all (unlike ICU's own <c>getWeekendData</c>),
    /// so this table is sourced directly from Unicode CLDR's own
    /// <c>common/supplemental/supplementalData.xml</c> <c>&lt;weekData&gt;</c>
    /// element (the same reference ICU's <c>getWeekendData</c> draws from) —
    /// fetched from the CLDR repository (unicode-org/cldr, <c>main</c> branch)
    /// while implementing this task:
    /// <code>
    /// weekendStart day="thu" territories="AF"
    /// weekendStart day="fri" territories="BH DZ EG IL IQ IR JO KW LY OM QA SA SD SY YE"
    /// weekendStart day="sat" territories="001"                    (global default)
    /// weekendStart day="sun" territories="IN UG"
    /// weekendEnd   day="fri" territories="AF IR"
    /// weekendEnd   day="sat" territories="BH DZ EG IL IQ JO KW LY OM QA SA SD SY YE"
    /// weekendEnd   day="sun" territories="001"                    (global default)
    /// </code>
    /// Cross-referencing start/end per territory: IR (Iran) = Friday only;
    /// AF (Afghanistan) = Thursday+Friday; BH/DZ/EG/IL/IQ/JO/KW/LY/OM/QA/SA/SD/SY/YE
    /// (Bahrain, Algeria, Egypt, Israel, Iraq, Jordan, Kuwait, Libya, Oman,
    /// Qatar, Saudi Arabia, Sudan, Syria, Yemen) = Friday+Saturday;
    /// IN/UG (India, Uganda) = Sunday only; every other territory (including
    /// UAE, which moved OFF the Friday/Saturday list in a 2022 CLDR update
    /// when it switched to a Sat/Sun week) falls through to the "001" global
    /// default, Saturday+Sunday. The REGION subtag (not the language) is what
    /// determines this — <c>ar-EG</c> and <c>ar-MA</c> share a language but
    /// have DIFFERENT weekends — so this reads <paramref name="culture"/>'s
    /// region via <see cref="RegionInfo"/>, not its language.
    /// </summary>
    internal static IReadOnlySet<DayOfWeek> DefaultOffDays(CultureInfo culture)
    {
        string? region = null;
        try { region = new RegionInfo(culture.Name).TwoLetterISORegionName; }
        catch (ArgumentException)
        {
            // A neutral culture (e.g. "ar", no region subtag) has no
            // RegionInfo — falls through to the global default below, same
            // as any OTHER unlisted region.
        }

        return region switch
        {
            "IR" => new HashSet<DayOfWeek> { DayOfWeek.Friday },
            "AF" => new HashSet<DayOfWeek> { DayOfWeek.Thursday, DayOfWeek.Friday },
            "BH" or "DZ" or "EG" or "IL" or "IQ" or "JO" or "KW" or "LY" or "OM"
                or "QA" or "SA" or "SD" or "SY" or "YE" =>
                new HashSet<DayOfWeek> { DayOfWeek.Friday, DayOfWeek.Saturday },
            "IN" or "UG" => new HashSet<DayOfWeek> { DayOfWeek.Sunday },
            _ => new HashSet<DayOfWeek> { DayOfWeek.Saturday, DayOfWeek.Sunday },
        };
    }
}
