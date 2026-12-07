using System.Globalization;
using Bunit;
using Xunit;
using Lumeo.Tests.Helpers;
using L = Lumeo;

namespace Lumeo.Tests.Components.Calendar;

/// <summary>#610: weekday names follow a Persian culture even without ICU data (invariant English names).</summary>
public class CalendarPersianDayNamesTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    public CalendarPersianDayNamesTests() => _ctx.AddLumeoServices();
    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private static readonly string[] Fa =
        ["یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه", "شنبه"];

    // Mimics a runtime without culture data: fa-IR whose names are the invariant English ones.
    private static CultureInfo FaInvariantNames()
    {
        var c = new CultureInfo("fa-IR");
        var inv = CultureInfo.InvariantCulture.DateTimeFormat;
        c.DateTimeFormat.DayNames = (string[])inv.DayNames.Clone();
        c.DateTimeFormat.AbbreviatedDayNames = (string[])inv.AbbreviatedDayNames.Clone();
        return c;
    }

    [Fact]
    public void Persian_Culture_With_Invariant_Names_Gets_Persian_Names()
    {
        var c = FaInvariantNames();
        Assert.Equal(Fa, L.CalendarSystemMath.DayNames(c));
        Assert.Equal(Fa, L.CalendarSystemMath.AbbreviatedDayNames(c));
    }

    [Fact]
    public void Persian_Culture_With_Real_Data_Passes_Through()
    {
        var c = FaInvariantNames();
        var own = new[] { "a", "b", "c", "d", "e", "f", "g" };
        c.DateTimeFormat.DayNames = own;
        c.DateTimeFormat.AbbreviatedDayNames = own;
        Assert.Equal(own, L.CalendarSystemMath.DayNames(c));
        Assert.Equal(own, L.CalendarSystemMath.AbbreviatedDayNames(c));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public void NonPersian_Cultures_Unchanged(string name)
    {
        var c = new CultureInfo(name);
        Assert.Equal(c.DateTimeFormat.DayNames, L.CalendarSystemMath.DayNames(c));
        Assert.Equal(c.DateTimeFormat.AbbreviatedDayNames, L.CalendarSystemMath.AbbreviatedDayNames(c));
    }

    [Fact]
    public void Jalali_LongDate_Uses_Persian_Weekday()
    {
        // 2026-12-04 is a Friday.
        var text = L.CalendarSystemMath.LongDate(L.CalendarSystem.Jalali, new DateOnly(2026, 12, 4), FaInvariantNames());
        Assert.StartsWith("جمعه", text);
        Assert.DoesNotContain("Friday", text);
    }

    [Fact]
    public void Calendar_Headers_Are_Persian()
    {
        var cut = _ctx.Render<L.Calendar>(p => p.Add(c => c.Culture, FaInvariantNames()));
        Assert.Contains("جم", cut.Markup);
        Assert.DoesNotContain(">Su<", cut.Markup);
        Assert.DoesNotContain(">Fr<", cut.Markup);
    }
}
