using System.Globalization;
using System.Text;

namespace Lumeo;

/// <summary>
/// The outline of a perforated ticket, computed once in C# as SVG path data. Everything is worked out in a
/// canonical frame (<c>u</c> runs from the body towards the stub, <c>v</c> runs along the tear line) and mapped
/// to the real x/y plane at the end, so the horizontal and the vertical ticket share one routine.
/// The jitter between holes is a pure function of the seed, so a given set of parameters always draws the
/// same edge.
/// </summary>
internal static class TearTicketGeometry
{
    internal readonly record struct TicketBox(double X, double Y, double W, double H);

    internal readonly record struct TicketBridge(double V0, double V1);

    internal sealed record TicketShape(
        bool Vertical,
        double Width,
        double Height,
        double TearU,
        double Margin,
        double Radius,
        double HoleSize,
        double Notch,
        int Holes,
        string BodyPath,
        string StubPath,
        string BodyCut,
        string StubCut,
        TicketBox BodyBox,
        TicketBox StubBox,
        IReadOnlyList<TicketBridge> Bridges)
    {
        /// <summary>Length of the tear line (the ticket side the stub is attached along).</summary>
        public double LineLength => Vertical ? Width : Height;
    }

    internal static string F(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

    private static double Fin(double v, double fallback) => double.IsFinite(v) ? v : fallback;

    /// <summary>A deterministic number in [0, 1) from a seed and two indexes.</summary>
    internal static double Rand(int seed, int a, int b)
    {
        unchecked
        {
            var x = (uint)seed * 73856093u ^ (uint)a * 19349663u ^ (uint)b * 83492791u;
            x ^= x >> 13;
            x *= 0x5bd1e995u;
            x ^= x >> 15;
            x *= 0x27d4eb2du;
            x ^= x >> 16;
            return (x & 0xFFFFFFu) / (double)0x1000000;
        }
    }

    internal const double MinSide = 40;
    internal const double MaxSide = 2000;
    internal const int MaxHoles = 60;

    /// <summary>Clamps and sanitises every input so a bad parameter can never produce a broken path.</summary>
    internal static TicketShape Compute(
        double width, double height, double stubSize, double radius,
        int holes, double holeSize, double notch, double roughness, int seed, bool vertical)
    {
        width = Math.Clamp(Fin(width, 460), MinSide, MaxSide);
        height = Math.Clamp(Fin(height, 250), MinSide, MaxSide);
        var utot = vertical ? height : width;       // extent along u
        var vtot = vertical ? width : height;       // extent along the tear line
        stubSize = Math.Clamp(Fin(stubSize, 150), 16, Math.Max(16, utot - 16));
        var tearU = utot - stubSize;
        radius = Math.Clamp(Fin(radius, 16), 0, Math.Min(Math.Min(stubSize, tearU), vtot) / 2);
        holes = Math.Clamp(holes, 0, MaxHoles);
        roughness = Math.Clamp(Fin(roughness, 0), 0, 12);

        var spacing = holes > 0 ? vtot / holes : vtot;
        var hs = Math.Clamp(Fin(holeSize, 6), 0, Math.Min(24, spacing * 0.84));
        var r = hs / 2;
        var maxNotch = holes > 0 ? Math.Max(0, spacing / 2 - r - 1) : vtot / 4;
        var n = Math.Clamp(Fin(notch, 3), 0, Math.Min(24, maxNotch));

        var margin = Math.Ceiling(roughness) + 1;
        var stubLocalU = tearU - margin;            // canonical u of the stub box's left edge

        // Bridges: the intact paper between consecutive bites along the tear line.
        var bridges = new List<TicketBridge>();
        var centres = new List<double>();
        for (var i = 0; i < holes; i++) centres.Add(spacing * (i + 0.5));
        var cursor = n;
        foreach (var yc in centres)
        {
            bridges.Add(new TicketBridge(cursor, yc - r));
            cursor = yc + r;
        }
        bridges.Add(new TicketBridge(cursor, vtot - n));

        // The jagged polyline of one bridge (interior points only), shared by both pieces.
        List<(double V, double J)> Jitter(int index, TicketBridge b)
        {
            var pts = new List<(double, double)>();
            if (roughness <= 0) return pts;
            var len = b.V1 - b.V0;
            var count = Math.Clamp((int)Math.Round(len / 5.0), 1, 7);
            for (var k = 1; k <= count; k++)
            {
                var v = b.V0 + len * k / (count + 1);
                var j = (Rand(seed, index, k) * 2 - 1) * roughness;
                pts.Add((v, j));
            }
            return pts;
        }

        var jit = bridges.Select((b, i) => Jitter(i, b)).ToList();

        // Emits canonical (u, v) as real coordinates relative to a box origin, flipping arcs for the transpose.
        string P(double u, double v, double ou) => vertical ? $"{F(v)} {F(u - ou)}" : $"{F(u - ou)} {F(v)}";
        int Sw(int sweep) => vertical ? 1 - sweep : sweep;
        string Arc(double rad, int sweep, double u, double v, double ou) => $"A{F(rad)} {F(rad)} 0 0 {Sw(sweep)} {P(u, v, ou)}";

        // Walks the cut edge from v=startV to the end (down) or back (up), returning path commands.
        string CutEdge(double ou, bool down)
        {
            var sb = new StringBuilder();
            var holeSweep = 0;                      // both pieces bite away from the line with sweep 0 in the canonical frame
            if (down)
            {
                // starts at (tearU, n) after the top notch arc
                for (var i = 0; i < bridges.Count; i++)
                {
                    var b = bridges[i];
                    foreach (var (v, j) in jit[i]) sb.Append('L').Append(P(tearU + j, v, ou));
                    sb.Append('L').Append(P(tearU, b.V1, ou));
                    if (i < bridges.Count - 1 && r > 0.25)
                    {
                        var yc = centres[i];
                        sb.Append(Arc(r, holeSweep, tearU, yc + r, ou));
                    }
                    else if (i < bridges.Count - 1)
                    {
                        sb.Append('L').Append(P(tearU, bridges[i + 1].V0, ou));
                    }
                }
            }
            else
            {
                for (var i = bridges.Count - 1; i >= 0; i--)
                {
                    var b = bridges[i];
                    for (var k = jit[i].Count - 1; k >= 0; k--) sb.Append('L').Append(P(tearU + jit[i][k].J, jit[i][k].V, ou));
                    sb.Append('L').Append(P(tearU, b.V0, ou));
                    if (i > 0 && r > 0.25)
                    {
                        var yc = centres[i - 1];
                        sb.Append(Arc(r, holeSweep, tearU, yc - r, ou));
                    }
                    else if (i > 0)
                    {
                        sb.Append('L').Append(P(tearU, bridges[i - 1].V1, ou));
                    }
                }
            }
            return sb.ToString();
        }

        string Piece(bool body, out string cut)
        {
            var ou = body ? 0 : stubLocalU;
            var sb = new StringBuilder();
            var cb = new StringBuilder();
            if (body)
            {
                sb.Append('M').Append(P(radius, 0, ou));
                sb.Append('L').Append(P(tearU - n, 0, ou));
                var start = $"M{P(tearU - n, 0, ou)}";
                var a1 = n > 0.25 ? Arc(n, 0, tearU, n, ou) : $"L{P(tearU, 0, ou)}";
                sb.Append(a1);
                cb.Append(start).Append(a1);
                var edge = bridges.Count > 0 ? "L" + P(tearU, bridges[0].V0, ou) : string.Empty;
                sb.Append(edge); cb.Append(edge);
                var down = CutEdge(ou, true);
                sb.Append(down); cb.Append(down);
                var a2 = n > 0.25 ? Arc(n, 0, tearU - n, vtot, ou) : $"L{P(tearU, vtot, ou)}";
                sb.Append(a2); cb.Append(a2);
                sb.Append('L').Append(P(radius, vtot, ou));
                if (radius > 0.25) sb.Append(Arc(radius, 1, 0, vtot - radius, ou));
                sb.Append('L').Append(P(0, radius, ou));
                if (radius > 0.25) sb.Append(Arc(radius, 1, radius, 0, ou));
            }
            else
            {
                sb.Append('M').Append(P(tearU + n, 0, ou));
                sb.Append('L').Append(P(utot - radius, 0, ou));
                if (radius > 0.25) sb.Append(Arc(radius, 1, utot, radius, ou));
                sb.Append('L').Append(P(utot, vtot - radius, ou));
                if (radius > 0.25) sb.Append(Arc(radius, 1, utot - radius, vtot, ou));
                sb.Append('L').Append(P(tearU + n, vtot, ou));
                var start = $"M{P(tearU + n, vtot, ou)}";
                var a1 = n > 0.25 ? Arc(n, 0, tearU, vtot - n, ou) : $"L{P(tearU, vtot, ou)}";
                sb.Append(a1);
                cb.Append(start).Append(a1);
                var edge = bridges.Count > 0 ? "L" + P(tearU, bridges[^1].V1, ou) : string.Empty;
                sb.Append(edge); cb.Append(edge);
                var up = CutEdge(ou, false);
                sb.Append(up); cb.Append(up);
                var a2 = n > 0.25 ? Arc(n, 0, tearU + n, 0, ou) : $"L{P(tearU, 0, ou)}";
                sb.Append(a2); cb.Append(a2);
            }
            sb.Append('Z');
            cut = cb.ToString();
            return sb.ToString();
        }

        var bodyPath = Piece(true, out var bodyCut);
        var stubPath = Piece(false, out var stubCut);

        TicketBox bodyBox, stubBox;
        if (vertical)
        {
            bodyBox = new TicketBox(0, 0, width, tearU + margin);
            stubBox = new TicketBox(0, tearU - margin, width, stubSize + margin);
        }
        else
        {
            bodyBox = new TicketBox(0, 0, tearU + margin, height);
            stubBox = new TicketBox(tearU - margin, 0, stubSize + margin, height);
        }

        return new TicketShape(vertical, width, height, tearU, margin, radius, hs, n, holes,
            bodyPath, stubPath, bodyCut, stubCut, bodyBox, stubBox, bridges);
    }
}
