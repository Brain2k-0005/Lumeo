using System.Globalization;

namespace Lumeo;

/// <summary>How one rubber stamp impression lands: its tilt, its offset and the seed of its ink noise, all derived from a single seed.</summary>
internal readonly record struct StampLook(double Rotation, double OffsetX, double OffsetY, int NoiseSeed)
{
    /// <summary>Tilt of at least 2 degrees either way (up to 9), an offset of up to 12 px across and 8 px down, and a noise seed of 1 to 9999. The same seed always gives the same look.</summary>
    internal static StampLook From(int seed)
    {
        var rng = new Random(seed);
        var rot = rng.NextDouble() * 18 - 9;
        if (Math.Abs(rot) < 2) rot = rot < 0 ? -2 : 2;
        var ox = rng.NextDouble() * 24 - 12;
        var oy = rng.NextDouble() * 16 - 8;
        return new StampLook(Math.Round(rot, 1), Math.Round(ox, 1), Math.Round(oy, 1), rng.Next(1, 10000));
    }

    /// <summary>The date line on the stamp, upper case and in the given culture, for example "12 DEC 2026".</summary>
    internal static string DateText(DateTimeOffset date, CultureInfo culture)
        => date.ToString("d MMM yyyy", culture).ToUpper(culture);

    /// <summary>The time line on the stamp in the culture's short time pattern, for example "14:32".</summary>
    internal static string TimeText(DateTimeOffset date, CultureInfo culture)
        => date.ToString("t", culture);
}
