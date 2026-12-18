using System.Globalization;
using System.Text;

namespace Lumeo.Docs.Shared;

/// <summary>
/// Draws the artwork the ArcList, FanHover and ClickStack demos use: layered hills under a sky gradient,
/// as an SVG data URI. Deterministic per seed, made for these pages, no photographs.
/// </summary>
public static class DemoArt
{
    /// <summary>A scene for <paramref name="seed"/>. The hue family changes with the seed, so neighbouring seeds look different.</summary>
    public static string Scene(int seed, int width = 480, int height = 320)
    {
        var h1 = (seed * 47 + 18) % 360;
        var h2 = (h1 + 38 + (seed % 3) * 14) % 360;
        var sunX = 90 + (seed * 71) % (width - 180);
        var sunY = 70 + (seed * 29) % 60;
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {width} {height}' preserveAspectRatio='xMidYMid slice'>");
        sb.Append(CultureInfo.InvariantCulture, $"<defs><linearGradient id='g' x1='0' y1='0' x2='0.4' y2='1'><stop offset='0' stop-color='hsl({h1} 78% 72%)'/><stop offset='1' stop-color='hsl({h2} 80% 88%)'/></linearGradient></defs>");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width='{width}' height='{height}' fill='url(#g)'/>");
        sb.Append(CultureInfo.InvariantCulture, $"<circle cx='{sunX}' cy='{sunY}' r='{34 + seed % 3 * 6}' fill='hsl({(h1 + 20) % 360} 95% 94%)' opacity='.9'/>");
        for (var layer = 0; layer < 3; layer++)
        {
            var baseY = height * (0.52 + layer * 0.16);
            var amp = 34 - layer * 6;
            var phase = seed * 1.7 + layer * 2.3;
            var path = new StringBuilder();
            path.Append(CultureInfo.InvariantCulture, $"M0 {height} L0 {baseY:0.#}");
            for (var x = 0; x <= width + 23; x += 24)
            {
                var xx = Math.Min(x, width);
                var y = baseY + Math.Sin(xx / 71.0 + phase) * amp + Math.Sin(xx / 33.0 + phase * 1.3) * (amp * 0.35);
                path.Append(CultureInfo.InvariantCulture, $" L{xx} {y:0.#}");
            }
            path.Append(CultureInfo.InvariantCulture, $" L{width} {height} Z");
            var light = 46 - layer * 12;
            sb.Append(CultureInfo.InvariantCulture, $"<path d='{path}' fill='hsl({(h2 + layer * 16) % 360} 52% {light}%)'/>");
        }
        sb.Append("</svg>");
        return "data:image/svg+xml;utf8," + Uri.EscapeDataString(sb.ToString());
    }
}
