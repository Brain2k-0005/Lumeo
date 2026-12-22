using AngleSharp.Dom;
using Bunit;
using Lumeo.Tests.Helpers;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.Scheduler;

/// <summary>
/// The built-in dialog is OPT-IN and additive. Most of these exist to pin the second half of
/// that promise: a caller's own appointment workflow keeps running whether the dialog is on or
/// off, because displacing it is the one thing this feature must never do.
/// </summary>
public class SchedulerEventDialogTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();

    public SchedulerEventDialogTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly DateTime Anchor = new(2026, 3, 9, 0, 0, 0);   // a Monday

    private static L.SchedulerEvent Existing() =>
        new("e1", "Standup", Anchor.AddHours(9), Anchor.AddHours(10));

    // The start/end editors are DateTimePicker (timed) / DatePicker (all-day) popovers, not a
    // native <input> a bUnit .Change(string) can drive directly anymore. Every query below is
    // scoped to THIS field's own div[data-slot="popover"] root (Popover renders its content
    // inline, not portaled — see Popover.razor), never cut.Find/-FindAll against the whole
    // Scheduler tree: the calendar/month view sits rendered behind the open dialog, and an
    // unscoped search can collide with an unrelated button there (or with the OTHER field's
    // own picker when both start and end are open).
    private static IElement PopoverRoot(IRenderedComponent<L.Scheduler> cut, string dataAttr) =>
        cut.Find($"[{dataAttr}]").ParentElement!.ParentElement!; // button -> popover-trigger -> popover

    // Opens the popover and picks a day/hour/minute, returning the DateTime that ought to have
    // committed. The Popover destroys/recreates its content (including the nested Calendar) on
    // every open/close, so a Calendar opened for the first time after the field was cleared never
    // inherits any previously-seeded anchor — it defaults its displayed month to DateTime.Today
    // (Calendar.razor: "DisplayDate = ... DateOnly.FromDateTime(DateTime.Today)"). Picking THAT
    // day, via Calendar's own aria-label (mirrors DayAriaLabel's "D" format exactly), keeps the
    // lookup independent of any hardcoded month/year. Hour/minute are picked explicitly so the
    // committed value is exact rather than defaulting to midnight (DateTimePicker.UpdateValue
    // commits with a null _timeValue as TimeSpan.Zero).
    private static DateTime PickDateTime(IRenderedComponent<L.Scheduler> cut, string dataAttr, int hour, int minute)
    {
        // Re-fetch the popover root before EACH interaction rather than caching one reference —
        // several of these clicks trigger a re-render, and re-querying matches how the rest of
        // this file drives the DOM (cut.Find/-FindAll fresh each step).
        PopoverRoot(cut, dataAttr).QuerySelector("button")!.Click(); // the trigger — opens the popover

        var today = DateTime.Today;
        var dayLabel = today.ToString("D", System.Globalization.CultureInfo.CurrentCulture);
        PopoverRoot(cut, dataAttr).QuerySelector($"button[aria-label='{dayLabel}']")!.Click();

        // The hours and minutes columns are both role="listbox" — hours first, minutes second in
        // DOM order — and hour 0 / minute 0 BOTH render as "00", so a plain text+class match
        // across the whole popover picks whichever column comes first regardless of which one was
        // meant, clicking the hour column's "00" (SelectHour(0)) when a "00" MINUTE was wanted.
        // Scope each pick to its own listbox.
        var hourText = hour.ToString("D2");
        var minuteText = minute.ToString("D2");
        PopoverRoot(cut, dataAttr).QuerySelectorAll("[role='listbox']")[0]
            .QuerySelectorAll("button").First(b => b.TextContent.Trim() == hourText).Click();
        PopoverRoot(cut, dataAttr).QuerySelectorAll("[role='listbox']")[1]
            .QuerySelectorAll("button").First(b => b.TextContent.Trim() == minuteText).Click();

        return new DateTime(today.Year, today.Month, today.Day, hour, minute, 0);
    }

    // The Clear (x) affordance renders as a SECOND <button> inside DateTimePicker/DatePicker's
    // trigger markup — but a <button> start tag implicitly closes an already-open <button> per
    // the HTML5 tree construction rules, so the browser (and AngleSharp/bUnit, which follows the
    // same algorithm) actually parses it as a SIBLING of the trigger, not a descendant.
    private static void ClickClear(IRenderedComponent<L.Scheduler> cut, string dataAttr) =>
        PopoverRoot(cut, dataAttr).QuerySelector("button[aria-label]")!.Click();

    // Same mechanics as PickDateTime, but for a field that ALREADY carries a value (an editing
    // flow, not a cleared one) — the Calendar seeds its shown month straight from that value, so
    // the target day genuinely needs to be visible without any month navigation, unlike the
    // cleared-field path above where the shown month is unpredictable.
    private static void PickDateTimeAt(IRenderedComponent<L.Scheduler> cut, string dataAttr, DateTime target)
    {
        PopoverRoot(cut, dataAttr).QuerySelector("button")!.Click(); // the trigger — opens the popover

        var dayLabel = target.Date.ToString("D", System.Globalization.CultureInfo.CurrentCulture);
        PopoverRoot(cut, dataAttr).QuerySelector($"button[aria-label='{dayLabel}']")!.Click();

        var hourText = target.Hour.ToString("D2");
        var minuteText = target.Minute.ToString("D2");
        PopoverRoot(cut, dataAttr).QuerySelectorAll("[role='listbox']")[0]
            .QuerySelectorAll("button").First(b => b.TextContent.Trim() == hourText).Click();
        PopoverRoot(cut, dataAttr).QuerySelectorAll("[role='listbox']")[1]
            .QuerySelectorAll("button").First(b => b.TextContent.Trim() == minuteText).Click();
    }

    private IRenderedComponent<L.Scheduler> Render(
        bool dialog,
        IEnumerable<L.SchedulerEvent>? events = null,
        Action<L.SchedulerEvent>? onEventClick = null,
        Action<IEnumerable<L.SchedulerEvent>>? onEventsChanged = null) =>
        _ctx.Render<L.Scheduler>(p =>
        {
            p.Add(c => c.InitialView, L.SchedulerView.Week);
            p.Add(c => c.InitialDate, Anchor);
            p.Add(c => c.Events, events ?? new[] { Existing() });
            p.Add(c => c.BuiltInEventDialog, dialog);
            if (onEventClick is not null) p.Add(c => c.OnEventClick, onEventClick);
            if (onEventsChanged is not null) p.Add(c => c.EventsChanged, onEventsChanged);
        });

    // ── opt-in ───────────────────────────────────────────────────────────────

    [Fact]
    public void Nothing_is_rendered_when_the_dialog_is_off()
    {
        // Off by default, and off means ABSENT: a caller with its own form pays neither markup
        // nor behaviour for a feature it did not ask for.
        var cut = Render(dialog: false);

        Assert.Empty(cut.FindAll("[data-scheduler-dialog]"));
    }

    [Fact]
    public void It_is_off_unless_asked_for()
    {
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Week)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, new[] { Existing() }));

        Assert.Empty(cut.FindAll("[data-scheduler-dialog]"));
    }

    [Fact]
    public void Clicking_an_event_opens_it_for_editing()
    {
        var cut = Render(dialog: true);

        cut.Find("[data-event-instance]").Click();

        Assert.Equal("edit", cut.Find("[data-scheduler-dialog]").GetAttribute("data-scheduler-dialog"));
        Assert.Equal("Standup", cut.Find("[data-scheduler-dialog-title] input, input[data-scheduler-dialog-title]")
                                   .GetAttribute("value"));
    }

    // ── the promise: it never displaces the caller's workflow ────────────────

    [Fact]
    public void The_callers_own_handler_still_fires_with_the_dialog_on()
    {
        // This is the whole point. A consumer keeping its own logging, navigation or analytics
        // on OnEventClick must not lose them by opting into the form.
        L.SchedulerEvent? seen = null;
        var cut = Render(dialog: true, onEventClick: ev => seen = ev);

        cut.Find("[data-event-instance]").Click();

        Assert.NotNull(seen);
        Assert.Equal("e1", seen!.Id);
    }

    [Fact]
    public void The_callers_own_handler_still_fires_with_the_dialog_off()
    {
        L.SchedulerEvent? seen = null;
        var cut = Render(dialog: false, onEventClick: ev => seen = ev);

        cut.Find("[data-event-instance]").Click();

        Assert.NotNull(seen);
    }

    // ── editing ──────────────────────────────────────────────────────────────

    [Fact]
    public void Saving_reports_through_the_same_channel_a_drag_uses()
    {
        // EventsChanged, not a new callback: a consumer that already persists drags gets the
        // dialog's edits without learning anything.
        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = Render(dialog: true, onEventsChanged: evts => pushed = evts);

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");
        cut.Find("[data-scheduler-dialog-save]").Click();

        Assert.NotNull(pushed);
        Assert.Contains(pushed!, e => e.Title == "Renamed");
    }

    [Fact]
    public void Deleting_removes_the_event()
    {
        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = Render(dialog: true, onEventsChanged: evts => pushed = evts);

        cut.Find("[data-event-instance]").Click();
        cut.Find("[data-scheduler-dialog-delete]").Click();

        Assert.NotNull(pushed);
        Assert.Empty(pushed!);
    }

    [Fact]
    public void Cancelling_changes_nothing()
    {
        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = Render(dialog: true, onEventsChanged: evts => pushed = evts);

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");
        cut.Find("[data-scheduler-dialog-cancel]").Click();

        Assert.Null(pushed);
    }

    [Fact]
    public void An_empty_title_cannot_be_saved()
    {
        // The Save button is the only guard the form has, so it has to actually hold.
        var cut = Render(dialog: true);

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("   ");

        Assert.True(cut.Find("[data-scheduler-dialog-save]").HasAttribute("disabled"));
    }

    [Fact]
    public void A_new_event_lands_in_the_first_VISIBLE_calendar()
    {
        // Not the first DECLARED one: creating into a calendar the user has switched off would
        // make the event vanish the moment it is saved.
        var calendars = new[]
        {
            new L.SchedulerCalendar("hidden", "Hidden", Visible: false),
            new L.SchedulerCalendar("shown", "Shown"),
        };

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.BuiltInEventDialog, true));

        // The month grid's own create gesture, rather than reaching for the private handler:
        // a test that calls what the UI cannot reach proves nothing about the UI.
        cut.Find("[data-cell-date]").DoubleClick();

        Assert.Equal("create", cut.Find("[data-scheduler-dialog]").GetAttribute("data-scheduler-dialog"));
        Assert.Equal("Shown", cut.Find("[data-scheduler-dialog-calendar]").TextContent.Trim());
    }

    [Fact]
    public void Calendar_Select_Triggers_Id_Matches_Its_Label_For_So_Click_Outside_Can_Find_It()
    {
        // Review round 1 on PR #481, finding B2: splatting a fixed id onto SelectTrigger
        // directly overrode its own id="@Context.TriggerId" in the render tree, but
        // SelectContent's click-outside registration still looks the trigger up BY
        // Context.TriggerId — now a dangling id nothing in the DOM carried, so
        // components.js's lookup came back null and every mousedown on the open trigger read
        // as "outside", reopening the popover the click was meant to close. The field now
        // gets its id from FormField, the same source the label's `for` reads from, so the two
        // can never drift apart again.
        var calendars = new[] { new L.SchedulerCalendar("team", "Team") };

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.BuiltInEventDialog, true));

        cut.Find("[data-cell-date]").DoubleClick();

        var trigger = cut.Find("[data-scheduler-dialog-calendar]");
        var label = cut.FindAll("label").First(l => l.TextContent.Contains("Calendars"));

        var triggerId = trigger.GetAttribute("id");
        Assert.False(string.IsNullOrEmpty(triggerId));
        Assert.Equal(label.GetAttribute("for"), triggerId);
    }

    // ── the gesture must not be armed when it can do nothing ────────────────

    [Fact]
    public void No_drag_create_gesture_when_nothing_can_handle_it()
    {
        // The views arm drag-create on OnDateSelect.HasDelegate so a gesture that cannot act is
        // never offered. Routing unconditionally through the internal handler armed it for
        // everyone, and on a demo with no OnDateSelect the create gesture then intercepted the
        // drag that MOVES an event — nothing committed. The E2E suite caught it; this pins it
        // where the local gate can see it.
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, new[] { Existing() }));

        Assert.False(cut.FindComponent<L.SchedulerMonthView>().Instance.OnDateSelect.HasDelegate);
        Assert.False(cut.FindComponent<L.SchedulerMonthView>().Instance.OnEventClick.HasDelegate);
    }

    [Fact]
    public void The_gesture_is_armed_when_the_dialog_wants_it()
    {
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, new[] { Existing() })
            .Add(c => c.BuiltInEventDialog, true));

        Assert.True(cut.FindComponent<L.SchedulerMonthView>().Instance.OnDateSelect.HasDelegate);
    }

    [Fact]
    public void The_gesture_is_armed_when_the_caller_wants_it()
    {
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, new[] { Existing() })
            .Add(c => c.OnDateSelect, (L.SchedulerDateRange _) => { }));

        Assert.True(cut.FindComponent<L.SchedulerMonthView>().Instance.OnDateSelect.HasDelegate);
    }

    // ── review round 1 ───────────────────────────────────────────────────────

    [Fact]
    public void A_title_only_edit_does_not_shift_the_time()
    {
        // The dialog is populated from the DISPLAY projection, so its wall-clock values have to
        // be read back through the same projection a drag uses. Storing the display reading
        // rewrote the caller's data into a different frame on every save (Codex review, PR #426).
        var utcStart = new DateTime(2026, 3, 9, 12, 0, 0, DateTimeKind.Utc);
        var ev = new L.SchedulerEvent("e1", "Standup", utcStart, utcStart.AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Week)
            .Add(c => c.InitialDate, utcStart.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.TimeZone, "Europe/Berlin")
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");
        cut.Find("[data-scheduler-dialog-save]").Click();

        Assert.NotNull(pushed);
        var saved = pushed!.Single();
        Assert.Equal("Renamed", saved.Title);
        Assert.Equal(utcStart, saved.Start);
    }

    [Fact]
    public void Switching_to_all_day_drops_the_times_it_hides()
    {
        // The controls become date-only, so leaving the instants behind them intact saved values
        // the user could no longer see — and toggling back revealed them again.
        var start = new DateTime(2026, 3, 9, 14, 30, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Week)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        // The Switch is a clickable control, not an <input> raising onchange.
        cut.Find("[data-scheduler-dialog-allday]").Click();
        cut.Find("[data-scheduler-dialog-save]").Click();

        var saved = pushed!.Single();
        Assert.True(saved.AllDay);
        Assert.Equal(saved.Start.Date, saved.Start);
        Assert.Equal(saved.End.Date, saved.End);
    }

    [Fact]
    public void Creating_in_a_pane_files_it_into_that_pane()
    {
        // Every pane shares one handler, so without the pane's own id a range drawn in the
        // second pane was filed into the first visible calendar and appeared in the wrong column.
        var calendars = new[]
        {
            new L.SchedulerCalendar("team", "Team"),
            new L.SchedulerCalendar("personal", "Personal"),
        };

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.PaneMode, L.SchedulerPaneMode.SideBySide)
            .Add(c => c.BuiltInEventDialog, true));

        var secondPane = cut.FindAll("[data-scheduler-pane]")[1];
        secondPane.QuerySelector("[data-cell-date]")!.DoubleClick();

        Assert.Equal("Personal", cut.Find("[data-scheduler-dialog-calendar]").TextContent.Trim());
    }

    [Fact]
    public void Each_pane_gets_its_own_overflow_popover_ids()
    {
        // The id also keys the global click-outside registry, so two month views sharing one
        // produced a popover that closed the wrong pane — and left the other undismissable.
        var calendars = new[]
        {
            new L.SchedulerCalendar("team", "Team"),
            new L.SchedulerCalendar("personal", "Personal"),
        };

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            // Enough on ONE day to overflow the cell's lane budget — the overflow popover is
            // the only thing that renders these ids.
            .Add(c => c.Events, Enumerable.Range(0, 16)
                .Select(i => new L.SchedulerEvent($"e{i}", $"E{i}", Anchor.AddHours(9), Anchor.AddHours(10))
                {
                    CalendarId = i % 2 == 0 ? "team" : "personal",
                })
                .ToArray())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.PaneMode, L.SchedulerPaneMode.SideBySide));

        // The popover only exists while it is open, so open one in EACH pane and compare.
        foreach (var pane in cut.FindAll("[data-scheduler-pane]"))
        {
            pane.QuerySelector("[data-testid='month-more-events']")!.Click();
        }

        var ids = cut.FindAll("[data-testid='month-more-popover']")
                     .Select(e => e.Id!)
                     .ToList();

        Assert.Equal(2, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    // -- review round 2 --------------------------------------------------------

    [Fact]
    public void Turning_all_day_off_does_not_move_the_event_a_day()
    {
        // ToDisplay leaves all-day instants untouched, so they were never projected. Inverting
        // one on save moved a 00:00Z event to the previous date when the user did nothing but
        // switch all-day off (Codex review, PR #426).
        var utcMidnight = new DateTime(2026, 3, 9, 0, 0, 0, DateTimeKind.Utc);
        var ev = new L.SchedulerEvent("e1", "Offsite", utcMidnight, utcMidnight.AddDays(1))
        {
            AllDay = true,
        };

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, utcMidnight.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.TimeZone, "Europe/Berlin")
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        cut.Find("[data-scheduler-dialog-allday]").Click();   // all-day OFF
        cut.Find("[data-scheduler-dialog-save]").Click();

        var saved = pushed!.Single();
        Assert.False(saved.AllDay);
        Assert.Equal(utcMidnight.Date, saved.Start.Date);

        // And in the frame the dialog SHOWED them in. Keeping the UTC kind on an event that
        // is now timed would have the next render project it — 00:00Z drawn at 01:00 Berlin,
        // an hour the user never typed.
        Assert.Equal(DateTimeKind.Unspecified, saved.Start.Kind);
        Assert.Equal(new DateTime(2026, 3, 9, 0, 0, 0), saved.Start);
        Assert.Equal(saved.Start, L.SchedulerTimeZoneProjection.ToDisplay(saved.Start,
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin")));
    }

    [Fact]
    public void An_all_day_event_saved_from_the_dialog_still_renders()
    {
        // All-day ends are EXCLUSIVE, so collapsing both bounds to the same midnight produced a
        // zero-length event that the expander's End > rangeStart check dropped on the spot.
        var start = new DateTime(2026, 3, 9, 14, 30, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        cut.Find("[data-scheduler-dialog-allday]").Click();
        cut.Find("[data-scheduler-dialog-save]").Click();

        var saved = pushed!.Single();
        Assert.True(saved.End > saved.Start);

        // And it is still on screen — the assertion the span rule exists for.
        cut.Render(p => p.Add(c => c.Events, pushed!.ToArray()));
        Assert.NotEmpty(cut.FindAll("[data-event-instance]"));
    }

    [Fact]
    public void Deleting_an_event_whose_id_is_duplicated_removes_nothing()
    {
        // RemoveAll turned an ambiguous id — which the drag path refuses to act on — into
        // silent multi-record data loss.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var events = new[]
        {
            new L.SchedulerEvent("dup", "First", start, start.AddHours(1)),
            new L.SchedulerEvent("dup", "Second", start.AddDays(1), start.AddDays(1).AddHours(1)),
        };

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, events)
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.FindAll("[data-event-instance]")[0].Click();
        cut.Find("[data-scheduler-dialog-delete]").Click();

        // Either nothing was pushed at all, or what was pushed still holds both records.
        Assert.Equal(2, (pushed ?? events).Count());
    }

    [Fact]
    public void A_custom_handler_learns_which_pane_the_selection_came_from()
    {
        // With the built-in dialog off, a caller running its own creation workflow saw one
        // selection shape from every pane and could not file the event into the right column.
        var calendars = new[]
        {
            new L.SchedulerCalendar("team", "Team"),
            new L.SchedulerCalendar("personal", "Personal"),
        };

        L.SchedulerDateRange? seen = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.PaneMode, L.SchedulerPaneMode.SideBySide)
            .Add(c => c.OnDateSelect, (L.SchedulerDateRange r) => seen = r));

        var secondPane = cut.FindAll("[data-scheduler-pane]")[1];
        secondPane.QuerySelector("[data-cell-date]")!.DoubleClick();

        Assert.Equal("personal", seen?.CalendarId);
    }

    [Fact]
    public void An_overlaid_selection_carries_no_calendar()
    {
        // The counterpart: with the views overlaid no single calendar owns the gesture, and
        // inventing one would tell the caller something untrue.
        L.SchedulerDateRange? seen = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, new[] { new L.SchedulerCalendar("team", "Team") })
            .Add(c => c.OnDateSelect, (L.SchedulerDateRange r) => seen = r));

        cut.FindAll("[data-cell-date]")[0].DoubleClick();

        Assert.NotNull(seen);
        Assert.Null(seen!.CalendarId);
    }

    [Fact]
    public void Saving_an_event_whose_id_is_duplicated_changes_nothing_and_still_closes()
    {
        // The save side of the same ambiguity: writing onto the first match would corrupt the
        // wrong record. Leaving the dialog open instead would have the user pressing Save
        // against a form that can never commit, with nothing to distinguish that from a slow
        // render — so the collection is untouched AND the dialog closes.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var events = new[]
        {
            new L.SchedulerEvent("dup", "First", start, start.AddHours(1)),
            new L.SchedulerEvent("dup", "Second", start.AddDays(1), start.AddDays(1).AddHours(1)),
        };

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, events)
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.FindAll("[data-event-instance]")[0].Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");
        cut.Find("[data-scheduler-dialog-save]").Click();

        Assert.Null(pushed);
        // The content stays mounted through the exit transition, so openness is the
        // aria state, not the presence of the markup.
        Assert.Equal("false", cut.Find("[role='dialog']").GetAttribute("aria-modal"));
    }

    [Fact]
    public void A_title_only_edit_leaves_an_all_day_end_exactly_as_the_caller_set_it()
    {
        // The one-day floor exists for the case where the end would otherwise be EMPTY. Applying
        // it to an end the caller already set — an all-day event carrying a same-day afternoon
        // end, which the layout reads as one day either way — re-dates their data on an edit
        // that never touched it, which is the same defect as shifting a start.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var end = new DateTime(2026, 3, 9, 17, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Offsite", start, end) { AllDay = true };

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");
        cut.Find("[data-scheduler-dialog-save]").Click();

        var saved = pushed!.Single();
        Assert.Equal("Renamed", saved.Title);
        Assert.Equal(end, saved.End);
    }

    // -- review round 3 --------------------------------------------------------

    [Fact]
    public void An_edit_that_resolves_to_nothing_reports_nothing()
    {
        // The parent can drop the event while the dialog stands open on it — a poll landing, a
        // sibling deleting it. The edit then lands nowhere, and reporting it on OnEventChange
        // while EventsChanged carried the unchanged collection told consumers two contradictory
        // things about an edit that had gone nowhere (Codex review, PR #426).
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));
        var survivor = new L.SchedulerEvent("e2", "Retro", start.AddDays(1), start.AddDays(1).AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        L.SchedulerEvent? reported = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev, survivor })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.OnEventChanged, (L.SchedulerEvent e) => reported = e)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-id='e1']").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");

        // It goes away underneath the open form.
        cut.Render(p => p.Add(c => c.Events, new[] { survivor }));

        cut.Find("[data-scheduler-dialog-save]").Click();

        Assert.Null(reported);
        Assert.Null(pushed);
        Assert.Equal("false", cut.Find("[role='dialog']").GetAttribute("aria-modal"));
    }

    [Fact]
    public void The_split_control_needs_two_VISIBLE_calendars_not_two_declared_ones()
    {
        // ShowsPanes refuses a split with one visible calendar, so offering the control there
        // flips its own label to "Merge panes" over a layout that never splits.
        var calendars = new[]
        {
            new L.SchedulerCalendar("team", "Team"),
            new L.SchedulerCalendar("personal", "Personal", Visible: false),
        };

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.PaneMode, L.SchedulerPaneMode.SideBySide));

        Assert.Empty(cut.FindAll("[data-scheduler-pane-toggle]"));
        Assert.Empty(cut.FindAll("[data-scheduler-pane]"));

        // Switching the second one back on brings both the panes and the control with it.
        cut.Find("[data-scheduler-calendar='personal']").Click();
        Assert.Single(cut.FindAll("[data-scheduler-pane-toggle]"));
        Assert.Equal(2, cut.FindAll("[data-scheduler-pane]").Count);
    }

    // -- review round 4 --------------------------------------------------------

    [Fact]
    public void A_cleared_date_field_blocks_the_save_instead_of_restoring_what_it_hid()
    {
        // The parser keeps the previous value on unparseable input, which is what lets a user
        // retype a date without the field destroying itself mid-keystroke. Clearing it and
        // pressing Save therefore committed a date the form no longer showed them.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        // The DateTimePicker's own Clear affordance, rendered whenever Clearable and a value
        // is present.
        ClickClear(cut, "data-scheduler-dialog-start");

        var save = cut.Find("[data-scheduler-dialog-save]");
        Assert.True(save.HasAttribute("disabled"));

        save.Click();
        Assert.Null(pushed);

        // Picking a date back in releases it again.
        var picked = PickDateTime(cut, "data-scheduler-dialog-start", 9, 0);
        cut.Find("[data-scheduler-dialog-save]").Click();

        Assert.Equal(picked, pushed!.Single().Start);
    }

    // -- D: composite search inputs / Scheduler date editors use Lumeo controls -----------------

    [Fact]
    public void Editing_an_appointments_start_through_the_picker_updates_the_bound_value_and_the_visible_title()
    {
        // The point of swapping the native <input type="datetime-local"> for a Lumeo
        // DateTimePicker: the editor is now built from the library's own control, and driving it
        // through its real UI (open -> pick day -> pick hour -> pick minute -> Save) must still
        // reach the same place a native input's onchange used to — EventsChanged carrying the
        // updated Start, with the event's title untouched.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();

        var newStart = new DateTime(2026, 3, 12, 14, 30, 0); // same visible month, a new day/time
        PickDateTimeAt(cut, "data-scheduler-dialog-start", newStart);
        cut.Find("[data-scheduler-dialog-save]").Click();

        var saved = pushed!.Single();
        Assert.Equal(newStart, saved.Start);
        Assert.Equal("Standup", saved.Title);
        // The re-rendered chip still carries the (unchanged) title — the edit reached the grid,
        // not just the pushed collection.
        Assert.Contains("Standup", cut.Find("[data-event-instance]").TextContent);
    }

    [Fact]
    public void Start_and_end_editors_render_the_Lumeo_datetime_picker_data_slot_sized_like_the_standalone_component()
    {
        // Requirement 4 of the brief: assert the Lumeo data-slot is present and the size classes
        // match the standalone component at the same rung (Scheduler passes no explicit Size, so
        // both render at the default Md).
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true));

        cut.Find("[data-event-instance]").Click();

        var startSlot = cut.Find("[data-scheduler-dialog-start]").Closest("[data-slot='date-time-picker']");
        var endSlot = cut.Find("[data-scheduler-dialog-end]").Closest("[data-slot='date-time-picker']");
        Assert.NotNull(startSlot);
        Assert.NotNull(endSlot);

        var standalone = _ctx.Render<L.DateTimePicker>(p => p.Add(c => c.Value, start));
        var standaloneTriggerClass = standalone.Find("button").GetAttribute("class");

        Assert.Equal(standaloneTriggerClass, cut.Find("[data-scheduler-dialog-start]").GetAttribute("class"));
        Assert.Equal(standaloneTriggerClass, cut.Find("[data-scheduler-dialog-end]").GetAttribute("class"));
    }

    // Fix round 1 (review): the test above only covered the timed (DateTimePicker) branch —
    // the all-day branch (DatePicker) needs its own data-slot + size-match coverage.
    [Fact]
    public void All_day_start_and_end_editors_render_the_Lumeo_date_picker_data_slot_sized_like_the_standalone_component()
    {
        var start = new DateTime(2026, 3, 9, 0, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Conference", start, start.AddDays(1), AllDay: true);
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true));

        cut.Find("[data-event-instance]").Click();

        var startSlot = cut.Find("[data-scheduler-dialog-start]").Closest("[data-slot='date-picker']");
        var endSlot = cut.Find("[data-scheduler-dialog-end]").Closest("[data-slot='date-picker']");
        Assert.NotNull(startSlot);
        Assert.NotNull(endSlot);

        // Unlike DateTimePicker (a single <button> trigger), DatePicker's default Calendar
        // variant is a typeable input: AdditionalAttributes — where data-scheduler-dialog-start
        // lands — splats onto the wrapper <div> around the <input>, not onto a <button>. Compare
        // that same wrapper on both sides.
        var standalone = _ctx.Render<L.DatePicker>(p => p.Add(c => c.Value, DateOnly.FromDateTime(start)));
        var standaloneWrapperClass = standalone.Find("input").ParentElement!.GetAttribute("class");

        Assert.Equal(standaloneWrapperClass, cut.Find("[data-scheduler-dialog-start]").GetAttribute("class"));
        Assert.Equal(standaloneWrapperClass, cut.Find("[data-scheduler-dialog-end]").GetAttribute("class"));
    }

    [Fact]
    public void Selectable_false_keeps_the_create_dialog_shut()
    {
        // The views gate the create gesture on OnDateSelect.HasDelegate alone, so arming it for
        // the dialog armed it past Selectable as well.
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.Selectable, false));

        cut.FindAll("[data-cell-date]")[0].DoubleClick();

        Assert.Empty(cut.FindAll("[data-scheduler-dialog-title]"));
    }

    [Fact]
    public void A_pane_keeps_its_own_state_when_the_calendars_are_reordered()
    {
        // Unkeyed, the panes are matched by position: reordering a still-visible set hands each
        // stateful view the next calendar's events while it keeps its own state, so an open
        // overflow popover silently starts listing a different calendar's events.
        var team = new L.SchedulerCalendar("team", "Team");
        var personal = new L.SchedulerCalendar("personal", "Personal");

        var events = Enumerable.Range(0, 16)
            .Select(i => new L.SchedulerEvent($"e{i}", $"E{i}", Anchor.AddHours(9), Anchor.AddHours(10))
            {
                CalendarId = i % 2 == 0 ? "team" : "personal",
            })
            .ToArray();

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, events)
            .Add(c => c.Calendars, new[] { team, personal })
            .Add(c => c.PaneMode, L.SchedulerPaneMode.SideBySide));

        // Open the overflow popover in the TEAM pane, which is first.
        cut.FindAll("[data-scheduler-pane]")[0]
           .QuerySelector("[data-testid='month-more-events']")!.Click();
        var opened = cut.Find("[data-testid='month-more-popover']").Id;

        // The parent hands the same two calendars back the other way round.
        cut.Render(p => p.Add(c => c.Calendars, new[] { personal, team }));

        // The popover has to still be the team pane's, which is now second.
        var teamPane = cut.Find("[data-scheduler-pane='team']");
        Assert.Equal("team", cut.FindAll("[data-scheduler-pane]")[1].GetAttribute("data-scheduler-pane"));
        Assert.Equal(opened, teamPane.QuerySelector("[data-testid='month-more-popover']")?.Id);
    }

    // -- review round 5 --------------------------------------------------------

    [Fact]
    public void A_title_only_save_keeps_what_the_parent_changed_underneath_it()
    {
        // The parent's refresh has already been adopted into the working copy, so rebuilding the
        // event from the snapshot the dialog opened with silently reverted every property the
        // form does not even show (Codex review, PR #426).
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var opened = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1)) { Color = "red" };
        var refreshed = opened with { Color = "blue" };

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { opened })
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");

        // A poll lands while the form stands open.
        cut.Render(p => p.Add(c => c.Events, new[] { refreshed }));

        cut.Find("[data-scheduler-dialog-save]").Click();

        var saved = pushed!.Single();
        Assert.Equal("Renamed", saved.Title);
        Assert.Equal("blue", saved.Color);
    }

    [Fact]
    public void The_dialog_saves_in_the_zone_it_was_opened_in()
    {
        // The form holds wall-clock numbers read in one zone. Converting them back through
        // whatever TimeZone says at save time reinterprets digits the user never retyped.
        var utcStart = new DateTime(2026, 3, 9, 9, 0, 0, DateTimeKind.Utc);
        var ev = new L.SchedulerEvent("e1", "Standup", utcStart, utcStart.AddHours(1));

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Week)
            .Add(c => c.InitialDate, utcStart.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.TimeZone, "Europe/Berlin")
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");

        // The parameter moves underneath the open form.
        cut.Render(p => p.Add(c => c.TimeZone, "Asia/Tokyo"));

        cut.Find("[data-scheduler-dialog-save]").Click();

        Assert.Equal(utcStart, pushed!.Single().Start);
    }

    [Fact]
    public void Toggling_all_day_releases_a_save_a_cleared_field_had_blocked()
    {
        // Both controls are re-rendered from the retained bounds, so what was cleared is showing
        // a real date again — leaving its flag false kept Save disabled over a valid form.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true));

        cut.Find("[data-event-instance]").Click();
        ClickClear(cut, "data-scheduler-dialog-start");
        Assert.True(cut.Find("[data-scheduler-dialog-save]").HasAttribute("disabled"));

        cut.Find("[data-scheduler-dialog-allday]").Click();

        Assert.False(cut.Find("[data-scheduler-dialog-save]").HasAttribute("disabled"));
    }

    [Fact]
    public void A_calendar_removed_underneath_the_dialog_keeps_an_option_of_its_own()
    {
        // With no option carrying the id the browser falls back to "no calendar" while the field
        // still holds it, so saving untouched committed something other than what was shown.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1)) { CalendarId = "team" };
        var calendars = new[]
        {
            new L.SchedulerCalendar("team", "Team"),
            new L.SchedulerCalendar("personal", "Personal"),
        };

        IEnumerable<L.SchedulerEvent>? pushed = null;
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.Calendars, calendars)
            .Add(c => c.BuiltInEventDialog, true)
            .Add(c => c.EventsChanged, (IEnumerable<L.SchedulerEvent> e) => pushed = e));

        cut.Find("[data-event-instance]").Click();

        // The parent drops the calendar this event belongs to.
        cut.Render(p => p.Add(c => c.Calendars, new[] { calendars[1] }));

        // "team" is now an orphan (the parent dropped it above): the Select still shows it via
        // its own SelectItem/raw-value fallback rather than silently snapping to "no calendar".
        Assert.Equal("team", cut.Find("[data-scheduler-dialog-calendar]").TextContent.Trim());

        cut.Find("[data-scheduler-dialog-save]").Click();
        Assert.Equal("team", pushed!.Single().CalendarId);
    }

    [Fact]
    public void A_repeated_calendar_id_draws_one_pane_rather_than_crashing()
    {
        // The panes are keyed by id, so a merged list carrying the same id twice threw a
        // duplicate-key exception and took the component down. A caller's imperfect list should
        // degrade, not crash.
        var calendars = new[]
        {
            new L.SchedulerCalendar("team", "Team"),
            new L.SchedulerCalendar("team", "Team (again)"),
            new L.SchedulerCalendar("personal", "Personal"),
        };

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, Anchor)
            .Add(c => c.Events, Array.Empty<L.SchedulerEvent>())
            .Add(c => c.Calendars, calendars)
            .Add(c => c.PaneMode, L.SchedulerPaneMode.SideBySide));

        var panes = cut.FindAll("[data-scheduler-pane]");
        Assert.Equal(2, panes.Count);
        Assert.Equal(new[] { "team", "personal" },
                     panes.Select(p => p.GetAttribute("data-scheduler-pane")).ToArray());
    }

    // -- review round 6 --------------------------------------------------------

    [Fact]
    public void Withdrawing_the_opt_in_closes_the_form_rather_than_parking_it()
    {
        // Only the dialog's MARKUP is conditional, so turning the feature off left the state
        // behind: turning it back on remounted the Dialog with Open=true and the stale form
        // reappeared, ready to commit values from a session the user had left.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true));

        cut.Find("[data-event-instance]").Click();
        cut.Find("input[data-scheduler-dialog-title]").Input("Renamed");

        cut.Render(p => p.Add(c => c.BuiltInEventDialog, false));
        Assert.Empty(cut.FindAll("[data-scheduler-dialog-title]"));

        cut.Render(p => p.Add(c => c.BuiltInEventDialog, true));
        // A freshly mounted Dialog with Open=false renders no content at all, so the stale
        // form is gone rather than merely marked shut.
        Assert.Empty(cut.FindAll("[data-scheduler-dialog-title]"));
    }

    [Fact]
    public void Withdrawing_Selectable_closes_a_create_form_but_leaves_an_edit_alone()
    {
        // Selectable is what opens the CREATE form, so withdrawing it takes that form with it.
        // An edit was opened by clicking an event, which Selectable has nothing to do with.
        var start = new DateTime(2026, 3, 9, 9, 0, 0);
        var ev = new L.SchedulerEvent("e1", "Standup", start, start.AddHours(1));

        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, start.Date)
            .Add(c => c.Events, new[] { ev })
            .Add(c => c.BuiltInEventDialog, true));

        cut.FindAll("[data-cell-date]")[0].DoubleClick();
        Assert.Equal("true", cut.Find("[role='dialog']").GetAttribute("aria-modal"));

        cut.Render(p => p.Add(c => c.Selectable, false));
        Assert.Equal("false", cut.Find("[role='dialog']").GetAttribute("aria-modal"));

        // An edit survives it.
        cut.Find("[data-event-instance]").Click();
        Assert.Equal("true", cut.Find("[role='dialog']").GetAttribute("aria-modal"));
        cut.Render(p => p.Add(c => c.Selectable, false));
        Assert.Equal("true", cut.Find("[role='dialog']").GetAttribute("aria-modal"));
    }
}
