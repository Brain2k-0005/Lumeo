using System.Globalization;
using Bunit;
using Lumeo.Services.Localization;
using Lumeo.Tests.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Lumeo.Tests.Components.CronSchedule;

public class CronScheduleTests : IAsyncLifetime
{
    private readonly BunitContext _ctx = new();
    private static readonly DateTimeOffset Ref = new(2025, 1, 15, 10, 30, 0, TimeSpan.FromHours(2));

    public CronScheduleTests() => _ctx.AddLumeoServices();

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _ctx.DisposeAsync();

    private IRenderedComponent<Lumeo.CronSchedule> Render(Action<ComponentParameterCollectionBuilder<Lumeo.CronSchedule>> p)
        => _ctx.Render<Lumeo.CronSchedule>(p);

    private CronDescriber Describer(string culture)
        => new(_ctx.Services.GetRequiredService<ILumeoLocalizer>(), CultureInfo.GetCultureInfo(culture));

    private static void WithUi(string culture, Action act)
    {
        var previous = CultureInfo.CurrentUICulture;
        try { CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture); act(); }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    // ICU puts a narrow no-break space before AM/PM on newer runtimes; compare with a plain space.
    private static string Norm(string s) => s.Replace(' ', ' ').Replace(' ', ' ');

    private static CronExpression Parse(string text)
    {
        Assert.True(CronExpression.TryParse(text, out var e, out _));
        return e!;
    }

    // ---- rendering --------------------------------------------------------------------------

    [Fact]
    public void Renders_summary_expression_and_five_fields()
    {
        var cut = Render(p => p.Add(c => c.Expression, "0 9 * * 1-5"));

        Assert.Equal("valid", cut.Find("[data-slot='cron-schedule']").GetAttribute("data-state"));
        Assert.Equal("At 9:00 AM, on Monday through Friday.", Norm(cut.Find("[data-slot='cron-schedule-summary']").TextContent.Trim()));
        Assert.Equal("0 9 * * 1-5", cut.Find("[data-slot='cron-schedule-expression']").TextContent.Trim());

        var fields = cut.FindAll("[data-slot='cron-schedule-field']");
        Assert.Equal(5, fields.Count);
        Assert.Equal(new[] { "minute", "hour", "day-of-month", "month", "day-of-week" }, fields.Select(f => f.GetAttribute("data-field")));
        Assert.Equal(new[] { "0", "9", "*", "*", "1-5" }, fields.Select(f => f.QuerySelector("code")!.TextContent.Trim()));
        Assert.Equal(new[] { "Minute", "Hour", "Day of month", "Month", "Day of week" }, fields.Select(f => f.QuerySelector("dt")!.TextContent.Trim()));

        var meanings = fields.Select(f => f.QuerySelector(".lumeo-cron-field-meaning")!.TextContent.Trim()).ToArray();
        Assert.Equal("at minute 0", meanings[0]);
        Assert.Equal("at hour 9", meanings[1]);
        Assert.Equal("every day of the month", meanings[2]);
        Assert.Equal("every month", meanings[3]);
        Assert.Equal("on Monday through Friday", meanings[4]);
    }

    [Fact]
    public void ShowFields_false_keeps_summary_and_next_runs_but_drops_the_breakdown()
    {
        var cut = Render(p => p.Add(c => c.Expression, "0 9 * * 1-5").Add(c => c.ShowFields, false).Add(c => c.ShowNextRuns, 2).Add(c => c.ReferenceDate, Ref));
        Assert.Empty(cut.FindAll("[data-slot='cron-schedule-fields']"));
        Assert.Single(cut.FindAll("[data-slot='cron-schedule-summary']"));
        Assert.Equal(2, cut.FindAll("[data-slot='cron-schedule-run']").Count);
    }

    [Fact]
    public void Group_is_labelled_by_title_or_default()
    {
        var plain = Render(p => p.Add(c => c.Expression, "* * * * *"));
        Assert.Equal("Cron schedule", plain.Find("[data-slot='cron-schedule']").GetAttribute("aria-label"));
        Assert.Empty(plain.FindAll("[data-slot='cron-schedule-title']"));

        var titled = Render(p => p.Add(c => c.Expression, "* * * * *").Add(c => c.Title, "Nightly backup"));
        Assert.Equal("Nightly backup", titled.Find("[data-slot='cron-schedule']").GetAttribute("aria-label"));
        Assert.Equal("Nightly backup", titled.Find("[data-slot='cron-schedule-title']").TextContent.Trim());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_expression_shows_error_state(string? expression)
    {
        var cut = Render(p => p.Add(c => c.Expression, expression));
        Assert.Equal("invalid", cut.Find("[data-slot='cron-schedule']").GetAttribute("data-state"));
        Assert.Equal("alert", cut.Find("[data-slot='cron-schedule-error']").GetAttribute("role"));
        Assert.Contains("Invalid cron expression", cut.Find("[data-slot='cron-schedule-error']").TextContent);
        Assert.Contains("five fields", cut.Find("[data-slot='cron-schedule-error-message']").TextContent);
        Assert.Empty(cut.FindAll("[data-slot='cron-schedule-field']"));
        Assert.Empty(cut.FindAll("[data-slot='cron-schedule-summary']"));
    }

    [Theory]
    [InlineData("* * * *", "Expected 5 fields")]
    [InlineData("61 * * * *", "outside the allowed range 0-59")]
    [InlineData("x * * * *", "not valid in the Minute field")]
    [InlineData("* * * * FOO", "not valid in the Day of week field")]
    public void Invalid_expression_shows_localised_reason_and_keeps_the_raw_text(string expression, string reason)
    {
        var cut = Render(p => p.Add(c => c.Expression, expression).Add(c => c.ShowNextRuns, 3));
        Assert.Equal("invalid", cut.Find("[data-slot='cron-schedule']").GetAttribute("data-state"));
        Assert.Contains(reason, cut.Find("[data-slot='cron-schedule-error-message']").TextContent);
        Assert.Equal(expression, cut.Find("[data-slot='cron-schedule-expression']").TextContent.Trim());
        Assert.Empty(cut.FindAll("[data-slot='cron-schedule-next']"));
    }

    [Fact]
    public void Invalid_expression_can_become_valid_on_rerender()
    {
        var cut = Render(p => p.Add(c => c.Expression, "nope"));
        Assert.Equal("invalid", cut.Find("[data-slot='cron-schedule']").GetAttribute("data-state"));
        cut.Render(p => p.Add(c => c.Expression, "*/5 * * * *"));
        Assert.Equal("valid", cut.Find("[data-slot='cron-schedule']").GetAttribute("data-state"));
        Assert.Equal("Every 5 min.", cut.Find("[data-slot='cron-schedule-summary']").TextContent.Trim());
    }

    [Fact]
    public void Markup_of_invalid_input_is_encoded()
    {
        var cut = Render(p => p.Add(c => c.Expression, "<img src=x onerror=alert(1)> * * * *"));
        Assert.Empty(cut.FindAll("img"));
    }

    // ---- next runs --------------------------------------------------------------------------

    [Fact]
    public void Next_runs_are_hidden_by_default()
    {
        var cut = Render(p => p.Add(c => c.Expression, "0 9 * * *").Add(c => c.ReferenceDate, Ref));
        Assert.Empty(cut.FindAll("[data-slot='cron-schedule-next']"));
    }

    [Fact]
    public void ShowNextRuns_lists_that_many_runs_from_the_reference_date()
    {
        var cut = Render(p => p
            .Add(c => c.Expression, "0 9 * * 1-5")
            .Add(c => c.ShowNextRuns, 3)
            .Add(c => c.ReferenceDate, Ref));

        var items = cut.FindAll("[data-slot='cron-schedule-run']");
        Assert.Equal(3, items.Count);
        Assert.Equal(new[]
        {
            "2025-01-16T09:00:00+02:00", "2025-01-17T09:00:00+02:00", "2025-01-20T09:00:00+02:00",
        }, items.Select(i => i.QuerySelector("time")!.GetAttribute("datetime")));
        Assert.Contains("Thursday, January 16, 2025 9:00 AM", Norm(items[0].TextContent));
        Assert.Equal("Next runs", cut.Find(".lumeo-cron-next-title").TextContent.Trim());
    }

    [Fact]
    public void Custom_run_format_and_culture_apply()
    {
        var custom = Render(p => p
            .Add(c => c.Expression, "0 9 * * *").Add(c => c.ShowNextRuns, 1).Add(c => c.ReferenceDate, Ref)
            .Add(c => c.NextRunFormat, "yyyy-MM-dd HH:mm"));
        Assert.Equal("2025-01-16 09:00", custom.Find("[data-slot='cron-schedule-run']").TextContent.Trim());

        var german = Render(p => p
            .Add(c => c.Expression, "0 9 * * *").Add(c => c.ShowNextRuns, 1).Add(c => c.ReferenceDate, Ref)
            .Add(c => c.Culture, CultureInfo.GetCultureInfo("de-DE")));
        var text = german.Find("[data-slot='cron-schedule-run']").TextContent;
        Assert.Contains("Donnerstag", text);
        Assert.Contains("Januar", text);
        Assert.Contains("09:00", text);
    }

    [Fact]
    public void ShowNextRuns_is_capped_at_fifty_and_negative_hides()
    {
        var many = Render(p => p.Add(c => c.Expression, "* * * * *").Add(c => c.ShowNextRuns, 500).Add(c => c.ReferenceDate, Ref));
        Assert.Equal(Lumeo.CronSchedule.MaxNextRuns, many.FindAll("[data-slot='cron-schedule-run']").Count);
        Assert.Equal(50, Lumeo.CronSchedule.MaxNextRuns);

        var negative = Render(p => p.Add(c => c.Expression, "* * * * *").Add(c => c.ShowNextRuns, -4).Add(c => c.ReferenceDate, Ref));
        Assert.Empty(negative.FindAll("[data-slot='cron-schedule-next']"));
    }

    [Fact]
    public void Reference_date_defaults_to_now()
    {
        var before = DateTimeOffset.Now;
        var cut = Render(p => p.Add(c => c.Expression, "* * * * *").Add(c => c.ShowNextRuns, 1));
        var iso = cut.Find("[data-slot='cron-schedule-run'] time").GetAttribute("datetime")!;
        var first = DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture);
        Assert.True(first > before.AddMinutes(-1) && first <= before.AddMinutes(3), iso);
    }

    [Fact]
    public void Expression_that_never_fires_says_so()
    {
        var cut = Render(p => p.Add(c => c.Expression, "0 0 31 2 *").Add(c => c.ShowNextRuns, 3).Add(c => c.ReferenceDate, Ref));
        Assert.Empty(cut.FindAll("[data-slot='cron-schedule-run']"));
        Assert.Contains("No upcoming run within the next 10 years", cut.Find(".lumeo-cron-next-empty").TextContent);
    }

    // ---- class / attributes -----------------------------------------------------------------

    [Fact]
    public void Class_and_additional_attributes_reach_the_root()
    {
        var cut = Render(p => p
            .Add(c => c.Expression, "* * * * *")
            .Add(c => c.Class, "my-extra")
            .AddUnmatched("data-testid", "cron-1")
            .AddUnmatched("style", "--lumeo-cron-schedule-accent: red"));
        var root = cut.Find("[data-slot='cron-schedule']");
        Assert.Contains("lumeo-cron", root.ClassName);
        Assert.Contains("my-extra", root.ClassName);
        Assert.Equal("cron-1", root.GetAttribute("data-testid"));
        Assert.Contains("--lumeo-cron-schedule-accent", root.GetAttribute("style"));
    }

    // ---- describer: English -----------------------------------------------------------------

    [Theory]
    [InlineData("* * * * *", "Every minute.")]
    [InlineData("*/15 * * * *", "Every 15 min.")]
    [InlineData("5 * * * *", "Every hour at minute 5.")]
    [InlineData("0,30 * * * *", "Every hour at minute 0 and 30.")]
    [InlineData("0 9 * * *", "At 9:00 AM, every day.")]
    [InlineData("30 8,17 * * *", "At 8:30 AM and 5:30 PM, every day.")]
    [InlineData("0 0 1 * *", "At 12:00 AM, on day 1.")]
    [InlineData("0 0 1 JAN,JUL *", "At 12:00 AM, on day 1, in January and July.")]
    [InlineData("0 0 1,15,20 * *", "At 12:00 AM, on day 1, 15 and 20.")]
    [InlineData("0 0 1 * 1", "At 12:00 AM, on day 1 or on Monday.")]
    [InlineData("0 9 * * 0", "At 9:00 AM, on Sunday.")]
    [InlineData("0 9 * * 7", "At 9:00 AM, on Sunday.")]
    [InlineData("0 9 * * 5-7", "At 9:00 AM, on Friday through Saturday and Sunday.")]
    [InlineData("0 9-17 * * *", "At minute 0, at hour 9 through 17, every day.")]
    [InlineData("0 */2 * * *", "At minute 0, in steps of 2, from 0 through 23, every day.")]
    [InlineData("* 9 * * *", "Every minute, at hour 9, every day.")]
    [InlineData("*/5 9-17 * * 1-5", "In steps of 5, from 0 through 59, at hour 9 through 17, on Monday through Friday.")]
    public void Summary_in_english(string expression, string expected)
    {
        Assert.Equal(expected, Norm(Describer("en-US").Summary(Parse(expression))));
    }

    [Fact]
    public void Field_meanings_in_english()
    {
        var d = Describer("en-US");
        var e = Parse("*/15 8-18 1,15 JAN-MAR 1-5");
        Assert.Equal("in steps of 15, from 0 through 59", d.DescribeField(e.Minute));
        Assert.Equal("at hour 8 through 18", d.DescribeField(e.Hour));
        Assert.Equal("on day 1 and 15", d.DescribeField(e.DayOfMonth));
        Assert.Equal("in January through March", d.DescribeField(e.Month));
        Assert.Equal("on Monday through Friday", d.DescribeField(e.DayOfWeek));
    }

    // ---- describer: German ------------------------------------------------------------------

    [Theory]
    [InlineData("* * * * *", "Jede Minute.")]
    [InlineData("*/15 * * * *", "Alle 15 Minuten.")]
    [InlineData("5 * * * *", "Stündlich in Minute 5.")]
    [InlineData("0 9 * * 1-5", "Um 09:00, am Montag bis Freitag.")]
    [InlineData("30 8,17 * * *", "Um 08:30 und 17:30, jeden Tag.")]
    [InlineData("0 0 1 JAN,MAR *", "Um 00:00, am Tag 1, im Januar und März.")]
    [InlineData("0 0 1 * 1", "Um 00:00, am Tag 1 oder am Montag.")]
    public void Summary_in_german(string expression, string expected)
    {
        WithUi("de-DE", () => Assert.Equal(expected, Describer("de-DE").Summary(Parse(expression))));
    }

    [Fact]
    public void German_fields_and_errors() => WithUi("de-DE", () =>
    {
        var d = Describer("de-DE");
        var e = Parse("*/15 8-18 * * 1-5");
        Assert.Equal("in 15er-Schritten, von 0 bis 59", d.DescribeField(e.Minute));
        Assert.Equal("um 8 bis 18 Uhr", d.DescribeField(e.Hour));
        Assert.Equal("jede Minute", d.DescribeField(Parse("* * * * *").Minute));
        Assert.Equal("Tag des Monats", d.FieldName(CronFieldKind.DayOfMonth));

        CronExpression.TryParse("* * * *", out _, out var err);
        Assert.Contains("Erwartet werden 5 Felder", d.ErrorMessage(err!));
    });

    // ---- describer: every shipped locale ----------------------------------------------------

    public static IEnumerable<object[]> Locales => new[] { "en", "de", "es", "fr", "it", "pt", "nl", "pl", "ja", "zh", "ko", "ar", "ru", "tr", "fa" }
        .Select(l => new object[] { l });

    [Theory]
    [MemberData(nameof(Locales))]
    public void Every_locale_resolves_every_key_and_formats_cleanly(string locale)
    {
        var culture = CultureInfo.GetCultureInfo(locale);
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture;
            var d = Describer(locale);
            var texts = new List<string>();
            foreach (var expr in new[] { "* * * * *", "*/15 * * * *", "5 * * * *", "0 9 * * 1-5", "30 8,17 * * *", "0 0 1 JAN,MAR *", "0 0 1 * 1", "0 9-17 * * *", "0 */2 * * *", "0 0 1 * 5-7", "* */1 * * *" })
            {
                var e = Parse(expr);
                texts.Add(d.Summary(e));
                texts.AddRange(e.Fields.Select(d.DescribeField));
            }
            foreach (var kind in Enum.GetValues<CronFieldKind>()) texts.Add(d.FieldName(kind));
            foreach (var text in new[] { "", "* *", "99 * * * *", "x * * * *" })
            {
                CronExpression.TryParse(text, out _, out var err);
                texts.Add(d.ErrorMessage(err!));
            }

            Assert.All(texts, t =>
            {
                Assert.False(string.IsNullOrWhiteSpace(t));
                Assert.DoesNotContain("CronSchedule.", t);   // a raw key means the translation is missing
                Assert.DoesNotContain("{", t);               // a raw placeholder means a bad format string
                Assert.DoesNotContain("}", t);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
        }
    }
}
