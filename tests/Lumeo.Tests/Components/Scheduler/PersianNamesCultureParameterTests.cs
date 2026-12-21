using System.Globalization;
using Bunit;
using Lumeo.SchedulerKernel;
using Lumeo.GanttV3;
using Lumeo.Services;
using Lumeo.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using L = Lumeo;

namespace Lumeo.Tests.Components.Scheduler;

/// <summary>
/// #712: <c>Culture="fa-IR"</c> + <c>CalendarSystem.Jalali</c> must show Persian month names, weekday names and
/// AM/PM (ق.ظ / ب.ظ) across the date components, independent of the ambient culture and of whether the
/// runtime carries culture data (WebAssembly InvariantGlobalization). The Scheduler had no Culture parameter
/// at all, so the attribute was silently ignored and the ambient UI culture (en) drove the labels.
/// </summary>
public class PersianNamesCultureParameterTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly CultureInfo _ui = CultureInfo.CurrentUICulture;
    private readonly CultureInfo _cur = CultureInfo.CurrentCulture;

    public PersianNamesCultureParameterTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddSingleton<IComponentInteropService>(new TrackingInteropService());
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        CultureInfo.CurrentUICulture = _ui;
        CultureInfo.CurrentCulture = _cur;
        await _ctx.DisposeAsync();
    }

    /// <summary>A "fa-IR" shell with no culture data: every name is the invariant English one (as in WASM invariant mode).</summary>
    private static CultureInfo FaNoData()
    {
        var c = new CultureInfo("fa-IR");
        var inv = CultureInfo.InvariantCulture.DateTimeFormat;
        var d = c.DateTimeFormat;
        d.DayNames = (string[])inv.DayNames.Clone();
        d.AbbreviatedDayNames = (string[])inv.AbbreviatedDayNames.Clone();
        d.MonthNames = (string[])inv.MonthNames.Clone();
        d.AbbreviatedMonthNames = (string[])inv.AbbreviatedMonthNames.Clone();
        d.AMDesignator = inv.AMDesignator;
        d.PMDesignator = inv.PMDesignator;
        return c;
    }

    private static readonly L.CalendarSystem J = L.CalendarSystem.Jalali;

    [Fact]
    public void Localized_Fills_Persian_Designators_Days_And_Gregorian_Months_When_Data_Is_Missing()
    {
        var c = L.CalendarSystemMath.Localized(FaNoData());
        var t = new DateTime(2024, 3, 25, 14, 5, 0);
        Assert.Contains("ب.ظ", t.ToString("h:mm tt", c));
        Assert.Contains("ق.ظ", new DateTime(2024, 3, 25, 9, 5, 0).ToString("h:mm tt", c));
        Assert.Equal("دوشنبه", t.ToString("dddd", c));
        // fa-IR formats through its default calendar; whichever it is, the names must be Persian.
        Assert.Equal(c.DateTimeFormat.Calendar is PersianCalendar ? "فروردین" : "مارس", t.ToString("MMMM", c));
    }

    [Fact]
    public void Localized_Leaves_NonPersian_And_Real_Data_Untouched()
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert.Same(en, L.CalendarSystemMath.Localized(en));
        var own = new CultureInfo("fa-IR");
        own.DateTimeFormat.AMDesignator = "x"; own.DateTimeFormat.PMDesignator = "y";
        own.DateTimeFormat.DayNames = ["1", "2", "3", "4", "5", "6", "7"];
        own.DateTimeFormat.MonthNames = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l", ""];
        Assert.Same(own, L.CalendarSystemMath.Localized(own));
    }

    [Fact]
    public void Scheduler_Month_Jalali_FaIR_Shows_Persian_Title_And_Weekday_Headers_Despite_En_Ambient()
    {
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, new DateTime(2024, 3, 25))
            .Add(c => c.CalendarSystem, J)
            .Add(c => c.Culture, FaNoData()));

        Assert.Equal("فروردین ۱۴۰۳", cut.Find(".text-center").TextContent.Trim());
        Assert.Contains("شنبه", cut.Markup);
        Assert.Contains("جمعه", cut.Markup);
        Assert.DoesNotContain("Farvardin", cut.Markup);
        Assert.DoesNotContain(">Sat<", cut.Markup);
    }

    [Fact]
    public void Scheduler_Jalali_With_NonPersian_Culture_Keeps_Transliterated_Fallback()
    {
        var cut = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, new DateTime(2024, 3, 25))
            .Add(c => c.CalendarSystem, J)
            .Add(c => c.Culture, CultureInfo.GetCultureInfo("en-US")));

        Assert.Equal("Farvardin 1403", cut.Find(".text-center").TextContent.Trim());
    }

    [Fact]
    public void Scheduler_Gregorian_Default_Is_Unchanged_And_Culture_Param_Switches_Names()
    {
        var plain = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, new DateTime(2024, 3, 25)));
        Assert.Equal("March 2024", plain.Find(".text-center").TextContent.Trim());

        var fa = _ctx.Render<L.Scheduler>(p => p
            .Add(c => c.InitialView, L.SchedulerView.Month)
            .Add(c => c.InitialDate, new DateTime(2024, 3, 25))
            .Add(c => c.Culture, FaNoData()));
        Assert.DoesNotContain("March", fa.Find(".text-center").TextContent);
    }

    [Fact]
    public void Scheduler_Week_Day_And_List_Jalali_Use_Persian_Names()
    {
        var ev = new[] { new L.SchedulerEvent("e1", "جلسه", new DateTime(2024, 3, 25, 14, 30, 0), new DateTime(2024, 3, 25, 15, 30, 0)) };
        foreach (var view in new[] { L.SchedulerView.Week, L.SchedulerView.Day, L.SchedulerView.List })
        {
            var cut = _ctx.Render<L.Scheduler>(p => p
                .Add(c => c.InitialView, view)
                .Add(c => c.InitialDate, new DateTime(2024, 3, 25))
                .Add(c => c.Events, ev)
                .Add(c => c.CalendarSystem, J)
                .Add(c => c.Culture, FaNoData()));
            Assert.Contains("فروردین", cut.Markup);
            Assert.DoesNotContain("Farvardin", cut.Markup);
            Assert.DoesNotContain("Monday", cut.Markup);
        }
    }

    [Fact]
    public void Scheduler_Time_Labels_Use_Persian_AmPm()
    {
        var c = SchedulerCalendarMath.TimeCulture(J, FaNoData());
        var text = SchedulerCalendarMath.Time(J, new DateTime(2024, 3, 25, 14, 30, 0), c, "h:mm tt");
        Assert.Contains("ب.ظ", text);
        Assert.DoesNotContain("PM", text);
    }

    [Fact]
    public void TimePicker_FaIR_Shows_Persian_AmPm_Buttons()
    {
        var cut = _ctx.Render<L.TimePicker>(p => p
            .Add(c => c.Use24Hour, false)
            .Add(c => c.Culture, FaNoData()));
        cut.Find("button[type='button']").Click();
        Assert.Contains("ق.ظ", cut.Markup);
        Assert.Contains("ب.ظ", cut.Markup);
    }

    [Fact]
    public void Calendar_And_DatePicker_Jalali_FaIR_Show_Persian_Names()
    {
        var cal = _ctx.Render<L.Calendar>(p => p
            .Add(c => c.CalendarSystem, J)
            .Add(c => c.Culture, FaNoData())
            .Add(c => c.Value, new DateOnly(2024, 10, 3)));
        Assert.Contains("مهر", cal.Markup);
        Assert.Contains("شنبه", cal.Markup);
        Assert.DoesNotContain("Mehr", cal.Markup);

        var dp = _ctx.Render<L.DatePicker>(p => p
            .Add(c => c.CalendarSystem, J)
            .Add(c => c.Culture, FaNoData())
            .Add(c => c.Format, "dddd d MMMM yyyy")
            .Add(c => c.Value, new DateOnly(2024, 10, 3)));
        Assert.Contains("مهر", dp.Find("input").GetAttribute("value"));
        Assert.Contains("پنجشنبه", dp.Find("input").GetAttribute("value"));
    }

    [Fact]
    public void Gantt_FaIR_Headers_Are_Persian_Without_Culture_Data()
    {
        var tasks = new[] { new L.GanttTask("t1", "طرح", new DateTime(2024, 4, 5), new DateTime(2024, 5, 30)) };
        var cut = _ctx.Render<L.GanttChart>(p => p
            .Add(c => c.Tasks, tasks)
            .Add(c => c.ViewMode, GanttViewMode.Month)
            .Add(c => c.CalendarSystem, J)
            .Add(c => c.Culture, FaNoData()));
        Assert.Contains("فروردین", cut.Markup);
        Assert.DoesNotContain(">Apr<", cut.Markup);

        var greg = _ctx.Render<L.GanttChart>(p => p
            .Add(c => c.Tasks, tasks)
            .Add(c => c.ViewMode, GanttViewMode.Month)
            .Add(c => c.Culture, FaNoData()));
        Assert.DoesNotContain(">Apr<", greg.Markup);
        Assert.DoesNotContain("April", greg.Markup);
    }
}
