using System.Globalization;
using Lumeo.Services.Localization;

namespace Lumeo;

/// <summary>
/// Turns a parsed <see cref="CronExpression"/> into localised plain-language text. Every phrase comes from the
/// <c>CronSchedule.*</c> localisation keys; dates, times, month and weekday names come from the supplied culture.
/// The phrase patterns avoid number agreement ("in steps of 15") so they stay correct in languages with
/// several plural forms.
/// </summary>
internal sealed class CronDescriber
{
    private readonly ILumeoLocalizer _l;
    private readonly CultureInfo _culture;

    public CronDescriber(ILumeoLocalizer localizer, CultureInfo culture)
    {
        _l = localizer;
        _culture = culture;
    }

    private static string FieldKey(CronFieldKind kind) => kind switch
    {
        CronFieldKind.Minute => "Minute",
        CronFieldKind.Hour => "Hour",
        CronFieldKind.DayOfMonth => "DayOfMonth",
        CronFieldKind.Month => "Month",
        _ => "DayOfWeek",
    };

    /// <summary>The localised field name ("Minute", "Day of week", ...).</summary>
    public string FieldName(CronFieldKind kind) => _l["CronSchedule.Field." + FieldKey(kind)];

    /// <summary>The localised message for a parse failure.</summary>
    public string ErrorMessage(CronParseError error) => error.Kind switch
    {
        CronParseErrorKind.Empty => _l["CronSchedule.Error.Empty"],
        CronParseErrorKind.FieldCount => _l["CronSchedule.Error.FieldCount", error.FieldCount.ToString(_culture)],
        CronParseErrorKind.OutOfRange when error.Field is { } f =>
            _l["CronSchedule.Error.Range", FieldName(f), error.Token ?? "", error.Min.ToString(_culture), error.Max.ToString(_culture)],
        _ when error.Field is { } f2 => _l["CronSchedule.Error.Syntax", FieldName(f2), error.Token ?? ""],
        _ => _l["CronSchedule.Error.TooLong"],
    };

    /// <summary>The meaning of one field, for example "at minute 0 and 30" or "on Monday through Friday".</summary>
    public string DescribeField(CronField field)
    {
        var key = FieldKey(field.Kind);

        if (IsAny(field))
            return _l["CronSchedule.Any." + key];

        var hasStep = field.Items.Any(i => i.Kind == CronItemKind.Step);
        var parts = field.Items.Select(i => FormatItem(field, i)).ToList();
        var joined = JoinList(parts);
        return hasStep ? joined : _l["CronSchedule.On." + key, joined];
    }

    /// <summary>One sentence describing the whole schedule.</summary>
    public string Summary(CronExpression expr)
    {
        var dateAny = IsAny(expr.DayOfMonth) && IsAny(expr.Month) && IsAny(expr.DayOfWeek);

        string time;
        var timeAlreadyImpliesDaily = false;

        var minutes = SingleValues(expr.Minute);
        var hours = SingleValues(expr.Hour);
        var hourAny = IsAny(expr.Hour);
        var minuteAny = IsAny(expr.Minute);

        if (minutes is not null && hours is not null && minutes.Count * hours.Count <= 8)
        {
            var times = new List<string>();
            foreach (var h in hours)
                foreach (var m in minutes)
                    times.Add(new DateTime(2000, 1, 1, h, m, 0).ToString("t", _culture));
            time = _l["CronSchedule.Summary.AtTimes", JoinList(times)];
        }
        else if (minuteAny && hourAny)
        {
            time = _l["CronSchedule.Summary.EveryMinute"];
            timeAlreadyImpliesDaily = true;
        }
        else if (hourAny && expr.Minute.Items is [{ Kind: CronItemKind.Step, Start: 0, End: 59, Step: > 1 } stepItem])
        {
            time = _l["CronSchedule.Summary.EveryNMinutes", stepItem.Step.ToString(_culture)];
            timeAlreadyImpliesDaily = true;
        }
        else if (hourAny && minutes is not null)
        {
            time = _l["CronSchedule.Summary.HourlyAtMinute", JoinList(minutes.Select(m => m.ToString(_culture)).ToList())];
            timeAlreadyImpliesDaily = true;
        }
        else
        {
            time = _l["CronSchedule.Join", DescribeField(expr.Minute), DescribeField(expr.Hour)];
        }

        var datePart = DatePart(expr);

        string text;
        if (dateAny)
            text = timeAlreadyImpliesDaily ? time : _l["CronSchedule.Join", time, _l["CronSchedule.Summary.EveryDay"]];
        else
            text = _l["CronSchedule.Join", time, datePart];

        text = _l["CronSchedule.Sentence", text];
        return Capitalise(text);
    }

    private string DatePart(CronExpression expr)
    {
        var domAny = IsAny(expr.DayOfMonth);
        var monthAny = IsAny(expr.Month);
        var dowAny = IsAny(expr.DayOfWeek);

        var parts = new List<string>();
        if (!domAny && !dowAny && expr.UsesDayOr)
            parts.Add(_l["CronSchedule.Or", DescribeField(expr.DayOfMonth), DescribeField(expr.DayOfWeek)]);
        else
        {
            if (!domAny) parts.Add(DescribeField(expr.DayOfMonth));
            if (!dowAny) parts.Add(DescribeField(expr.DayOfWeek));
        }
        if (!monthAny) parts.Add(DescribeField(expr.Month));

        if (parts.Count == 0) return _l["CronSchedule.Summary.EveryDay"];
        var result = parts[0];
        for (var i = 1; i < parts.Count; i++)
            result = _l["CronSchedule.Join", result, parts[i]];
        return result;
    }

    /// <summary>True when the field selects every value: a <c>*</c> item, or a step of 1 over the whole range.</summary>
    private static bool IsAny(CronField field) => field.Items.Any(i =>
        i.Kind == CronItemKind.Any
        || (i.Kind == CronItemKind.Step && i.Step == 1 && i.Start == field.Min && i.End == field.Max));

    /// <summary>The selected values when every item of the field is a plain value, otherwise null.</summary>
    private static List<int>? SingleValues(CronField field)
    {
        if (field.Items.Any(i => i.Kind != CronItemKind.Value)) return null;
        return field.Values.Distinct().OrderBy(v => v).ToList();
    }

    private string FormatItem(CronField field, CronItem item) => item.Kind switch
    {
        CronItemKind.Range => _l["CronSchedule.Range", FormatValue(field.Kind, item.Start), FormatValue(field.Kind, item.End)],
        CronItemKind.Step => _l["CronSchedule.Step", item.Step.ToString(_culture), FormatValue(field.Kind, item.Start), FormatValue(field.Kind, item.End)],
        _ => FormatValue(field.Kind, item.Start),
    };

    private string FormatValue(CronFieldKind kind, int value) => kind switch
    {
        CronFieldKind.Month => _culture.DateTimeFormat.GetMonthName(Math.Clamp(value, 1, 12)),
        CronFieldKind.DayOfWeek => _culture.DateTimeFormat.GetDayName((DayOfWeek)(value % 7)),
        _ => value.ToString(_culture),
    };

    private string JoinList(IReadOnlyList<string> parts)
    {
        if (parts.Count == 0) return string.Empty;
        if (parts.Count == 1) return parts[0];
        var head = string.Join(_l["CronSchedule.Sep"], parts.Take(parts.Count - 1));
        return _l["CronSchedule.And", head, parts[^1]];
    }

    private string Capitalise(string text)
    {
        if (text.Length == 0) return text;
        return char.ToUpper(text[0], _culture) + text.Substring(1);
    }
}
