using System.Globalization;

namespace Lumeo;

/// <summary>
/// SVG path geometry for <see cref="BranchedMenu"/>. All coordinates are pixels in the local space of
/// the SVG that holds them: x from the left edge of the menu, y from the top of that SVG.
/// </summary>
internal static class BranchedMenuGeometry
{
    internal static string N(double value) =>
        Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Where a branch ends: just before the child text, which starts at <paramref name="indent"/>.</summary>
    internal static double EndX(double indent, double trunk) => Math.Max(trunk + 2, indent - 8);

    /// <summary>The corner radius, limited so the curve fits inside a row and before the end of the branch.</summary>
    internal static double Radius(double radius, double rowHeight, double trunk, double endX) =>
        Math.Clamp(radius, 0, Math.Max(0, Math.Min(rowHeight / 2, endX - trunk)));

    /// <summary>The trunk: a vertical line from <paramref name="fromY"/> to <paramref name="toY"/>.</summary>
    internal static string Trunk(double trunk, double fromY, double toY) =>
        $"M {N(trunk)} {N(fromY)} V {N(toY)}";

    /// <summary>A branch leaving the trunk at the row centre <paramref name="cy"/>: down the trunk, round the curve, along to <paramref name="endX"/>.</summary>
    internal static string Branch(double trunk, double cy, double radius, double endX) =>
        $"M {N(trunk)} {N(cy - radius)} Q {N(trunk)} {N(cy)} {N(trunk + radius)} {N(cy)} H {N(endX)}";

    /// <summary>The accent line: the same route as <see cref="Branch"/> but starting up the trunk at <paramref name="fromY"/>.</summary>
    internal static string Trace(double trunk, double fromY, double cy, double radius, double endX) =>
        $"M {N(trunk)} {N(fromY)} V {N(cy - radius)} Q {N(trunk)} {N(cy)} {N(trunk + radius)} {N(cy)} H {N(endX)}";

    /// <summary>Approximate length of <see cref="Trace"/>, used to split the draw time between two SVGs.</summary>
    internal static double TraceLength(double trunk, double fromY, double cy, double radius, double endX) =>
        Math.Max(0, cy - radius - fromY) + 1.5 * radius + Math.Max(0, endX - trunk - radius);
}
