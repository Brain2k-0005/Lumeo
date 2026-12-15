using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Lumeo.Tests.Helpers;

namespace Lumeo.Tests.Components.CountdownTests;

public class CountdownTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private readonly ManualTimeProvider _clock = new();

    // ManualTimeProvider starts at 2026-01-01T00:00:00Z.
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public CountdownTests()
    {
        _ctx.AddLumeoServices();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
    }

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.Countdown> Render(DateTime target, Action<ComponentParameterCollectionBuilder<Lumeo.Countdown>>? more = null) =>
        _ctx.Render<Lumeo.Countdown>(p =>
        {
            p.Add(c => c.TargetDate, target);
            more?.Invoke(p);
        });

    private static string Value(IRenderedComponent<Lumeo.Countdown> cut, string unit) =>
        cut.Find($"[data-unit='{unit}'] [data-slot='countdown-value']").TextContent;

    [Fact]
    public void Renders_All_Four_Units_With_Labels()
    {
        var cut = Render(Now.AddDays(1).AddHours(2).AddMinutes(3).AddSeconds(4));

        Assert.Equal("01", Value(cut, "days"));
        Assert.Equal("02", Value(cut, "hours"));
        Assert.Equal("03", Value(cut, "minutes"));
        Assert.Equal("04", Value(cut, "seconds"));
        Assert.Equal(new[] { "Days", "Hours", "Minutes", "Seconds" },
            cut.FindAll("[data-slot='countdown-label']").Select(e => e.TextContent).ToArray());
        Assert.Equal(3, cut.FindAll("[data-slot='countdown-separator']").Count);
    }

    [Fact]
    public void Root_Is_A_Timer_That_Does_Not_Announce_Every_Second()
    {
        var cut = Render(Now.AddDays(1).AddHours(2).AddMinutes(3).AddSeconds(4));
        var root = cut.Find("[data-slot='countdown']");

        Assert.Equal("timer", root.GetAttribute("role"));
        Assert.Equal("off", root.GetAttribute("aria-live"));
        // 1d 2h 3m 4s rounds up to the next whole minute for the spoken label.
        Assert.Equal("1 day, 2 hours, 4 minutes remaining", root.GetAttribute("aria-label"));
        Assert.Equal("true", cut.Find("[data-slot='countdown-units']").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Spoken_Label_Changes_At_Most_Once_A_Minute()
    {
        var cut = Render(Now.AddMinutes(5).AddSeconds(30));
        var first = cut.Find("[data-slot='countdown']").GetAttribute("aria-label");

        _clock.Advance(TimeSpan.FromSeconds(3.1));
        cut.WaitForAssertion(() => Assert.Equal("05", Value(cut, "minutes")));

        Assert.Equal(first, cut.Find("[data-slot='countdown']").GetAttribute("aria-label"));

        _clock.Advance(TimeSpan.FromSeconds(30));
        cut.WaitForAssertion(() =>
            Assert.NotEqual(first, cut.Find("[data-slot='countdown']").GetAttribute("aria-label")));
    }

    [Fact]
    public void Hidden_Larger_Unit_Rolls_Into_The_Next_Shown_Unit()
    {
        var cut = Render(Now.AddDays(1).AddHours(2).AddMinutes(3).AddSeconds(4), p => p.Add(c => c.ShowDays, false));

        Assert.Empty(cut.FindAll("[data-unit='days']"));
        Assert.Equal("26", Value(cut, "hours"));
        Assert.Equal("03", Value(cut, "minutes"));
    }

    [Fact]
    public void Hidden_Seconds_And_Minutes_Roll_Down_Correctly()
    {
        var cut = Render(Now.AddHours(1).AddMinutes(2).AddSeconds(3),
            p => p.Add(c => c.ShowDays, false).Add(c => c.ShowHours, false).Add(c => c.ShowSeconds, false));

        Assert.Equal("62", Value(cut, "minutes"));
        Assert.Single(cut.FindAll("[data-slot='countdown-value']"));
    }

    [Fact]
    public void All_Units_Hidden_Falls_Back_To_Seconds()
    {
        var cut = Render(Now.AddSeconds(42),
            p => p.Add(c => c.ShowDays, false).Add(c => c.ShowHours, false).Add(c => c.ShowMinutes, false).Add(c => c.ShowSeconds, false));

        Assert.Equal("42", Value(cut, "seconds"));
    }

    [Fact]
    public void Labels_Can_Be_Hidden_Compact_Or_Overridden()
    {
        var target = Now.AddMinutes(90);

        Assert.Empty(Render(target, p => p.Add(c => c.ShowLabels, false)).FindAll("[data-slot='countdown-label']"));

        var compact = Render(target, p => p.Add(c => c.CompactLabels, true));
        Assert.Equal(new[] { "d", "h", "m", "s" }, compact.FindAll("[data-slot='countdown-label']").Select(e => e.TextContent).ToArray());

        var custom = Render(target, p => p.Add(c => c.HoursLabel, "Std."));
        Assert.Contains("Std.", custom.FindAll("[data-slot='countdown-label']").Select(e => e.TextContent));
    }

    [Fact]
    public void Separator_Is_Configurable()
    {
        var cut = Render(Now.AddMinutes(5), p => p.Add(c => c.Separator, "·"));

        Assert.All(cut.FindAll("[data-slot='countdown-separator']"), e => Assert.Equal("·", e.TextContent));
    }

    [Fact]
    public void Inline_Never_Shows_Labels_And_Compact_Appends_Short_Labels()
    {
        var target = Now.AddHours(2).AddMinutes(3).AddSeconds(4);
        var cut = Render(target, p => p.Add(c => c.Appearance, Lumeo.Countdown.CountdownAppearance.Inline).Add(c => c.ShowDays, false));

        Assert.Empty(cut.FindAll("[data-slot='countdown-label']"));
        Assert.Equal("inline", cut.Find("[data-slot='countdown']").GetAttribute("data-appearance"));
        Assert.Equal("02:03:04", cut.Find("[data-slot='countdown-units']").TextContent);

        var compact = Render(target, p => p
            .Add(c => c.Appearance, Lumeo.Countdown.CountdownAppearance.Inline)
            .Add(c => c.ShowDays, false)
            .Add(c => c.CompactLabels, true)
            .Add(c => c.Separator, " "));
        Assert.Equal("02h 03m 04s", compact.Find("[data-slot='countdown-units']").TextContent);
    }

    [Fact]
    public void Ticks_Down_Once_A_Second()
    {
        var cut = Render(Now.AddSeconds(10));
        Assert.Equal("10", Value(cut, "seconds"));

        _clock.Advance(TimeSpan.FromSeconds(1.02));
        cut.WaitForAssertion(() => Assert.Equal("09", Value(cut, "seconds")));

        _clock.Advance(TimeSpan.FromSeconds(1.0));
        cut.WaitForAssertion(() => Assert.Equal("08", Value(cut, "seconds")));
    }

    [Fact]
    public void Flip_Marks_Digits_For_Animation_Only_After_The_First_Tick()
    {
        var cut = Render(Now.AddSeconds(10), p => p.Add(c => c.Appearance, Lumeo.Countdown.CountdownAppearance.Flip));
        Assert.Equal("flip", cut.Find("[data-slot='countdown']").GetAttribute("data-appearance"));
        Assert.All(cut.FindAll("[data-slot='countdown-value']"), e => Assert.Null(e.GetAttribute("data-flip")));

        _clock.Advance(TimeSpan.FromSeconds(1.02));
        cut.WaitForAssertion(() =>
            Assert.Equal("true", cut.Find("[data-unit='seconds'] [data-slot='countdown-value']").GetAttribute("data-flip")));
    }

    [Fact]
    public void Completes_Once_Shows_CompletedText_And_Raises_OnComplete_After_The_Render()
    {
        var completed = 0;
        var textWhenRaised = (string?)null;
        IRenderedComponent<Lumeo.Countdown>? cut = null;
        cut = Render(Now.AddSeconds(3), p => p.Add(c => c.OnComplete, () =>
        {
            completed++;
            textWhenRaised = cut!.Find("[data-slot='countdown']").TextContent;
        }));

        _clock.Advance(TimeSpan.FromSeconds(4));
        cut.WaitForAssertion(() => Assert.Equal(1, completed));

        Assert.Equal("Time's up!", textWhenRaised);
        Assert.Equal("completed", cut.Find("[data-slot='countdown']").GetAttribute("data-state"));
        Assert.Empty(cut.FindAll("[data-slot='countdown-units']"));
        Assert.Equal("Time's up!", cut.Find("[data-slot='countdown']").GetAttribute("aria-label"));

        _clock.Advance(TimeSpan.FromSeconds(30));
        cut.Render();
        Assert.Equal(1, completed);
        Assert.Equal(0, _clock.ArmedTimerCount);
    }

    [Fact]
    public void Target_Already_Past_On_First_Render_Completes_Immediately_And_Fires_Once()
    {
        var completed = 0;
        var cut = Render(Now.AddMinutes(-5), p => p
            .Add(c => c.CompletedText, "Launched")
            .Add(c => c.OnComplete, () => completed++));

        Assert.Equal("Launched", cut.Find("[data-slot='countdown']").TextContent);
        Assert.Equal(1, completed);

        cut.Render();
        Assert.Equal(1, completed);
        Assert.Equal(0, _clock.ArmedTimerCount);
    }

    [Fact]
    public void A_New_Future_Target_Rearms_The_Countdown_And_OnComplete()
    {
        var completed = 0;
        var cut = Render(Now.AddMinutes(-1), p => p.Add(c => c.OnComplete, () => completed++));
        Assert.Equal(1, completed);

        cut.Render(p => p.Add(c => c.TargetDate, Now.AddSeconds(5)));
        Assert.Equal("running", cut.Find("[data-slot='countdown']").GetAttribute("data-state"));
        Assert.Equal("05", Value(cut, "seconds"));

        _clock.Advance(TimeSpan.FromSeconds(6));
        cut.WaitForAssertion(() => Assert.Equal(2, completed));
    }

    [Fact]
    public void Utc_Target_Is_Read_As_Utc_And_Local_Target_As_Local_Time_Of_The_Provider()
    {
        _clock.Zone = TimeZoneInfo.CreateCustomTimeZone("plus2", TimeSpan.FromHours(2), "plus2", "plus2");

        // 02:00:10 local at +02:00 is 00:00:10Z, ten seconds after the fake "now".
        var local = Render(new DateTime(2026, 1, 1, 2, 0, 10, DateTimeKind.Unspecified));
        Assert.Equal("10", Value(local, "seconds"));
        Assert.Equal("00", Value(local, "minutes"));

        var utc = Render(new DateTime(2026, 1, 1, 0, 0, 10, DateTimeKind.Utc));
        Assert.Equal("10", Value(utc, "seconds"));
    }

    [Fact]
    public void Disposing_Stops_The_Timer()
    {
        var cut = Render(Now.AddMinutes(1));
        Assert.Equal(1, _clock.ArmedTimerCount);

        cut.Instance.Dispose();
        Assert.Equal(0, _clock.ArmedTimerCount);

        _clock.Advance(TimeSpan.FromMinutes(2)); // must not throw or render
    }

    [Fact]
    public void Class_And_Additional_Attributes_Reach_The_Root()
    {
        var cut = Render(Now.AddMinutes(1), p => p
            .Add(c => c.Class, "mt-4")
            .AddUnmatched("data-testid", "launch")
            .AddUnmatched("style", "--lumeo-countdown-bg: red"));

        var root = cut.Find("[data-slot='countdown']");
        Assert.Contains("mt-4", root.ClassName);
        Assert.Equal("launch", root.GetAttribute("data-testid"));
        Assert.Equal("--lumeo-countdown-bg: red", root.GetAttribute("style"));
    }

    [Fact]
    public void Labels_Follow_The_Current_Ui_Culture()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("de");
            var cut = Render(Now.AddDays(2).AddMinutes(1));
            Assert.Equal(new[] { "Tage", "Stunden", "Minuten", "Sekunden" },
                cut.FindAll("[data-slot='countdown-label']").Select(e => e.TextContent).ToArray());
            Assert.Equal("2 Tage, 1 Minute verbleibend", cut.Find("[data-slot='countdown']").GetAttribute("aria-label"));

            var done = Render(Now.AddDays(-1));
            Assert.Equal("Die Zeit ist abgelaufen!", done.Find("[data-slot='countdown']").TextContent);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
