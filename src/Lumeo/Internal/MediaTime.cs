using System.Globalization;
using System.Text;

namespace Lumeo.Internal;

/// <summary>
/// Clock-style time text shared by <c>TrimRange</c> and <c>ChapterRail</c>: <c>m:ss</c>, or
/// <c>h:mm:ss</c> from one hour on, optionally with fractional seconds (<c>m:ss.t</c>).
/// Whole seconds are truncated, never rounded up, the way media players show elapsed time
/// (59.9 s reads 0:59, not 1:00).
/// </summary>
internal static class MediaTime
{
    /// <summary>Formats <paramref name="seconds"/> (negative, NaN and infinity read as zero).</summary>
    /// <param name="seconds">Time in seconds.</param>
    /// <param name="decimals">Fractional digits to show, 0 to 3.</param>
    public static string Format(double seconds, int decimals = 0)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
        decimals = Math.Clamp(decimals, 0, 3);
        var factor = Math.Pow(10, decimals);
        // The epsilon keeps 0.3 (stored as 0.29999999999999998) from reading 0.2.
        var scaled = Math.Floor(seconds * factor + 1e-6);
        var whole = (long)(scaled / factor);
        var frac = (long)(scaled - whole * factor);

        var h = whole / 3600;
        var m = whole % 3600 / 60;
        var s = whole % 60;

        var sb = new StringBuilder(12);
        if (h > 0)
        {
            sb.Append(h.ToString(CultureInfo.InvariantCulture)).Append(':');
            sb.Append(m.ToString("00", CultureInfo.InvariantCulture));
        }
        else
        {
            sb.Append(m.ToString(CultureInfo.InvariantCulture));
        }
        sb.Append(':').Append(s.ToString("00", CultureInfo.InvariantCulture));
        if (decimals > 0)
            sb.Append('.').Append(frac.ToString(CultureInfo.InvariantCulture).PadLeft(decimals, '0'));
        return sb.ToString();
    }

    /// <summary>Number of fractional digits needed to show a step (1 for 0.1, 2 for 0.05, 0 for whole seconds), at most 3.</summary>
    public static int DecimalsForStep(double step)
    {
        if (double.IsNaN(step) || step <= 0) return 0;
        for (var d = 0; d <= 3; d++)
        {
            var scaled = step * Math.Pow(10, d);
            if (Math.Abs(scaled - Math.Round(scaled)) < 1e-9) return d;
        }
        return 3;
    }
}
