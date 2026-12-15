using System.Globalization;
using System.Text;
using Lumeo.Services.Localization;

namespace Lumeo.Internal;

/// <summary>
/// Localized "N units" phrases shared by <c>Countdown</c> (its spoken remaining time) and
/// <c>RelativeTime</c>. Plural form selection goes through <see cref="LumeoPlurals"/>, so
/// Russian, Polish and Arabic get their One/Few/Many forms.
/// </summary>
internal static class LumeoTimeText
{
    /// <summary>"5 minutes" / "1 minute"; <paramref name="keyPrefix"/> is RelativeTime (case governed by "ago"/"in") or Countdown.Unit (plain nominative); <paramref name="unit"/> is Second, Minute, Hour, Day, Week, Month or Year.</summary>
    public static string Count(ILumeoLocalizer l, string keyPrefix, string unit, long count, CultureInfo culture)
    {
        var n = (int)Math.Min(Math.Abs(count), int.MaxValue);
        var key = LumeoPlurals.PluralKey(n, keyPrefix + "." + unit, culture);
        return Lookup(l, culture, key, count);
    }

    /// <summary>Looks <paramref name="key"/> up for <paramref name="culture"/> (the localizer only knows the current UI culture).</summary>
    public static string Lookup(ILumeoLocalizer l, CultureInfo culture, string key, params object?[] args)
    {
        culture = WithNeutralParent(culture);
        var previous = CultureInfo.CurrentUICulture;
        if (string.Equals(previous.Name, culture.Name, StringComparison.OrdinalIgnoreCase))
            return args.Length == 0 ? l[key] : l[key, args];

        try
        {
            CultureInfo.CurrentUICulture = culture;
            return args.Length == 0 ? l[key] : l[key, args];
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>Replaces ASCII digits with Persian digits (U+06F0..U+06F9).</summary>
    public static string ToPersianDigits(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            sb.Append(ch is >= '0' and <= '9' ? (char)('۰' + (ch - '0')) : ch);
        return sb.ToString();
    }

    // Without ICU data (invariant globalization) a region culture such as fa-IR has no neutral parent, so the
    // localizer's fallback never reaches the "fa" strings; look the neutral culture up directly.
    private static CultureInfo WithNeutralParent(CultureInfo culture)
    {
        if (culture.Parent.Name.Length > 0 || culture.Name.Length == 0) return culture;
        var dash = culture.Name.IndexOf('-');
        if (dash <= 0) return culture;
        try { return new CultureInfo(culture.Name[..dash]); }
        catch (CultureNotFoundException) { return culture; }
    }
}
