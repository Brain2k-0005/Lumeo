using Xunit;

namespace Lumeo.Tests.Components.CronSchedule;

public class CronExpressionTests
{
    // Wednesday 15 January 2025, 10:30, UTC+2. The offset is used as-is (no zone / DST lookup).
    private static readonly DateTimeOffset Ref = new(2025, 1, 15, 10, 30, 0, TimeSpan.FromHours(2));

    private static CronExpression Parse(string text)
    {
        Assert.True(CronExpression.TryParse(text, out var expr, out var error), error?.Message);
        Assert.NotNull(expr);
        return expr!;
    }

    private static DateTimeOffset At(int y, int mo, int d, int h, int mi)
        => new(y, mo, d, h, mi, 0, TimeSpan.FromHours(2));

    // ---- parsing: valid -------------------------------------------------------------------

    [Theory]
    [InlineData("* * * * *")]
    [InlineData("0 9 * * 1-5")]
    [InlineData("*/15 * * * *")]
    [InlineData("0,30 8-18/2 * * MON-FRI")]
    [InlineData("0 0 1 JAN,JUL *")]
    [InlineData("0 0 * * 7")]
    [InlineData("59 23 31 12 6")]
    [InlineData("  5   4 \t * *  sun  ")]
    [InlineData("5/10 * * * *")]
    public void Valid_expressions_parse(string text)
    {
        Assert.True(CronExpression.TryParse(text, out var expr, out var error));
        Assert.NotNull(expr);
        Assert.Null(error);
    }

    [Fact]
    public void Text_is_normalised_to_single_spaces()
    {
        Assert.Equal("5 4 * * sun", Parse("  5   4 \t * *  sun  ").Text);
    }

    [Fact]
    public void Fields_expose_raw_tokens_in_order()
    {
        var e = Parse("*/15 8-18 1,15 JAN-MAR 1-5");
        Assert.Equal(new[] { "*/15", "8-18", "1,15", "JAN-MAR", "1-5" }, e.Fields.Select(f => f.Token));
        Assert.Equal(new[] { CronFieldKind.Minute, CronFieldKind.Hour, CronFieldKind.DayOfMonth, CronFieldKind.Month, CronFieldKind.DayOfWeek },
            e.Fields.Select(f => f.Kind));
    }

    [Fact]
    public void Star_step_selects_every_nth_value()
    {
        Assert.Equal(new[] { 0, 15, 30, 45 }, Parse("*/15 * * * *").Minute.Values);
        Assert.Equal(new[] { 0, 5, 10, 15, 20 }, Parse("* */5 * * *").Hour.Values);
    }

    [Fact]
    public void Range_with_step_and_list_combine()
    {
        Assert.Equal(new[] { 1, 4, 7, 10 }, Parse("1-10/3 * * * *").Minute.Values);
        Assert.Equal(new[] { 5, 25, 45 }, Parse("5/20 * * * *").Minute.Values);
        Assert.Equal(new[] { 0, 30 }, Parse("0,30 * * * *").Minute.Values);
        Assert.Equal(new[] { 0, 2, 4, 30 }, Parse("0-4/2,30 * * * *").Minute.Values);
    }

    [Fact]
    public void Month_and_weekday_names_are_case_insensitive()
    {
        Assert.Equal(new[] { 1, 7 }, Parse("0 0 1 jan,JUL *").Month.Values);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Parse("0 0 * * Mon-fri").DayOfWeek.Values);
        Assert.Equal(new[] { 0 }, Parse("0 0 * * SUN").DayOfWeek.Values);
        Assert.Equal(new[] { 6 }, Parse("0 0 * * sat").DayOfWeek.Values);
    }

    [Theory]
    [InlineData("0 0 * * 0")]
    [InlineData("0 0 * * 7")]
    [InlineData("0 0 * * SUN")]
    public void Zero_and_seven_both_mean_sunday(string text)
    {
        Assert.Equal(new[] { 0 }, Parse(text).DayOfWeek.Values);
        Assert.Equal(DayOfWeek.Sunday, Parse(text).GetNextOccurrence(Ref)!.Value.DayOfWeek);
    }

    [Fact]
    public void Weekday_range_ending_on_seven_includes_sunday()
    {
        var e = Parse("0 0 * * 5-7");
        Assert.Equal(new[] { 0, 5, 6 }, e.DayOfWeek.Values);
        // Items are normalised to 0..6: Friday-Saturday plus Sunday.
        Assert.Contains(e.DayOfWeek.Items, i => i is { Kind: CronItemKind.Value, Start: 0 });
        Assert.All(e.DayOfWeek.Items, i => Assert.InRange(i.End, 0, 6));
    }

    [Fact]
    public void Weekday_star_is_normalised_to_zero_through_six()
    {
        var item = Assert.Single(Parse("0 0 * * *").DayOfWeek.Items);
        Assert.Equal(CronItemKind.Any, item.Kind);
        Assert.Equal(0, item.Start);
        Assert.Equal(6, item.End);
        Assert.True(Parse("0 0 * * *").DayOfWeek.MatchesEverything);
    }

    [Fact]
    public void Items_describe_how_the_token_was_written()
    {
        var items = Parse("1,5-8,*/20,10/5 * * * *").Minute.Items;
        Assert.Equal(CronItemKind.Value, items[0].Kind);
        Assert.Equal(CronItemKind.Range, items[1].Kind);
        Assert.Equal((5, 8), (items[1].Start, items[1].End));
        Assert.Equal(CronItemKind.Step, items[2].Kind);
        Assert.Equal((0, 59, 20), (items[2].Start, items[2].End, items[2].Step));
        Assert.Equal(CronItemKind.Step, items[3].Kind);
        Assert.Equal((10, 59, 5), (items[3].Start, items[3].End, items[3].Step));
    }

    [Fact]
    public void UsesDayOr_only_when_both_day_fields_are_restricted()
    {
        Assert.False(Parse("0 0 * * 1").UsesDayOr);
        Assert.False(Parse("0 0 1 * *").UsesDayOr);
        Assert.False(Parse("0 0 * * *").UsesDayOr);
        Assert.False(Parse("0 0 */2 * 1").UsesDayOr);     // a leading star keeps AND semantics, like Vixie cron
        Assert.True(Parse("0 0 1 * 1").UsesDayOr);
    }

    // ---- parsing: invalid -----------------------------------------------------------------

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void Empty_input_reports_Empty(string? text)
    {
        Assert.False(CronExpression.TryParse(text, out var expr, out var error));
        Assert.Null(expr);
        Assert.Equal(CronParseErrorKind.Empty, error!.Kind);
    }

    [Theory]
    [InlineData("* * * *", 4)]
    [InlineData("* * * * * *", 6)]
    [InlineData("*", 1)]
    [InlineData("@daily", 1)]
    public void Wrong_field_count_reports_FieldCount(string text, int found)
    {
        Assert.False(CronExpression.TryParse(text, out _, out var error));
        Assert.Equal(CronParseErrorKind.FieldCount, error!.Kind);
        Assert.Equal(found, error.FieldCount);
    }

    [Theory]
    [InlineData("60 * * * *", CronFieldKind.Minute, "60", 0, 59)]
    [InlineData("* 24 * * *", CronFieldKind.Hour, "24", 0, 23)]
    [InlineData("* * 0 * *", CronFieldKind.DayOfMonth, "0", 1, 31)]
    [InlineData("* * 32 * *", CronFieldKind.DayOfMonth, "32", 1, 31)]
    [InlineData("* * * 0 *", CronFieldKind.Month, "0", 1, 12)]
    [InlineData("* * * 13 *", CronFieldKind.Month, "13", 1, 12)]
    [InlineData("* * * * 8", CronFieldKind.DayOfWeek, "8", 0, 7)]
    [InlineData("1-70 * * * *", CronFieldKind.Minute, "1-70", 0, 59)]
    [InlineData("*/61 * * * *", CronFieldKind.Minute, "*/61", 1, 60)]
    [InlineData("*/0 * * * *", CronFieldKind.Minute, "*/0", 1, 60)]
    public void Out_of_range_values_report_the_field_and_bounds(string text, CronFieldKind field, string token, int min, int max)
    {
        Assert.False(CronExpression.TryParse(text, out var expr, out var error));
        Assert.Null(expr);
        Assert.Equal(CronParseErrorKind.OutOfRange, error!.Kind);
        Assert.Equal(field, error.Field);
        Assert.Equal(token, error.Token);
        Assert.Equal(min, error.Min);
        Assert.Equal(max, error.Max);
    }

    [Theory]
    [InlineData("a * * * *", CronFieldKind.Minute)]
    [InlineData("5-1 * * * *", CronFieldKind.Minute)]       // descending ranges are not standard
    [InlineData("1- * * * *", CronFieldKind.Minute)]
    [InlineData("-5 * * * *", CronFieldKind.Minute)]
    [InlineData("1-2-3 * * * *", CronFieldKind.Minute)]
    [InlineData("1,,2 * * * *", CronFieldKind.Minute)]
    [InlineData(",1 * * * *", CronFieldKind.Minute)]
    [InlineData("1, * * * *", CronFieldKind.Minute)]
    [InlineData("*/ * * * *", CronFieldKind.Minute)]
    [InlineData("*/x * * * *", CronFieldKind.Minute)]
    [InlineData("*/2/3 * * * *", CronFieldKind.Minute)]
    [InlineData("? * * * *", CronFieldKind.Minute)]
    [InlineData("MON * * * *", CronFieldKind.Minute)]       // names only exist in month / weekday
    [InlineData("* * * FOO *", CronFieldKind.Month)]
    [InlineData("* * * * FOO", CronFieldKind.DayOfWeek)]
    [InlineData("* * * MON *", CronFieldKind.Month)]        // weekday name in the month field
    [InlineData("* * * * JAN", CronFieldKind.DayOfWeek)]    // month name in the weekday field
    [InlineData("* * * JANUARY *", CronFieldKind.Month)]
    [InlineData("* * * * 1.5", CronFieldKind.DayOfWeek)]
    [InlineData("* * * * +1", CronFieldKind.DayOfWeek)]
    [InlineData("99999 * * * *", CronFieldKind.Minute)]
    [InlineData("* * L * *", CronFieldKind.DayOfMonth)]
    [InlineData("* * * * 5#2", CronFieldKind.DayOfWeek)]
    public void Malformed_tokens_report_Syntax_for_the_right_field(string text, CronFieldKind field)
    {
        Assert.False(CronExpression.TryParse(text, out var expr, out var error));
        Assert.Null(expr);
        Assert.Equal(CronParseErrorKind.Syntax, error!.Kind);
        Assert.Equal(field, error.Field);
    }

    [Fact]
    public void Very_long_input_is_rejected_without_exception()
    {
        var text = string.Join(' ', Enumerable.Repeat("*", 5)) + new string(' ', 600) + "x";
        Assert.False(CronExpression.TryParse(text, out _, out var error));
        Assert.Equal(CronParseErrorKind.Syntax, error!.Kind);
        Assert.Null(error.Field);
    }

    [Fact]
    public void Garbage_never_throws()
    {
        var rng = new Random(42);
        const string alphabet = "0123456789*/,-?LW#aA monMON  \té";
        for (var i = 0; i < 3000; i++)
        {
            var len = rng.Next(0, 40);
            var chars = new char[len];
            for (var c = 0; c < len; c++) chars[c] = alphabet[rng.Next(alphabet.Length)];
            var ex = Record.Exception(() => CronExpression.TryParse(new string(chars), out _, out _));
            Assert.Null(ex);
        }
    }

    [Fact]
    public void Error_message_is_never_empty()
    {
        foreach (var text in new[] { "", "* *", "99 * * * *", "x * * * *" })
        {
            CronExpression.TryParse(text, out _, out var error);
            Assert.False(string.IsNullOrWhiteSpace(error!.Message));
        }
    }

    // ---- next occurrences -----------------------------------------------------------------

    [Fact]
    public void Every_minute_returns_the_next_minute()
    {
        var withSeconds = new DateTimeOffset(2025, 1, 15, 10, 30, 42, TimeSpan.FromHours(2));
        Assert.Equal(At(2025, 1, 15, 10, 31), Parse("* * * * *").GetNextOccurrence(withSeconds));
    }

    [Fact]
    public void Next_occurrence_is_strictly_after_the_reference()
    {
        var e = Parse("30 10 * * *");
        Assert.Equal(At(2025, 1, 16, 10, 30), e.GetNextOccurrence(Ref));                       // Ref is exactly on a match
        Assert.Equal(At(2025, 1, 15, 10, 30), e.GetNextOccurrence(Ref.AddMinutes(-1)));
        Assert.Equal(At(2025, 1, 15, 10, 30), e.GetNextOccurrence(Ref.AddSeconds(-1)));
    }

    [Fact]
    public void Offset_of_the_reference_is_preserved()
    {
        var next = Parse("0 9 * * *").GetNextOccurrence(Ref)!.Value;
        Assert.Equal(TimeSpan.FromHours(2), next.Offset);
        Assert.Equal(9, next.Hour);

        var utc = new DateTimeOffset(2025, 1, 15, 10, 30, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, Parse("0 9 * * *").GetNextOccurrence(utc)!.Value.Offset);
    }

    [Fact]
    public void Weekday_range_skips_the_weekend()
    {
        var e = Parse("0 9 * * 1-5");
        var runs = e.GetNextOccurrences(At(2025, 1, 17, 10, 0), 3); // Friday after 09:00
        Assert.Equal(new[] { At(2025, 1, 20, 9, 0), At(2025, 1, 21, 9, 0), At(2025, 1, 22, 9, 0) }, runs);
        Assert.All(runs, r => Assert.NotEqual(DayOfWeek.Saturday, r.DayOfWeek));
    }

    [Fact]
    public void Weekday_names_match_numbers()
    {
        Assert.Equal(Parse("0 9 * * 1-5").GetNextOccurrences(Ref, 10), Parse("0 9 * * MON-FRI").GetNextOccurrences(Ref, 10));
    }

    [Fact]
    public void Step_minutes_roll_over_the_hour()
    {
        var runs = Parse("*/20 * * * *").GetNextOccurrences(At(2025, 1, 15, 10, 45), 3);
        Assert.Equal(new[] { At(2025, 1, 15, 11, 0), At(2025, 1, 15, 11, 20), At(2025, 1, 15, 11, 40) }, runs);
    }

    [Fact]
    public void List_of_hours_and_minutes_produces_the_cross_product_in_order()
    {
        var runs = Parse("0,30 8,20 * * *").GetNextOccurrences(At(2025, 1, 15, 7, 0), 5);
        Assert.Equal(new[]
        {
            At(2025, 1, 15, 8, 0), At(2025, 1, 15, 8, 30), At(2025, 1, 15, 20, 0), At(2025, 1, 15, 20, 30), At(2025, 1, 16, 8, 0),
        }, runs);
    }

    [Fact]
    public void Month_rollover_and_year_rollover()
    {
        Assert.Equal(At(2025, 2, 1, 0, 0), Parse("0 0 1 * *").GetNextOccurrence(Ref));
        Assert.Equal(At(2026, 1, 1, 0, 0), Parse("0 0 1 1 *").GetNextOccurrence(At(2025, 12, 31, 23, 59)));
        Assert.Equal(At(2026, 1, 1, 0, 0), Parse("* * * * *").GetNextOccurrence(At(2025, 12, 31, 23, 59)));
    }

    [Fact]
    public void Month_filter_skips_ahead_to_the_next_listed_month()
    {
        var runs = Parse("0 12 15 MAR,SEP *").GetNextOccurrences(Ref, 3);
        Assert.Equal(new[] { At(2025, 3, 15, 12, 0), At(2025, 9, 15, 12, 0), At(2026, 3, 15, 12, 0) }, runs);
    }

    [Fact]
    public void Day_31_skips_short_months()
    {
        var runs = Parse("0 0 31 * *").GetNextOccurrences(At(2025, 1, 31, 12, 0), 4);
        Assert.Equal(new[] { At(2025, 3, 31, 0, 0), At(2025, 5, 31, 0, 0), At(2025, 7, 31, 0, 0), At(2025, 8, 31, 0, 0) }, runs);
    }

    [Fact]
    public void Leap_day_waits_for_the_next_leap_year()
    {
        Assert.Equal(At(2028, 2, 29, 0, 0), Parse("0 0 29 2 *").GetNextOccurrence(Ref));
        // 2100 is not a leap year (century rule), so from 2097 the next 29 Feb is 2104 (within the horizon).
        Assert.Equal(At(2104, 2, 29, 0, 0), Parse("0 0 29 2 *").GetNextOccurrence(At(2097, 3, 1, 0, 0)));
    }

    [Fact]
    public void Impossible_date_returns_null_within_the_horizon()
    {
        Assert.Null(Parse("0 0 31 2 *").GetNextOccurrence(Ref));
        Assert.Null(Parse("0 0 30 2 *").GetNextOccurrence(Ref));
        Assert.Empty(Parse("0 0 31 2 *").GetNextOccurrences(Ref, 5));
    }

    [Fact]
    public void Day_of_month_and_weekday_use_OR_when_both_are_restricted()
    {
        // "the 1st of the month OR any Monday"
        var runs = Parse("0 0 1 * 1").GetNextOccurrences(Ref, 4);
        Assert.Equal(new[] { At(2025, 1, 20, 0, 0), At(2025, 1, 27, 0, 0), At(2025, 2, 1, 0, 0), At(2025, 2, 3, 0, 0) }, runs);
    }

    [Fact]
    public void Star_step_in_a_day_field_keeps_AND_semantics()
    {
        // */2 starts with a star, so weekday and day-of-month must both match: Mondays on an odd day.
        var runs = Parse("0 0 */2 * 1").GetNextOccurrences(Ref, 2);
        Assert.All(runs, r =>
        {
            Assert.Equal(DayOfWeek.Monday, r.DayOfWeek);
            Assert.Equal(1, r.Day % 2);
        });
        Assert.Equal(At(2025, 1, 27, 0, 0), runs[0]);
    }

    [Fact]
    public void Only_weekday_restricted_ignores_day_of_month()
    {
        var runs = Parse("0 0 * * 6").GetNextOccurrences(Ref, 3);
        Assert.Equal(new[] { At(2025, 1, 18, 0, 0), At(2025, 1, 25, 0, 0), At(2025, 2, 1, 0, 0) }, runs);
    }

    [Fact]
    public void Hourly_expression_on_minute_five()
    {
        var runs = Parse("5 * * * *").GetNextOccurrences(Ref, 3);
        Assert.Equal(new[] { At(2025, 1, 15, 11, 5), At(2025, 1, 15, 12, 5), At(2025, 1, 15, 13, 5) }, runs);
    }

    [Fact]
    public void Count_is_clamped()
    {
        var e = Parse("* * * * *");
        Assert.Empty(e.GetNextOccurrences(Ref, 0));
        Assert.Empty(e.GetNextOccurrences(Ref, -5));
        Assert.Equal(CronExpression.MaxOccurrences, e.GetNextOccurrences(Ref, int.MaxValue).Count);
        Assert.Single(e.GetNextOccurrences(Ref, 1));
    }

    [Fact]
    public void Occurrences_are_strictly_ascending_and_all_match()
    {
        var e = Parse("*/7 3-5 1,10,20 * *");
        var runs = e.GetNextOccurrences(Ref, 60);
        Assert.Equal(60, runs.Count);
        for (var i = 0; i < runs.Count; i++)
        {
            Assert.True(e.Matches(runs[i]));
            if (i > 0) Assert.True(runs[i] > runs[i - 1]);
        }
    }

    [Fact]
    public void Reference_near_the_end_of_the_calendar_does_not_throw()
    {
        var edge = new DateTimeOffset(9999, 12, 31, 23, 59, 0, TimeSpan.Zero);
        Assert.Null(Parse("* * * * *").GetNextOccurrence(edge));
        Assert.Empty(Parse("* * * * *").GetNextOccurrences(edge, 5));
        var early = new DateTimeOffset(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateTimeOffset(9999, 1, 1, 0, 1, 0, TimeSpan.Zero), Parse("* * * * *").GetNextOccurrence(early));
    }

    [Fact]
    public void Negative_and_positive_offsets_work_the_same()
    {
        var east = new DateTimeOffset(2025, 3, 30, 1, 59, 0, TimeSpan.FromHours(5.5));
        var west = new DateTimeOffset(2025, 3, 30, 1, 59, 0, TimeSpan.FromHours(-8));
        // The clock reading is used as-is: no daylight-saving or zone lookup, so a "skipped" 02:30 still occurs.
        Assert.Equal(2, Parse("30 2 * * *").GetNextOccurrence(east)!.Value.Hour);
        Assert.Equal(2, Parse("30 2 * * *").GetNextOccurrence(west)!.Value.Hour);
        Assert.Equal(TimeSpan.FromHours(-8), Parse("30 2 * * *").GetNextOccurrence(west)!.Value.Offset);
    }

    [Fact]
    public void Matches_checks_minute_hour_day_and_month()
    {
        var e = Parse("30 10 15 1 *");
        Assert.True(e.Matches(Ref));
        Assert.False(e.Matches(Ref.AddMinutes(1)));
        Assert.False(e.Matches(Ref.AddDays(1)));
        Assert.False(e.Matches(Ref.AddMonths(1)));
    }

    [Fact]
    public void Second_overload_without_error_works()
    {
        Assert.True(CronExpression.TryParse("* * * * *", out var ok));
        Assert.NotNull(ok);
        Assert.False(CronExpression.TryParse("nope", out var bad));
        Assert.Null(bad);
    }
}
