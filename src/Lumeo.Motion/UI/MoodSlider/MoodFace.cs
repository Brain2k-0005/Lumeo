using System.Globalization;

namespace Lumeo;

/// <summary>
/// The geometry of the MoodSlider face as pure functions of the slider position <c>t</c> (0 = lowest, 1 = highest) in a
/// 200 x 200 view box. <c>mood-slider.js</c> carries the same tables and formulas, so the face can follow a drag in the
/// browser without a Blazor render per pointer move; keep the two in step.
/// </summary>
internal static class MoodFace
{
    internal const int Min = 0;
    internal const int Max = 100;

    /// <summary>Rounds to a whole number and keeps it within 0 to 100. NaN becomes 50.</summary>
    internal static int Clamp(double v)
    {
        if (double.IsNaN(v)) return 50;
        return (int)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), Min, Max);
    }

    /// <summary>Linear interpolation of <paramref name="t"/> between keyframe stops given as (position, value) pairs.</summary>
    internal static double Track(double t, (double X, double Y)[] stops)
    {
        if (t <= stops[0].X) return stops[0].Y;
        for (var i = 1; i < stops.Length; i++)
        {
            if (t <= stops[i].X)
            {
                var a = stops[i - 1];
                var b = stops[i];
                return a.Y + (b.Y - a.Y) * ((t - a.X) / (b.X - a.X));
            }
        }
        return stops[^1].Y;
    }

    internal static string N(double v)
    {
        var r = Math.Round(v * 10, MidpointRounding.AwayFromZero) / 10;
        if (r == 0) r = 0; // no negative zero
        return r.ToString("0.#", CultureInfo.InvariantCulture);
    }

    // ---- eyes -------------------------------------------------------------------------------------------------
    internal const double EyeY = 90;
    internal const double EyeHalf = 11;
    private static readonly (double, double)[] EyeUp = [(0, 4), (.25, 7), (.5, 10), (.75, 9), (1, 8)];
    private static readonly (double, double)[] EyeLow = [(0, 4), (.25, 7), (.5, 10), (.75, 6), (1, 1)];
    private static readonly (double, double)[] LidCover = [(0, .5), (.2, .32), (.4, .08), (.5, 0), (1, 0)];
    private static readonly (double, double)[] LidSlant = [(0, 7), (.2, 3), (.4, 0), (1, 0)];

    /// <summary>The eye outline: a lens whose upper and lower lid curves open and close with the value.</summary>
    internal static string Eye(double cx, double t)
    {
        var up = Track(t, EyeUp);
        var low = Track(t, EyeLow);
        return $"M{N(cx - EyeHalf)} {N(EyeY)}Q{N(cx)} {N(EyeY - up * 2)} {N(cx + EyeHalf)} {N(EyeY)}Q{N(cx)} {N(EyeY + low * 2)} {N(cx - EyeHalf)} {N(EyeY)}Z";
    }

    /// <summary>
    /// The upper eyelid: a skin-coloured shape drawn over the top of the eye. Its lower edge sinks with a low value and slopes
    /// towards the nose (<paramref name="inner"/> is +1 when the nose is to the right of this eye, -1 when to the left).
    /// </summary>
    internal static string EyeLid(double cx, double t, int inner)
    {
        var up = Track(t, EyeUp);
        var low = Track(t, EyeLow);
        var cover = Track(t, LidCover);
        var slant = Track(t, LidSlant);
        var edge = EyeY - up + cover * (up + low);
        var outerY = edge - slant * .5;
        var innerY = edge + slant;
        var xo = cx - inner * (EyeHalf + 2);
        var xi = cx + inner * (EyeHalf + 2);
        var top = EyeY - 22;
        return $"M{N(xo)} {N(top)}L{N(xi)} {N(top)}L{N(xi)} {N(innerY)}L{N(xo)} {N(outerY)}Z";
    }

    // ---- brows ------------------------------------------------------------------------------------------------
    private static readonly (double, double)[] BrowOuterY = [(0, 70), (.25, 69), (.5, 66), (1, 56)];
    private static readonly (double, double)[] BrowInnerY = [(0, 76), (.25, 61), (.5, 64), (1, 55)];
    private static readonly (double, double)[] BrowArch = [(0, 0), (.5, -1), (1, -7)];

    /// <summary>An eyebrow from its outer end to the end nearest the nose: angry (inner end low), sad (inner end high) or raised.</summary>
    internal static string Brow(double outerX, double innerX, double t)
    {
        var oy = Track(t, BrowOuterY);
        var iy = Track(t, BrowInnerY);
        var my = (oy + iy) / 2 + Track(t, BrowArch);
        return $"M{N(outerX)} {N(oy)}Q{N((outerX + innerX) / 2)} {N(my)} {N(innerX)} {N(iy)}";
    }

    // ---- mouth ------------------------------------------------------------------------------------------------
    private static readonly (double, double)[] MouthHalf = [(0, 24), (.25, 22), (.5, 22), (.75, 30), (1, 40)];
    private static readonly (double, double)[] MouthCorner = [(0, 146), (.25, 142), (.5, 130), (.75, 122), (1, 114)];
    private static readonly (double, double)[] MouthUpper = [(0, 112), (.25, 128), (.5, 130), (.75, 132), (1, 134)];
    private static readonly (double, double)[] MouthLower = [(0, 112), (.25, 128), (.5, 130), (.75, 152), (1, 186)];

    /// <summary>Half width, corner height and the control heights of the upper and lower lip.</summary>
    internal static (double Half, double Corner, double Upper, double Lower) MouthGeometry(double t)
        => (Track(t, MouthHalf), Track(t, MouthCorner), Track(t, MouthUpper), Track(t, MouthLower));

    internal static string MouthPath(double t)
    {
        var (half, corner, upper, lower) = MouthGeometry(t);
        return $"M{N(100 - half)} {N(corner)}Q100 {N(upper)} {N(100 + half)} {N(corner)}Q100 {N(lower)} {N(100 - half)} {N(corner)}Z";
    }

    // ---- cheeks -----------------------------------------------------------------------------------------------
    private static readonly (double, double)[] CheekOpacity = [(0, 0), (.55, 0), (.75, .35), (1, .8)];
    private static readonly (double, double)[] CheekRadius = [(0, 7), (.55, 8), (1, 14)];

    internal static double CheekOpacityAt(double t) => Math.Round(Track(t, CheekOpacity), 2);
    internal static double CheekRadiusAt(double t) => Math.Round(Track(t, CheekRadius), 1);
}
