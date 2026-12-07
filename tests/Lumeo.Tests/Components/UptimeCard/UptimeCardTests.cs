using System.Globalization;
using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Xunit;
using Lumeo;
using Lumeo.Services;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.UptimeCardTests;

public class UptimeCardTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private BunitJSModuleInterop _module = null!;

    private CultureInfo _culture = CultureInfo.GetCultureInfo("en-US");

    private static readonly DateOnly End = new(2025, 3, 21); // 1 Farvardin 1404

    public UptimeCardTests()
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

    private static Lumeo.UptimeCard.UptimeIncident Inc(
        DateOnly date, Lumeo.UptimeCard.UptimeStatus status, int minutes = 10, string title = "Incident",
        IReadOnlyList<Lumeo.UptimeCard.UptimeUpdate>? updates = null) => new(date, title, status, minutes, updates);

    private IRenderedComponent<Lumeo.UptimeCard> Render(
        IReadOnlyList<Lumeo.UptimeCard.UptimeService> services,
        int days = 10,
        Action<ComponentParameterCollectionBuilder<Lumeo.UptimeCard>>? more = null) =>
        _ctx.Render<Lumeo.UptimeCard>(p =>
        {
            p.Add(c => c.Services, services)
             .Add(c => c.Days, days)
             .Add(c => c.EndDate, End)
             .Add(c => c.Culture, _culture);
            more?.Invoke(p);
        });

    private static IReadOnlyList<Lumeo.UptimeCard.UptimeService> One(params Lumeo.UptimeCard.UptimeIncident[] incidents) =>
        new[] { new Lumeo.UptimeCard.UptimeService("API", incidents) };

    [Fact]
    public void Renders_Title_Service_And_One_Button_Per_Day()
    {
        var cut = Render(One(), days: 30);

        Assert.Equal("System status", cut.Find("[data-slot='uptime-title']").TextContent);
        Assert.Equal("API", cut.Find("[data-slot='uptime-service-name']").TextContent);
        Assert.Equal(30, cut.FindAll("[data-slot='uptime-day']").Count);
        Assert.Equal(30, cut.FindAll("[data-slot='uptime-cell']").Count);
    }

    [Fact]
    public void Default_Days_Is_90()
    {
        var cut = _ctx.Render<Lumeo.UptimeCard>(p => p.Add(c => c.Services, One()));
        Assert.Equal(90, cut.FindAll("[data-slot='uptime-day']").Count);
    }

    [Fact]
    public void No_Services_Renders_Empty_Card()
    {
        var cut = _ctx.Render<Lumeo.UptimeCard>();
        Assert.Empty(cut.FindAll("[data-slot='uptime-service']"));
    }

    [Fact]
    public void Class_And_AdditionalAttributes_Land_On_Root()
    {
        var cut = Render(One(), more: p => p.Add(c => c.Class, "w-full").AddUnmatched("data-x", "1"));
        var root = cut.Find("[data-slot='uptime-card']");
        Assert.Contains("w-full", root.ClassName);
        Assert.Equal("1", root.GetAttribute("data-x"));
    }

    [Fact]
    public void Day_Status_Follows_The_Worst_Incident()
    {
        var d = End.AddDays(-2);
        var cut = Render(One(
            Inc(d, Lumeo.UptimeCard.UptimeStatus.Degraded),
            Inc(d, Lumeo.UptimeCard.UptimeStatus.MajorOutage),
            Inc(End.AddDays(-4), Lumeo.UptimeCard.UptimeStatus.Maintenance),
            Inc(End.AddDays(-5), Lumeo.UptimeCard.UptimeStatus.PartialOutage)));

        var statuses = cut.FindAll("[data-slot='uptime-day']").Select(b => b.GetAttribute("data-status")).ToList();
        Assert.Equal(10, statuses.Count);
        Assert.Equal("major", statuses[7]);        // End-2
        Assert.Equal("maintenance", statuses[5]);  // End-4
        Assert.Equal("partial", statuses[4]);      // End-5
        Assert.Equal("up", statuses[9]);
    }

    [Fact]
    public void Incidents_Outside_The_Window_Are_Ignored()
    {
        var cut = Render(One(Inc(End.AddDays(-30), Lumeo.UptimeCard.UptimeStatus.MajorOutage, 1440)));
        Assert.DoesNotContain(cut.FindAll("[data-slot='uptime-day']"), b => b.GetAttribute("data-status") != "up");
        Assert.Contains("100%", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    // ---- uptime % ----

    [Fact]
    public void Uptime_Is_100_Without_Incidents()
    {
        var cut = Render(One());
        Assert.Equal("100% uptime", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    [Fact]
    public void Uptime_Counts_Outage_Minutes_Across_The_Window()
    {
        // 10 days = 14400 minutes; one full day of major outage = 1440 minutes = 10%.
        var cut = Render(One(Inc(End.AddDays(-1), Lumeo.UptimeCard.UptimeStatus.MajorOutage, 1440)));
        Assert.Equal("90.00% uptime", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    [Fact]
    public void Uptime_Is_Truncated_Not_Rounded_Up()
    {
        // 1 minute of 14400 = 99.99305...% -> 99.99, not 100.00.
        var cut = Render(One(Inc(End, Lumeo.UptimeCard.UptimeStatus.PartialOutage, 1)));
        Assert.Equal("99.99% uptime", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    [Fact]
    public void Degraded_And_Maintenance_Do_Not_Count_As_Downtime()
    {
        var cut = Render(One(
            Inc(End, Lumeo.UptimeCard.UptimeStatus.Degraded, 600),
            Inc(End.AddDays(-1), Lumeo.UptimeCard.UptimeStatus.Maintenance, 600)));
        Assert.Equal("100% uptime", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    [Fact]
    public void Daily_Downtime_Is_Capped_At_24_Hours()
    {
        var cut = Render(One(
            Inc(End, Lumeo.UptimeCard.UptimeStatus.MajorOutage, 1440),
            Inc(End, Lumeo.UptimeCard.UptimeStatus.PartialOutage, 1440)));
        Assert.Equal("90.00% uptime", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    // ---- missing days ----

    [Fact]
    public void Days_Before_Since_Are_NoData_And_Excluded_From_Uptime()
    {
        var service = new Lumeo.UptimeCard.UptimeService("New", new[] { Inc(End, Lumeo.UptimeCard.UptimeStatus.MajorOutage, 1440) },
            Since: End.AddDays(-1)); // only the last two days have data
        var cut = Render(new[] { service });

        var statuses = cut.FindAll("[data-slot='uptime-day']").Select(b => b.GetAttribute("data-status")).ToList();
        Assert.Equal(8, statuses.Count(s => s == "none"));
        Assert.Equal("up", statuses[8]);
        Assert.Equal("major", statuses[9]);
        // 1 of 2 data days fully down -> 50%, not 90%.
        Assert.Equal("50.00% uptime", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    [Fact]
    public void NoDataDates_Mark_Gaps()
    {
        var service = new Lumeo.UptimeCard.UptimeService("Gappy", NoDataDates: new[] { End.AddDays(-3) });
        var cut = Render(new[] { service });
        var statuses = cut.FindAll("[data-slot='uptime-day']").Select(b => b.GetAttribute("data-status")).ToList();
        Assert.Equal("none", statuses[6]);
        Assert.Equal(1, statuses.Count(s => s == "none"));
    }

    [Fact]
    public void Service_Without_Any_Data_Shows_A_Dash()
    {
        var service = new Lumeo.UptimeCard.UptimeService("Future", Since: End.AddDays(5));
        var cut = Render(new[] { service });
        Assert.Equal("—", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    // ---- axis / labels / calendar ----

    [Fact]
    public void Axis_Shows_First_Day_And_Date_When_End_Is_Not_Today()
    {
        var cut = Render(One());
        var axis = cut.Find("[data-slot='uptime-service'] > div:nth-of-type(3)").TextContent;
        Assert.Contains("12 Mar 2025", axis);
        Assert.Contains("21 Mar 2025", axis);
    }

    [Fact]
    public void Axis_Says_Today_When_End_Is_Today()
    {
        var cut = _ctx.Render<Lumeo.UptimeCard>(p => p
            .Add(c => c.Services, One())
            .Add(c => c.Days, 5)
            .Add(c => c.Culture, CultureInfo.GetCultureInfo("en-US")));
        Assert.Contains("Today", cut.Find("[data-slot='uptime-service'] > div:nth-of-type(3)").TextContent);
    }

    [Fact]
    public void Gregorian_Day_Label_Is_A_Long_Date_With_Status()
    {
        var cut = Render(One(Inc(End, Lumeo.UptimeCard.UptimeStatus.MajorOutage, 42, "DB down")));
        var label = cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("aria-label")!;
        Assert.Contains("March 21, 2025", label);
        Assert.Contains("Major outage", label);
        Assert.Contains("42 min of impact", label);
        Assert.Contains("DB down", label);
    }

    [Fact]
    public void Jalali_En_Uses_Latin_Month_Names_And_Jalali_Year()
    {
        var cut = Render(One(), more: p => p.Add(c => c.CalendarSystem, CalendarSystem.Jalali));
        var axis = cut.Find("[data-slot='uptime-service'] > div:nth-of-type(3)").TextContent;
        Assert.Contains("1 Far 1404", axis);   // 2025-03-21
        Assert.Contains("1403", axis);               // first day, 12 Mar 2025 = 22 Esfand 1403
        Assert.Contains("Esf", axis);
        Assert.DoesNotContain("2025", axis);
    }

    [Fact]
    public void Jalali_Fa_Uses_Persian_Names_And_Digits()
    {
        _culture = new CultureInfo("fa-IR");
        var cut = Render(One(Inc(End, Lumeo.UptimeCard.UptimeStatus.PartialOutage, 90)), more: p => p
            .Add(c => c.CalendarSystem, CalendarSystem.Jalali));

        var axis = cut.Find("[data-slot='uptime-service'] > div:nth-of-type(3)").TextContent;
        Assert.Contains("۱ فروردین ۱۴۰۴", axis);
        Assert.Contains("اسفند", axis);

        var label = cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("aria-label")!;
        Assert.Contains("۱۴۰۴", label);
        Assert.Contains("۹۰", label); // minutes in Persian digits
        Assert.Matches("^[^0-9]*$", label.Replace("Partial outage", "").Replace("Incident", "")); // no ASCII digits left

        var tip = cut.FindAll("[data-slot='uptime-cell']")[9].GetAttribute("data-tip")!;
        Assert.Contains("فروردین", tip);

        // percent uses Persian digits and the Persian decimal separator
        var pct = cut.Find("[data-slot='uptime-percent']").TextContent;
        Assert.Contains("٫", pct);
        Assert.DoesNotMatch("[0-9]", pct);
    }

    [Fact]
    public void Persian_Culture_Is_Rendered_Right_To_Left()
    {
        _culture = new CultureInfo("fa-IR");
        var cut = Render(One(), more: null);
        Assert.Equal("rtl", cut.Find("[data-slot='uptime-card']").GetAttribute("dir"));
    }

    [Fact]
    public void Gregorian_Fa_Keeps_Ascii_Digits_In_Percent()
    {
        _culture = new CultureInfo("fa-IR");
        var cut = Render(One(Inc(End, Lumeo.UptimeCard.UptimeStatus.MajorOutage, 1440)), more: null);
        Assert.Contains("90", cut.Find("[data-slot='uptime-percent']").TextContent);
    }

    [Fact]
    public void Tooltip_Text_Has_Date_Status_And_Incident_Titles()
    {
        var cut = Render(One(Inc(End.AddDays(-1), Lumeo.UptimeCard.UptimeStatus.Degraded, 30, "Slow reads")));
        var tip = cut.FindAll("[data-slot='uptime-cell']")[8].GetAttribute("data-tip")!;
        var lines = tip.Split('\n');
        Assert.Equal("20 Mar 2025", lines[0]);
        Assert.Equal("Degraded performance", lines[1]);
        Assert.Contains("Slow reads", tip);
    }

    [Fact]
    public void Labels_Can_Be_Overridden()
    {
        var cut = Render(One(), more: p => p
            .Add(c => c.Labels, new Lumeo.UptimeCard.UptimeLabels { Uptime = "verfügbar" })
            .Add(c => c.Title, "Status"));
        Assert.Equal("100% verfügbar", cut.Find("[data-slot='uptime-percent']").TextContent);
        Assert.Equal("Status", cut.Find("[data-slot='uptime-title']").TextContent);
    }

    // ---- accessibility / keyboard ----

    [Fact]
    public void Each_Row_Is_A_List_Of_Labelled_Days_With_One_Tab_Stop()
    {
        var cut = Render(One());
        var strip = cut.Find("[data-slot='uptime-strip']");
        Assert.Equal("list", strip.GetAttribute("role"));
        Assert.Equal("API, last 10 days", strip.GetAttribute("aria-label"));
        Assert.All(cut.FindAll("[data-slot='uptime-cell']"), c => Assert.Equal("listitem", c.GetAttribute("role")));
        Assert.All(cut.FindAll("[data-slot='uptime-day']"), b => Assert.False(string.IsNullOrWhiteSpace(b.GetAttribute("aria-label"))));

        var stops = cut.FindAll("[data-slot='uptime-day']").Where(b => b.GetAttribute("tabindex") == "0").ToList();
        Assert.Single(stops);
        Assert.Equal(cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("id"), stops[0].GetAttribute("id"));
    }

    [Fact]
    public async Task Arrow_Keys_Move_The_Roving_Tab_Stop_And_Focus()
    {
        var cut = Render(One());
        var strip = cut.Find("[data-slot='uptime-strip']");

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowLeft" });
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[8].GetAttribute("tabindex"));
        Assert.Equal("-1", cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("tabindex"));
        var focusedId = cut.FindAll("[data-slot='uptime-day']")[8].GetAttribute("id");
        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == focusedId);

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "Home" });
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[0].GetAttribute("tabindex"));

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowLeft" }); // clamped at the first day
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[0].GetAttribute("tabindex"));

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" });
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[1].GetAttribute("tabindex"));

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "End" });
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("tabindex"));

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowRight" }); // clamped at the last day
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Arrow_Keys_Are_Mirrored_In_Right_To_Left()
    {
        _culture = new CultureInfo("fa-IR");
        var cut = Render(One(), more: null);
        var strip = cut.Find("[data-slot='uptime-strip']");

        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "Home" });
        await strip.KeyDownAsync(new KeyboardEventArgs { Key = "ArrowLeft" }); // visually towards newer days
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[1].GetAttribute("tabindex"));
    }

    [Fact]
    public async Task Other_Keys_Do_Not_Move_Focus()
    {
        var cut = Render(One());
        await cut.Find("[data-slot='uptime-strip']").KeyDownAsync(new KeyboardEventArgs { Key = "a" });
        Assert.Equal("0", cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("tabindex"));
    }

    [Fact]
    public void Arrow_Keys_Are_Registered_For_PreventDefault_On_Each_Strip()
    {
        var cut = _ctx.Render<Lumeo.UptimeCard>(p => p
            .Add(c => c.Services, new[] { new Lumeo.UptimeCard.UptimeService("A"), new Lumeo.UptimeCard.UptimeService("B") })
            .Add(c => c.Days, 5));

        var ids = cut.FindAll("[data-slot='uptime-strip']").Select(s => s.GetAttribute("id")).ToList();
        var invocations = _module.Invocations["registerPreventDefaultKeys"];
        Assert.Equal(2, invocations.Count);
        Assert.Equal(ids, invocations.Select(i => (string?)i.Arguments[0]).ToList());
        var keys = PreventDefaultRuleCapture.Parse(invocations[0].Arguments[1]).Select(r => r.Key).ToList();
        Assert.Contains("ArrowLeft", keys);
        Assert.Contains("Home", keys);
        Assert.DoesNotContain("Enter", keys);
        Assert.DoesNotContain("Escape", keys);
    }

    [Fact]
    public async Task Dispose_Unregisters_PreventDefault()
    {
        var cut = Render(One());
        var id = cut.Find("[data-slot='uptime-strip']").GetAttribute("id");
        await cut.Instance.DisposeAsync();
        Assert.Contains(_module.Invocations["unregisterPreventDefaultKeys"], i => (string?)i.Arguments[0] == id);
    }

    // ---- incident log ----

    private static Lumeo.UptimeCard.UptimeIncident Detailed(DateOnly d) => Inc(d, Lumeo.UptimeCard.UptimeStatus.MajorOutage, 42, "Database failover", new[]
    {
        new Lumeo.UptimeCard.UptimeUpdate(new TimeOnly(9, 12), "Investigating", "All requests failing."),
        new Lumeo.UptimeCard.UptimeUpdate(new TimeOnly(9, 54), "Resolved"),
    });

    [Fact]
    public void Click_Opens_The_Incident_Log_With_Timeline()
    {
        var cut = Render(One(Detailed(End)));
        Assert.Empty(cut.FindAll("[data-slot='uptime-log']"));

        var day = cut.FindAll("[data-slot='uptime-day']")[9];
        Assert.Equal("false", day.GetAttribute("aria-expanded"));
        day.Click();

        var log = cut.Find("[data-slot='uptime-log']");
        Assert.Equal("region", log.GetAttribute("role"));
        Assert.Contains("Database failover", log.TextContent);
        Assert.Contains("Major outage", log.TextContent);
        Assert.Contains("42 min of impact", log.TextContent);
        var updates = cut.FindAll("[data-slot='uptime-update']");
        Assert.Equal(2, updates.Count);
        Assert.Contains("09:12", updates[0].TextContent);
        Assert.Contains("Investigating", updates[0].TextContent);
        Assert.Contains("All requests failing.", updates[0].TextContent);
        Assert.Contains("09:54", updates[1].TextContent);

        var open = cut.FindAll("[data-slot='uptime-day']")[9];
        Assert.Equal("true", open.GetAttribute("aria-expanded"));
        Assert.Equal(log.GetAttribute("id"), open.GetAttribute("aria-controls"));
    }

    [Fact]
    public void Clicking_Again_Closes_The_Log()
    {
        var cut = Render(One(Detailed(End)));
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        Assert.Empty(cut.FindAll("[data-slot='uptime-log']"));
    }

    [Fact]
    public void Clicking_Another_Day_Moves_The_Log()
    {
        var cut = Render(One(Detailed(End), Inc(End.AddDays(-2), Lumeo.UptimeCard.UptimeStatus.Degraded, 5, "Slow")));
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        cut.FindAll("[data-slot='uptime-day']")[7].Click();
        var log = cut.Find("[data-slot='uptime-log']");
        Assert.Contains("Slow", log.TextContent);
        Assert.DoesNotContain("Database failover", log.TextContent);
    }

    [Fact]
    public void Day_Without_Incidents_Shows_The_Empty_Message()
    {
        var cut = Render(One());
        cut.FindAll("[data-slot='uptime-day']")[3].Click();
        Assert.Contains("No incidents reported", cut.Find("[data-slot='uptime-log']").TextContent);
    }

    [Fact]
    public void No_Data_Day_Shows_No_Data_Message()
    {
        var cut = Render(new[] { new Lumeo.UptimeCard.UptimeService("New", Since: End) });
        cut.FindAll("[data-slot='uptime-day']")[0].Click();
        Assert.Contains("No data", cut.Find("[data-slot='uptime-log']").TextContent);
    }

    [Fact]
    public async Task Escape_Closes_The_Log_And_Returns_Focus_To_The_Day()
    {
        var cut = Render(One(Detailed(End)));
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        var dayId = cut.FindAll("[data-slot='uptime-day']")[9].GetAttribute("id");

        await cut.Find("[data-slot='uptime-log']").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(cut.FindAll("[data-slot='uptime-log']"));
        Assert.Contains(_module.Invocations["focusElementById"], i => (string?)i.Arguments[0] == dayId);
    }

    [Fact]
    public async Task Escape_On_A_Day_Closes_The_Log()
    {
        var cut = Render(One(Detailed(End)));
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        await cut.FindAll("[data-slot='uptime-day']")[9].KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(cut.FindAll("[data-slot='uptime-log']"));
    }

    [Fact]
    public void Close_Button_Closes_The_Log()
    {
        var cut = Render(One(Detailed(End)));
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        cut.Find("[data-slot='uptime-log-close']").Click();
        Assert.Empty(cut.FindAll("[data-slot='uptime-log']"));
    }

    [Fact]
    public void Log_Follows_Jalali_Calendar_And_Persian_Digits()
    {
        _culture = new CultureInfo("fa-IR");
        var cut = Render(One(Detailed(End)), more: p => p
            .Add(c => c.CalendarSystem, CalendarSystem.Jalali));
        cut.FindAll("[data-slot='uptime-day']")[9].Click();

        var log = cut.Find("[data-slot='uptime-log']");
        Assert.Contains("فروردین ۱۴۰۴", log.TextContent);
        Assert.Contains("۰۹:۱۲", log.TextContent);
        Assert.Contains("۴۲", log.TextContent);
        Assert.DoesNotMatch("[0-9]", log.TextContent);
    }

    [Fact]
    public void OnDayClick_Receives_Service_Date_Status_And_Incidents()
    {
        Lumeo.UptimeCard.UptimeDayClick? received = null;
        var incident = Detailed(End.AddDays(-1));
        var cut = Render(One(incident), more: p => p.Add(c => c.OnDayClick,
            Microsoft.AspNetCore.Components.EventCallback.Factory.Create<Lumeo.UptimeCard.UptimeDayClick>(this, e => received = e)));

        cut.FindAll("[data-slot='uptime-day']")[8].Click();

        Assert.NotNull(received);
        Assert.Equal("API", received!.Service.Name);
        Assert.Equal(End.AddDays(-1), received.Date);
        Assert.Equal(Lumeo.UptimeCard.UptimeStatus.MajorOutage, received.Status);
        Assert.Single(received.Incidents);
    }

    [Fact]
    public void Changing_Days_Down_Closes_An_Out_Of_Range_Log()
    {
        var cut = Render(One(), days: 10);
        cut.FindAll("[data-slot='uptime-day']")[9].Click();
        cut.Render(p => p.Add(c => c.Days, 5));
        Assert.Equal(5, cut.FindAll("[data-slot='uptime-day']").Count);
        Assert.Empty(cut.FindAll("[data-slot='uptime-log']"));
    }
}
