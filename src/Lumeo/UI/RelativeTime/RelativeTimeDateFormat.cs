using System.Globalization;
using System.Text;
using Lumeo.Internal;

namespace Lumeo;

/// <summary>
/// RelativeTime's date formatter. It lives with the component, not in Internal/, because it uses the
/// Calendar's CalendarSystemMath and Internal/ is vendored as runtime substrate by the CLI.
/// Formats a <see cref="DateTimeOffset"/> for a culture. Everything except Persian goes straight to
/// <see cref="DateTimeOffset.ToString(string, IFormatProvider)"/>, so it follows the culture's own
/// calendar and patterns. A Persian (<c>fa</c>) culture is rendered in the Jalali calendar with Persian
/// digits regardless of the platform's globalization data: a runtime without ICU data (for example
/// Blazor WebAssembly with invariant globalization) would otherwise silently fall back to Gregorian.
/// </summary>
internal static class RelativeTimeDateFormat
{
    public static string Format(DateTimeOffset value, string format, CultureInfo culture)
    {
        if (!CalendarSystemMath.IsPersianCulture(culture))
            return value.ToString(format, culture);

        // Culture-invariant machine formats are not calendar-dependent.
        if (format.Length == 1 && format[0] is 's' or 'o' or 'O' or 'r' or 'R' or 'u' or 'U')
            return value.ToString(format, CultureInfo.InvariantCulture);

        var pattern = format.Length == 1
            ? format[0] switch
            {
                'd' => "yyyy/MM/dd",
                'D' => "dddd d MMMM yyyy",
                'g' => "yyyy/MM/dd HH:mm",
                'G' => "yyyy/MM/dd HH:mm:ss",
                'f' => "dddd d MMMM yyyy HH:mm",
                'F' => "dddd d MMMM yyyy HH:mm:ss",
                't' => "HH:mm",
                'T' => "HH:mm:ss",
                'M' or 'm' => "d MMMM",
                'Y' or 'y' => "MMMM yyyy",
                _ => format,
            }
            : format;

        if (pattern.Length == 1)
            return LumeoTimeText.ToPersianDigits(value.ToString(pattern, culture));

        return LumeoTimeText.ToPersianDigits(FormatPattern(value, pattern, culture));
    }

    private static string FormatPattern(DateTimeOffset value, string pattern, CultureInfo culture)
    {
        var date = DateOnly.FromDateTime(value.DateTime);
        var sb = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            if (ch is '\'' or '"')
            {
                var close = pattern.IndexOf(ch, i + 1);
                if (close < 0) close = pattern.Length;
                sb.Append(pattern, i + 1, close - i - 1);
                i = close;
                continue;
            }
            if (ch == '\\' && i + 1 < pattern.Length)
            {
                sb.Append(pattern[++i]);
                continue;
            }
            if (!char.IsLetter(ch))
            {
                sb.Append(ch);
                continue;
            }

            var run = 1;
            while (i + run < pattern.Length && pattern[i + run] == ch) run++;
            i += run - 1;
            var token = new string(ch, run);

            switch (ch)
            {
                case 'y' or 'M' or 'd':
                    // The empty quote pair stops the Jalali formatter treating a lone "d"/"M"/"y" as a
                    // standard-format specifier ("d" = short date).
                    sb.Append(CalendarSystemMath.Format(CalendarSystem.Jalali, date, "''" + token, culture));
                    break;
                case 't':
                {
                    var (am, pm) = CalendarSystemMath.TimeDesignators(culture);
                    var designator = value.Hour < 12 ? am : pm;
                    sb.Append(run == 1 && designator.Length > 0 ? designator[..1] : designator);
                    break;
                }
                default:
                    sb.Append(value.ToString(run == 1 ? "%" + token : token, culture));
                    break;
            }
        }

        return sb.ToString();
    }
}
