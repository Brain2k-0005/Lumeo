using System.Collections.ObjectModel;

namespace Lumeo;

/// <summary>The five fields of a standard cron expression, in the order they are written.</summary>
public enum CronFieldKind
{
    /// <summary>Minute of the hour, 0-59.</summary>
    Minute,
    /// <summary>Hour of the day, 0-23.</summary>
    Hour,
    /// <summary>Day of the month, 1-31.</summary>
    DayOfMonth,
    /// <summary>Month of the year, 1-12 (or JAN-DEC).</summary>
    Month,
    /// <summary>Day of the week, 0-6 with 0 = Sunday (7 is also accepted for Sunday), or SUN-SAT.</summary>
    DayOfWeek,
}

/// <summary>Why <see cref="CronExpression.TryParse(string?, out CronExpression?, out CronParseError?)"/> rejected an expression.</summary>
public enum CronParseErrorKind
{
    /// <summary>The expression is null, empty or whitespace.</summary>
    Empty,
    /// <summary>The expression does not have exactly five whitespace separated fields.</summary>
    FieldCount,
    /// <summary>A token in a field is not valid cron syntax.</summary>
    Syntax,
    /// <summary>A number in a field is outside the allowed range of that field.</summary>
    OutOfRange,
}

/// <summary>
/// Structured description of a cron parse failure, so a UI can localise the message
/// instead of relying on an English string.
/// </summary>
/// <param name="Kind">What went wrong.</param>
/// <param name="Field">The field that contains the problem (null for <see cref="CronParseErrorKind.Empty"/> and <see cref="CronParseErrorKind.FieldCount"/>).</param>
/// <param name="Token">The offending token as written (null when it does not apply).</param>
/// <param name="Min">The lowest allowed value of the field (0 when it does not apply).</param>
/// <param name="Max">The highest allowed value of the field (0 when it does not apply).</param>
/// <param name="FieldCount">The number of fields found (only meaningful for <see cref="CronParseErrorKind.FieldCount"/>).</param>
public sealed record CronParseError(CronParseErrorKind Kind, CronFieldKind? Field = null, string? Token = null, int Min = 0, int Max = 0, int FieldCount = 0)
{
    /// <summary>A short English description, for logs. UI components localise from the structured values instead.</summary>
    public string Message => Kind switch
    {
        CronParseErrorKind.Empty => "The cron expression is empty.",
        CronParseErrorKind.FieldCount => $"Expected 5 fields but found {FieldCount}.",
        CronParseErrorKind.OutOfRange => $"'{Token}' is outside {Min}-{Max} in the {Field} field.",
        _ => $"Invalid syntax '{Token}' in the {Field} field.",
    };
}

/// <summary>The shape of one comma separated item inside a cron field.</summary>
public enum CronItemKind
{
    /// <summary><c>*</c>: every value.</summary>
    Any,
    /// <summary>A single value such as <c>5</c> or <c>MON</c>.</summary>
    Value,
    /// <summary>A range such as <c>1-5</c> or <c>MON-FRI</c>.</summary>
    Range,
    /// <summary>A stepped item such as <c>*/15</c>, <c>1-10/2</c> or <c>5/10</c>.</summary>
    Step,
}

/// <summary>One comma separated item of a cron field, with its bounds already resolved to numbers.</summary>
/// <param name="Kind">The item shape.</param>
/// <param name="Start">First value (the field minimum for <see cref="CronItemKind.Any"/>).</param>
/// <param name="End">Last value (the field maximum for <see cref="CronItemKind.Any"/>; equals <paramref name="Start"/> for a single value).</param>
/// <param name="Step">Step size for <see cref="CronItemKind.Step"/>, otherwise 1.</param>
public sealed record CronItem(CronItemKind Kind, int Start, int End, int Step = 1);

/// <summary>One parsed field of a <see cref="CronExpression"/>.</summary>
public sealed class CronField
{
    private readonly bool[] _allowed;

    internal CronField(CronFieldKind kind, string token, int min, int max, IReadOnlyList<CronItem> items, bool[] allowed, bool startsWithStar)
    {
        Kind = kind;
        Token = token;
        Min = min;
        Max = max;
        Items = items;
        _allowed = allowed;
        StartsWithStar = startsWithStar;
    }

    /// <summary>Which field this is.</summary>
    public CronFieldKind Kind { get; }

    /// <summary>The raw token as written in the expression, for example <c>*/15</c>.</summary>
    public string Token { get; }

    /// <summary>Lowest allowed value.</summary>
    public int Min { get; }

    /// <summary>Highest allowed value (6 for day of week; 7 is folded onto 0).</summary>
    public int Max { get; }

    /// <summary>The comma separated items of the field, in written order.</summary>
    public IReadOnlyList<CronItem> Items { get; }

    /// <summary>True when the token starts with <c>*</c> (this is what standard cron uses to decide day-of-month / day-of-week OR semantics).</summary>
    public bool StartsWithStar { get; }

    /// <summary>True when every allowed value is selected.</summary>
    public bool MatchesEverything
    {
        get
        {
            for (var v = Min; v <= Max; v++)
                if (!_allowed[v]) return false;
            return true;
        }
    }

    /// <summary>Whether <paramref name="value"/> is selected by this field.</summary>
    public bool Contains(int value) => value >= Min && value <= Max && _allowed[value];

    /// <summary>All selected values in ascending order.</summary>
    public IReadOnlyList<int> Values
    {
        get
        {
            var list = new List<int>();
            for (var v = Min; v <= Max; v++)
                if (_allowed[v]) list.Add(v);
            return new ReadOnlyCollection<int>(list);
        }
    }
}

/// <summary>
/// A parsed standard 5-field cron expression (<c>minute hour day-of-month month day-of-week</c>).
/// Supports <c>*</c>, lists, ranges, steps (<c>*/15</c>, <c>1-5/2</c>), month and weekday names
/// (<c>JAN</c>, <c>MON</c>), and <c>0</c> or <c>7</c> for Sunday. When both day-of-month and
/// day-of-week are restricted the usual cron OR rule applies (a day matches when either field
/// matches). All calculations use the clock reading and offset of the <see cref="DateTimeOffset"/>
/// you pass in, so there is no time-zone or daylight-saving lookup: the results are deterministic.
/// </summary>
public sealed class CronExpression
{
    /// <summary>The largest number of occurrences <see cref="GetNextOccurrences"/> will ever return.</summary>
    public const int MaxOccurrences = 1000;

    /// <summary>How many calendar years ahead a search for the next occurrence looks before it gives up.</summary>
    public const int SearchHorizonYears = 10;

    private const int MaxExpressionLength = 512;

    private static readonly string[] MonthNames =
        { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

    private static readonly string[] DayNames =
        { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };

    private CronExpression(string text, CronField minute, CronField hour, CronField dayOfMonth, CronField month, CronField dayOfWeek)
    {
        Text = text;
        Minute = minute;
        Hour = hour;
        DayOfMonth = dayOfMonth;
        Month = month;
        DayOfWeek = dayOfWeek;
        Fields = new ReadOnlyCollection<CronField>(new[] { minute, hour, dayOfMonth, month, dayOfWeek });
    }

    /// <summary>The normalised expression (fields separated by a single space).</summary>
    public string Text { get; }

    /// <summary>The minute field.</summary>
    public CronField Minute { get; }

    /// <summary>The hour field.</summary>
    public CronField Hour { get; }

    /// <summary>The day-of-month field.</summary>
    public CronField DayOfMonth { get; }

    /// <summary>The month field.</summary>
    public CronField Month { get; }

    /// <summary>The day-of-week field.</summary>
    public CronField DayOfWeek { get; }

    /// <summary>The five fields in written order.</summary>
    public IReadOnlyList<CronField> Fields { get; }

    /// <summary>True when day-of-month and day-of-week are both restricted, so a day matches when either one matches.</summary>
    public bool UsesDayOr => !DayOfMonth.StartsWithStar && !DayOfWeek.StartsWithStar;

    /// <summary>Tries to parse a 5-field cron expression. Never throws.</summary>
    /// <param name="expression">The expression, e.g. <c>0 9 * * MON-FRI</c>.</param>
    /// <param name="result">The parsed expression when the method returns true.</param>
    /// <param name="error">The failure description when the method returns false.</param>
    public static bool TryParse(string? expression, out CronExpression? result, out CronParseError? error)
    {
        result = null;
        error = null;

        if (string.IsNullOrWhiteSpace(expression))
        {
            error = new CronParseError(CronParseErrorKind.Empty);
            return false;
        }

        if (expression.Length > MaxExpressionLength)
        {
            error = new CronParseError(CronParseErrorKind.Syntax, null, expression.Substring(0, 32) + "…");
            return false;
        }

        var parts = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
        {
            error = new CronParseError(CronParseErrorKind.FieldCount, FieldCount: parts.Length);
            return false;
        }

        if (!TryParseField(CronFieldKind.Minute, parts[0], 0, 59, null, out var minute, out error)) return false;
        if (!TryParseField(CronFieldKind.Hour, parts[1], 0, 23, null, out var hour, out error)) return false;
        if (!TryParseField(CronFieldKind.DayOfMonth, parts[2], 1, 31, null, out var dom, out error)) return false;
        if (!TryParseField(CronFieldKind.Month, parts[3], 1, 12, MonthNames, out var month, out error)) return false;
        if (!TryParseField(CronFieldKind.DayOfWeek, parts[4], 0, 7, DayNames, out var dow, out error)) return false;

        result = new CronExpression(string.Join(' ', parts), minute!, hour!, dom!, month!, dow!);
        return true;
    }

    /// <summary>Convenience overload of <see cref="TryParse(string?, out CronExpression?, out CronParseError?)"/> without the error.</summary>
    public static bool TryParse(string? expression, out CronExpression? result)
        => TryParse(expression, out result, out _);

    /// <summary>Whether the clock reading of <paramref name="moment"/> (to the minute) is selected by this expression.</summary>
    public bool Matches(DateTimeOffset moment)
    {
        var t = moment.DateTime;
        return Minute.Contains(t.Minute)
            && Hour.Contains(t.Hour)
            && Month.Contains(t.Month)
            && DayMatches(t.Year, t.Month, t.Day);
    }

    /// <summary>
    /// The first minute strictly after <paramref name="after"/> (in the clock and offset of <paramref name="after"/>)
    /// that this expression selects, or null when none exists within <see cref="SearchHorizonYears"/> years
    /// (for example <c>0 0 31 2 *</c>).
    /// </summary>
    public DateTimeOffset? GetNextOccurrence(DateTimeOffset after)
    {
        var offset = after.Offset;
        var local = after.DateTime;
        var lastYear = local.Year + SearchHorizonYears;

        try
        {
            // Start at the next whole minute.
            var t = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified).AddMinutes(1);

            while (t.Year <= lastYear)
            {
                if (!Month.Contains(t.Month))
                {
                    t = new DateTime(t.Year, t.Month, 1, 0, 0, 0, DateTimeKind.Unspecified).AddMonths(1);
                    continue;
                }
                if (!DayMatches(t.Year, t.Month, t.Day))
                {
                    t = new DateTime(t.Year, t.Month, t.Day, 0, 0, 0, DateTimeKind.Unspecified).AddDays(1);
                    continue;
                }
                if (!Hour.Contains(t.Hour))
                {
                    t = new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0, DateTimeKind.Unspecified).AddHours(1);
                    continue;
                }
                if (!Minute.Contains(t.Minute))
                {
                    t = t.AddMinutes(1);
                    continue;
                }
                return new DateTimeOffset(t, offset);
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // Walked past the end of the representable range: nothing further exists.
        }
        return null;
    }

    /// <summary>
    /// Up to <paramref name="count"/> upcoming occurrences strictly after <paramref name="after"/>, in ascending order.
    /// <paramref name="count"/> is clamped to 0..<see cref="MaxOccurrences"/>; the list is shorter when no further
    /// occurrence exists within the search horizon.
    /// </summary>
    public IReadOnlyList<DateTimeOffset> GetNextOccurrences(DateTimeOffset after, int count)
    {
        count = Math.Clamp(count, 0, MaxOccurrences);
        var list = new List<DateTimeOffset>(Math.Min(count, 64));
        var cursor = after;
        for (var i = 0; i < count; i++)
        {
            var next = GetNextOccurrence(cursor);
            if (next is null) break;
            list.Add(next.Value);
            cursor = next.Value;
        }
        return list;
    }

    private bool DayMatches(int year, int month, int day)
    {
        var domOk = DayOfMonth.Contains(day);
        var dowOk = DayOfWeek.Contains((int)new DateTime(year, month, day).DayOfWeek);
        return UsesDayOr ? domOk || dowOk : domOk && dowOk;
    }

    // ---- parsing -------------------------------------------------------------------------

    private static bool TryParseField(CronFieldKind kind, string token, int min, int max, string[]? names, out CronField? field, out CronParseError? error)
    {
        field = null;
        error = null;

        // Day of week accepts 7 (Sunday); everything is folded into 0..6 for storage.
        var storeMax = kind == CronFieldKind.DayOfWeek ? 6 : max;
        var allowed = new bool[storeMax + 1];
        var items = new List<CronItem>();
        var namesBase = kind == CronFieldKind.Month ? 1 : 0;

        foreach (var raw in token.Split(','))
        {
            if (raw.Length == 0)
            {
                error = new CronParseError(CronParseErrorKind.Syntax, kind, token);
                return false;
            }

            var step = 1;
            var hasStep = false;
            var rangePart = raw;
            var slash = raw.IndexOf('/');
            if (slash >= 0)
            {
                rangePart = raw.Substring(0, slash);
                var stepText = raw.Substring(slash + 1);
                if (!TryNumber(stepText, null, 0, out step))
                {
                    error = new CronParseError(CronParseErrorKind.Syntax, kind, raw);
                    return false;
                }
                hasStep = true;
                var span = max - min + 1;
                if (step < 1 || step > span)
                {
                    error = new CronParseError(CronParseErrorKind.OutOfRange, kind, raw, 1, span);
                    return false;
                }
            }

            int lo, hi;
            var isAny = false;
            var isRange = false;
            if (rangePart == "*")
            {
                lo = min;
                hi = max;
                isAny = true;
            }
            else
            {
                var dash = rangePart.IndexOf('-');
                if (dash < 0)
                {
                    if (!TryNumber(rangePart, names, namesBase, out lo))
                    {
                        error = new CronParseError(CronParseErrorKind.Syntax, kind, raw);
                        return false;
                    }
                    hi = hasStep ? max : lo; // "5/10" means "5-max/10"
                }
                else
                {
                    if (dash == 0 || dash == rangePart.Length - 1
                        || !TryNumber(rangePart.Substring(0, dash), names, namesBase, out lo)
                        || !TryNumber(rangePart.Substring(dash + 1), names, namesBase, out hi))
                    {
                        error = new CronParseError(CronParseErrorKind.Syntax, kind, raw);
                        return false;
                    }
                    isRange = true;
                }

                if (lo < min || lo > max || hi < min || hi > max)
                {
                    error = new CronParseError(CronParseErrorKind.OutOfRange, kind, raw, min, max);
                    return false;
                }
                if (lo > hi)
                {
                    // Descending ranges are not standard cron.
                    error = new CronParseError(CronParseErrorKind.Syntax, kind, raw);
                    return false;
                }
            }

            for (var v = lo; v <= hi; v += hasStep ? step : 1)
            {
                var stored = kind == CronFieldKind.DayOfWeek && v == 7 ? 0 : v;
                allowed[stored] = true;
            }

            var itemKind = hasStep ? CronItemKind.Step : isAny ? CronItemKind.Any : isRange ? CronItemKind.Range : CronItemKind.Value;
            items.Add(new CronItem(itemKind, lo, hi, hasStep ? step : 1));
        }

        // Normalise a day-of-week 7 inside items so consumers only ever see 0..6 (7 becomes 0;
        // a range that ended on 7 keeps its end on 7 -> expressed as 6 plus a separate Sunday).
        if (kind == CronFieldKind.DayOfWeek)
            items = NormaliseWeekdayItems(items);

        field = new CronField(kind, token, kind == CronFieldKind.DayOfWeek ? 0 : min, storeMax, items, allowed, token.StartsWith('*'));
        error = null;
        return true;
    }

    private static List<CronItem> NormaliseWeekdayItems(List<CronItem> items)
    {
        var result = new List<CronItem>(items.Count + 1);
        foreach (var item in items)
        {
            switch (item.Kind)
            {
                case CronItemKind.Any:
                    result.Add(new CronItem(CronItemKind.Any, 0, 6));
                    break;
                case CronItemKind.Value:
                    result.Add(new CronItem(CronItemKind.Value, item.Start % 7, item.Start % 7));
                    break;
                case CronItemKind.Range when item.End == 7:
                    if (item.Start == 7)
                        result.Add(new CronItem(CronItemKind.Value, 0, 0));
                    else if (item.Start == 0)
                        result.Add(new CronItem(CronItemKind.Range, 0, 6));
                    else
                    {
                        // e.g. 5-7 = Fri, Sat, Sun
                        result.Add(new CronItem(item.Start == 6 ? CronItemKind.Value : CronItemKind.Range, item.Start, 6));
                        result.Add(new CronItem(CronItemKind.Value, 0, 0));
                    }
                    break;
                case CronItemKind.Step:
                    // A step ending on 7 also selects Sunday when the sequence lands exactly on 7.
                    if (item.Start == 7)
                    {
                        result.Add(new CronItem(CronItemKind.Value, 0, 0));
                        break;
                    }
                    result.Add(new CronItem(CronItemKind.Step, item.Start, Math.Min(item.End, 6), item.Step));
                    if (item.End == 7 && (7 - item.Start) % item.Step == 0)
                        result.Add(new CronItem(CronItemKind.Value, 0, 0));
                    break;
                default:
                    result.Add(item);
                    break;
            }
        }
        return result;
    }

    private static bool TryNumber(string text, string[]? names, int namesBase, out int value)
    {
        value = 0;
        if (text.Length == 0) return false;

        if (char.IsAsciiDigit(text[0]))
        {
            if (text.Length > 4) return false;
            foreach (var c in text)
                if (!char.IsAsciiDigit(c)) return false;
            value = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }

        if (names is null || text.Length != 3) return false;
        for (var i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], text, StringComparison.OrdinalIgnoreCase))
            {
                value = i + namesBase;
                return true;
            }
        }
        return false;
    }
}
