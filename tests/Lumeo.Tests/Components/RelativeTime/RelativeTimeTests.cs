using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.RelativeTimeTests;

public class RelativeTimeTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly ManualTimeProvider _clock = new();
    private readonly CultureInfo _previousUi = CultureInfo.CurrentUICulture;

    // ManualTimeProvider starts at 2026-01-01T00:00:00Z.
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public RelativeTimeTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        CultureInfo.CurrentUICulture = new CultureInfo("en-US");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        CultureInfo.CurrentUICulture = _previousUi;
        await _ctx.DisposeAsync();
    }

    private IRenderedComponent<Lumeo.RelativeTime> Render(DateTimeOffset? value, Action<ComponentParameterCollectionBuilder<Lumeo.RelativeTime>>? more = null) =>
        _ctx.Render<Lumeo.RelativeTime>(p =>
        {
            p.Add(c => c.Value, value).Add(c => c.ShowTooltip, false);
            more?.Invoke(p);
        });

    private static string Text(IRenderedComponent<Lumeo.RelativeTime> cut) => cut.Find("time").TextContent;

    [Theory]
    [InlineData(-2, "just now")]
    [InlineData(3, "just now")]
    [InlineData(-30, "30 seconds ago")]
    [InlineData(-60, "1 minute ago")]
    [InlineData(-5 * 60 - 10, "5 minutes ago")]
    [InlineData(-3600, "1 hour ago")]
    [InlineData(-5 * 3600, "5 hours ago")]
    [InlineData(-86400, "1 day ago")]
    [InlineData(-3 * 86400, "3 days ago")]
    [InlineData(-7 * 86400, "1 week ago")]
    [InlineData(-21 * 86400, "3 weeks ago")]
    [InlineData(-30 * 86400, "1 month ago")]
    [InlineData(-200 * 86400, "6 months ago")]
    [InlineData(-364 * 86400, "11 months ago")]
    [InlineData(-365 * 86400, "1 year ago")]
    [InlineData(-800 * 86400, "2 years ago")]
    [InlineData(45, "in 45 seconds")]
    [InlineData(2 * 3600 + 5, "in 2 hours")]
    [InlineData(86400 + 10, "in 1 day")]
    public void Describes_The_Distance_In_Words(int offsetSeconds, string expected)
    {
        var cut = Render(Now.AddSeconds(offsetSeconds), p => p.Add(c => c.Live, false));

        Assert.Equal(expected, Text(cut));
    }

    [Fact]
    public void Renders_A_Time_Element_With_A_Machine_Readable_Datetime()
    {
        var value = new DateTimeOffset(2026, 1, 1, 0, 50, 0, TimeSpan.FromHours(1));
        var cut = Render(value);

        var time = cut.Find("time");
        Assert.Equal("time", time.TagName.ToLowerInvariant());
        Assert.Equal(value, DateTimeOffset.Parse(time.GetAttribute("datetime")!, CultureInfo.InvariantCulture));
        Assert.Equal("10 minutes ago", time.TextContent);
    }

    [Fact]
    public void Null_Value_Shows_EmptyText_And_No_Time_Element()
    {
        var cut = Render(null);
        Assert.Equal("-", cut.Find("[data-slot='relative-time']").TextContent);
        Assert.Empty(cut.FindAll("time"));
        Assert.Equal(0, _clock.ArmedTimerCount);

        var custom = Render(null, p => p.Add(c => c.EmptyText, "never"));
        Assert.Equal("never", custom.Find("[data-slot='relative-time']").TextContent);
    }

    [Fact]
    public void Formatter_Replaces_All_The_Words_And_Receives_A_Signed_Age()
    {
        TimeSpan? seen = null;
        var cut = Render(Now.AddMinutes(-3), p => p.Add(c => c.Formatter, age =>
        {
            seen = age;
            return $"for {(int)age.TotalMinutes} min sedan";
        }));
        Assert.Equal("for 3 min sedan", Text(cut));
        Assert.Equal(TimeSpan.FromMinutes(3), seen);

        var future = Render(Now.AddMinutes(10), p => p.Add(c => c.Formatter, age => age < TimeSpan.Zero ? "later" : "earlier"));
        Assert.Equal("later", Text(future));

        var justNow = Render(Now, p => p.Add(c => c.Formatter, _ => "nu"));
        Assert.Equal("nu", Text(justNow));
    }

    [Fact]
    public void AbsoluteAfter_Switches_To_A_Date_In_Either_Direction_Using_The_Zone()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus3", TimeSpan.FromHours(3), "plus3", "plus3");
        var past = Now.AddDays(-10).AddHours(22); // 2025-12-22 22:00Z = 2025-12-23 01:00 at +03:00

        var relative = Render(Now.AddDays(-2), p => p
            .Add(c => c.AbsoluteAfter, TimeSpan.FromDays(7)).Add(c => c.Format, "yyyy-MM-dd HH:mm").Add(c => c.TimeZone, zone));
        Assert.Equal("2 days ago", Text(relative));

        var absolutePast = Render(past, p => p
            .Add(c => c.AbsoluteAfter, TimeSpan.FromDays(7)).Add(c => c.Format, "yyyy-MM-dd HH:mm").Add(c => c.TimeZone, zone));
        Assert.Equal("2025-12-23 01:00", Text(absolutePast));

        var absoluteFuture = Render(Now.AddDays(30), p => p
            .Add(c => c.AbsoluteAfter, TimeSpan.FromDays(7)).Add(c => c.Format, "yyyy-MM-dd").Add(c => c.TimeZone, zone));
        Assert.Equal("2026-01-31", Text(absoluteFuture));
    }

    [Fact]
    public void Absolute_Dates_Win_Over_The_Formatter()
    {
        var cut = Render(Now.AddDays(-40), p => p
            .Add(c => c.AbsoluteAfter, TimeSpan.FromDays(7))
            .Add(c => c.Format, "yyyy")
            .Add(c => c.TimeZone, TimeZoneInfo.Utc)
            .Add(c => c.Formatter, _ => "words"));

        Assert.Equal("2025", Text(cut));
    }

    [Fact]
    public void Live_Text_Updates_With_An_Adaptive_Interval_And_One_Timer()
    {
        var cut = Render(Now.AddSeconds(-50));
        Assert.Equal("50 seconds ago", Text(cut));
        Assert.Equal(1, _clock.ArmedTimerCount);

        // Under a minute it ticks every second.
        _clock.Advance(TimeSpan.FromSeconds(2.2));
        cut.WaitForAssertion(() => Assert.Equal("52 seconds ago", Text(cut)));

        // After the minute boundary it moves to minute steps.
        _clock.Advance(TimeSpan.FromSeconds(9));
        cut.WaitForAssertion(() => Assert.Equal("1 minute ago", Text(cut)));
        Assert.Equal(1, _clock.ArmedTimerCount);

        _clock.Advance(TimeSpan.FromMinutes(5));
        cut.WaitForAssertion(() => Assert.Equal("6 minutes ago", Text(cut)));

        // Beyond an hour it moves hourly.
        _clock.Advance(TimeSpan.FromHours(3));
        cut.WaitForAssertion(() => Assert.Equal("3 hours ago", Text(cut)));
        Assert.Equal(1, _clock.ArmedTimerCount);
    }

    [Fact]
    public void A_Future_Value_Counts_Down_In_Words()
    {
        var cut = Render(Now.AddMinutes(3).AddSeconds(30));
        Assert.Equal("in 3 minutes", Text(cut));

        _clock.Advance(TimeSpan.FromMinutes(1));
        cut.WaitForAssertion(() => Assert.Equal("in 2 minutes", Text(cut)));

        _clock.Advance(TimeSpan.FromMinutes(3));
        cut.WaitForAssertion(() => Assert.Matches("^(29|30|31) seconds ago$", Text(cut)));
    }

    [Fact]
    public void Live_Off_Never_Creates_A_Timer()
    {
        var cut = Render(Now.AddSeconds(-50), p => p.Add(c => c.Live, false));
        Assert.Equal(0, _clock.ArmedTimerCount);

        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal("50 seconds ago", Text(cut));

        cut.Render(); // a parent render recomputes
        Assert.Equal("5 minutes ago", Text(cut));
    }

    [Fact]
    public void An_Absolute_Past_Value_Stops_Ticking()
    {
        Render(Now.AddDays(-30), p => p.Add(c => c.AbsoluteAfter, TimeSpan.FromDays(7)));

        Assert.Equal(0, _clock.ArmedTimerCount);
    }

    [Fact]
    public void Disposing_Stops_The_Timer()
    {
        var cut = Render(Now.AddSeconds(-5));
        Assert.Equal(1, _clock.ArmedTimerCount);

        cut.Instance.Dispose();
        Assert.Equal(0, _clock.ArmedTimerCount);

        _clock.Advance(TimeSpan.FromMinutes(5)); // must not throw
    }

    [Fact]
    public void Changing_Value_Rearms_For_The_New_Interval()
    {
        var cut = Render(Now.AddDays(-2));
        Assert.Equal("2 days ago", Text(cut));

        cut.Render(p => p.Add(c => c.Value, Now.AddSeconds(-10)));
        Assert.Equal("10 seconds ago", Text(cut));

        _clock.Advance(TimeSpan.FromSeconds(1.1));
        cut.WaitForAssertion(() => Assert.Equal("11 seconds ago", Text(cut)));
    }

    [Fact]
    public void Tooltip_Shows_The_Full_Date_In_The_Zone_And_Format()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");
        var cut = _ctx.Render<Lumeo.RelativeTime>(p => p
            .Add(c => c.Value, Now.AddMinutes(-10))
            .Add(c => c.TimeZone, zone)
            .Add(c => c.TooltipFormat, "yyyy-MM-dd HH:mm:ss"));

        Assert.NotNull(cut.Find("[data-slot='tooltip']"));
        cut.Find("[data-slot='tooltip']").TriggerEvent("onmouseenter", new MouseEventArgs());

        cut.WaitForAssertion(() => Assert.Equal("2026-01-01 01:50:00",
            cut.Find("[role='tooltip']").TextContent.Trim()), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void ShowTooltip_False_Renders_No_Tooltip()
    {
        var cut = Render(Now.AddMinutes(-1));

        Assert.Empty(cut.FindAll("[data-slot='tooltip']"));
    }

    [Fact]
    public void Size_Maps_To_The_Type_Scale_And_Md_Inherits()
    {
        Assert.Null(Render(Now).Find("time").GetAttribute("data-size"));
        Assert.Equal("lg", Render(Now, p => p.Add(c => c.Size, Lumeo.Size.Lg)).Find("time").GetAttribute("data-size"));
        Assert.Equal("xs", Render(Now, p => p.Add(c => c.Size, Lumeo.Size.Xs)).Find("time").GetAttribute("data-size"));

        var custom = Render(Now, p => p.Add(c => c.Size, Lumeo.Size.Lg).Add(c => c.SizeValue, "18px"));
        Assert.Null(custom.Find("time").GetAttribute("data-size"));
        Assert.Equal("font-size: 18px", custom.Find("time").GetAttribute("style"));
    }

    [Fact]
    public void Class_Style_And_Attributes_Reach_The_Time_Element()
    {
        var cut = Render(Now, p => p
            .Add(c => c.Class, "font-medium")
            .Add(c => c.SizeValue, "14px")
            .AddUnmatched("style", "opacity: .5")
            .AddUnmatched("data-testid", "when"));

        var time = cut.Find("time");
        Assert.Equal("font-medium", time.ClassName);
        Assert.Equal("when", time.GetAttribute("data-testid"));
        Assert.Equal("font-size: 14px; opacity: .5", time.GetAttribute("style"));
    }

    [Theory]
    [InlineData("de", -5 * 60, "vor 5 Minuten")]
    [InlineData("de", 3 * 86400 + 5, "in 3 Tagen")]
    [InlineData("es", -3600, "hace 1 hora")]
    [InlineData("fr", -2 * 3600, "il y a 2 heures")]
    [InlineData("ru", -1 * 60, "1 минуту назад")]
    [InlineData("ru", -2 * 60, "2 минуты назад")]
    [InlineData("ru", -5 * 60, "5 минут назад")]
    [InlineData("ru", -21 * 60, "21 минуту назад")]
    [InlineData("ru", -11 * 60, "11 минут назад")]
    [InlineData("pl", -3 * 3600, "3 godziny temu")]
    [InlineData("ar", -3 * 60, "منذ 3 دقائق")]
    [InlineData("ar", -11 * 60, "منذ 11 دقيقة")]
    [InlineData("ja", -5 * 60, "5分前")]
    [InlineData("zh-CN", 5 * 60 + 5, "5分钟后")]
    public void Words_Follow_The_Culture_With_Plural_Forms(string culture, int offsetSeconds, string expected)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);

        var cut = Render(Now.AddSeconds(offsetSeconds), p => p.Add(c => c.Live, false));

        Assert.Equal(expected, Text(cut));
    }

    [Fact]
    public void Culture_Parameter_Overrides_The_Current_Culture_Without_Leaking()
    {
        var cut = Render(Now.AddMinutes(-5), p => p.Add(c => c.Culture, new CultureInfo("de")));

        Assert.Equal("vor 5 Minuten", Text(cut));
        Assert.Equal("en-US", CultureInfo.CurrentUICulture.Name);
    }

    [Fact]
    public void Persian_Culture_Renders_Jalali_Dates_And_Persian_Digits_And_Words()
    {
        var fa = new CultureInfo("fa-IR");
        // 2026-06-15 is 25 Khordad 1405.
        var value = new DateTimeOffset(2026, 6, 15, 8, 30, 0, TimeSpan.Zero);

        var date = Render(value, p => p
            .Add(c => c.Culture, fa).Add(c => c.AbsoluteAfter, TimeSpan.FromDays(1)).Add(c => c.TimeZone, TimeZoneInfo.Utc));
        Assert.Equal("۱۴۰۵/۰۳/۲۵", Text(date));
        Assert.Contains("1405", ToAscii(Text(date)));

        var long_ = Render(value, p => p
            .Add(c => c.Culture, fa).Add(c => c.AbsoluteAfter, TimeSpan.FromDays(1)).Add(c => c.TimeZone, TimeZoneInfo.Utc).Add(c => c.Format, "D"));
        Assert.Equal("دوشنبه ۲۵ خرداد ۱۴۰۵", Text(long_));

        var tooltip = _ctx.Render<Lumeo.RelativeTime>(p => p.Add(c => c.Value, value).Add(c => c.Culture, fa).Add(c => c.TimeZone, TimeZoneInfo.Utc).Add(c => c.TooltipFormat, "G"));
        tooltip.Find("[data-slot='tooltip']").TriggerEvent("onmouseenter", new MouseEventArgs());
        tooltip.WaitForAssertion(() => Assert.Equal("۱۴۰۵/۰۳/۲۵ ۰۸:۳۰:۰۰", tooltip.Find("[role='tooltip']").TextContent.Trim()), TimeSpan.FromSeconds(5));

        var words = Render(Now.AddMinutes(-5), p => p.Add(c => c.Culture, fa).Add(c => c.Live, false));
        Assert.Equal("۵ دقیقه پیش", Text(words));

        var now = Render(Now, p => p.Add(c => c.Culture, fa).Add(c => c.Live, false));
        Assert.Equal("همین الان", Text(now));
    }

    [Fact]
    public void Persian_UI_Culture_Alone_Is_Enough()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("fa-IR");

        var cut = Render(Now.AddDays(-30), p => p.Add(c => c.AbsoluteAfter, TimeSpan.FromDays(1)).Add(c => c.TimeZone, TimeZoneInfo.Utc));

        // 2025-12-02 is 11 Azar 1404.
        Assert.Equal("۱۴۰۴/۰۹/۱۱", Text(cut));
    }

    [Fact]
    public void Non_Persian_Date_Uses_The_Cultures_Own_Pattern()
    {
        var cut = Render(Now.AddDays(-40), p => p
            .Add(c => c.Culture, new CultureInfo("de-DE")).Add(c => c.AbsoluteAfter, TimeSpan.FromDays(7)).Add(c => c.TimeZone, TimeZoneInfo.Utc));

        Assert.Equal("22.11.2025", Text(cut));
    }

    private static string ToAscii(string text) =>
        new(text.Select(ch => ch is >= '۰' and <= '۹' ? (char)('0' + (ch - '۰')) : ch).ToArray());
}
