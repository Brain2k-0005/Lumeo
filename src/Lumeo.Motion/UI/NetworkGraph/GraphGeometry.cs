using System.Globalization;

namespace Lumeo;

/// <summary>
/// Pure geometry shared by <see cref="CenterFlow"/>, <see cref="NetworkGraph"/> and <see cref="Pipeline"/>:
/// number formatting, ring placement, curved link paths and the layered (DAG) layout. No rendering, no state.
/// </summary>
internal static class GraphGeometry
{
    /// <summary>Invariant, trimmed number for attribute and style values.</summary>
    internal static string F(double v)
        => (double.IsFinite(v) ? Math.Round(v, 2) : 0).ToString("0.##", CultureInfo.InvariantCulture);

    internal static double Finite(double v, double fallback) => double.IsFinite(v) ? v : fallback;

    // ---- rings -----------------------------------------------------------------

    /// <summary>A node's place on a ring, in the caller's coordinate space; <c>Angle</c> is radians, clockwise from 3 o'clock.</summary>
    internal readonly record struct Placed(double X, double Y, int Ring, double Angle);

    /// <summary>Smallest ring count that can hold <paramref name="n"/> nodes (ring k holds at most 8 * k).</summary>
    internal static int RingCountFor(int n)
    {
        var k = 1;
        while (4 * k * (k + 1) < n) k++;
        return k;
    }

    /// <summary>How many of <paramref name="n"/> nodes sit on each ring: proportional to the ring's circumference, remainder to the outer rings.</summary>
    internal static int[] RingCounts(int n)
    {
        if (n <= 0) return [];
        var rings = RingCountFor(n);
        var weights = rings * (rings + 1) / 2;
        var counts = new int[rings];
        var used = 0;
        for (var k = 0; k < rings; k++)
        {
            counts[k] = n * (k + 1) / weights;
            used += counts[k];
        }
        for (var k = rings - 1; used < n; k = k == 0 ? rings - 1 : k - 1)
        {
            counts[k]++;
            used++;
        }
        return counts;
    }

    /// <summary>
    /// Deterministic placement of <paramref name="n"/> nodes on concentric rings around (cx, cy), starting at 12 o'clock
    /// and going clockwise. Odd rings are shifted by half a step so neighbours on adjacent rings do not line up.
    /// </summary>
    internal static List<Placed> PlaceRings(int n, double cx, double cy, double outerRadius)
    {
        var result = new List<Placed>(Math.Max(n, 0));
        if (n <= 0) return result;
        var counts = RingCounts(n);
        for (var k = 0; k < counts.Length; k++)
        {
            // one ring uses the full radius; several rings leave room in the middle for a hub (inner ring at 50%)
            var radius = counts.Length == 1 ? outerRadius : outerRadius * (0.5 + 0.5 * k / (counts.Length - 1));
            var step = 2 * Math.PI / counts[k];
            var offset = -Math.PI / 2 + (k % 2 == 1 ? step / 2 : 0);
            for (var j = 0; j < counts[k]; j++)
            {
                var a = offset + j * step;
                result.Add(new Placed(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a), k, a));
            }
        }
        return result;
    }

    // ---- curves ----------------------------------------------------------------

    /// <summary>
    /// A quadratic curve between two points. The control point is bent sideways by <paramref name="curvature"/>
    /// relative to the canonical direction (x1,y1) to (x2,y2); with <paramref name="reverse"/> the SAME curve is
    /// drawn from the other end, so a path out of the hub and one into the hub overlap exactly.
    /// </summary>
    internal static string CurvePath(double x1, double y1, double x2, double y2, double curvature, bool reverse = false)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var len = Math.Sqrt(dx * dx + dy * dy);
        var cx = (x1 + x2) / 2;
        var cy = (y1 + y2) / 2;
        if (len > 0.0001 && curvature != 0)
        {
            var bend = curvature * 0.22 * len;
            cx += -dy / len * bend;
            cy += dx / len * bend;
        }
        return reverse
            ? $"M {F(x2)} {F(y2)} Q {F(cx)} {F(cy)} {F(x1)} {F(y1)}"
            : $"M {F(x1)} {F(y1)} Q {F(cx)} {F(cy)} {F(x2)} {F(y2)}";
    }

    // ---- layered DAG -----------------------------------------------------------

    /// <summary>The result of <see cref="Layer"/>: a layer and a row for every node, plus the edges that were kept.</summary>
    internal sealed record LayeredGraph(int[] Layer, int[] Row, int LayerCount, int[] RowsPerLayer,
        IReadOnlyList<(int From, int To)> Forward, IReadOnlyList<(int From, int To)> Ignored);

    /// <summary>
    /// Layered layout of a directed graph. Self loops, duplicate edges and back edges (those that close a cycle,
    /// found by a depth-first search in node order) are ignored, so a cyclic input still lays out. A node's layer is
    /// the longest path from any source; rows are ordered by the average row of their neighbours (a few sweeps).
    /// Deterministic for a given input order.
    /// </summary>
    internal static LayeredGraph Layer(int n, IEnumerable<(int From, int To)> edges)
    {
        var adj = new List<int>[n];
        for (var i = 0; i < n; i++) adj[i] = new List<int>();
        var seen = new HashSet<(int, int)>();
        var ignored = new List<(int, int)>();
        foreach (var (f, t) in edges)
        {
            if (f < 0 || t < 0 || f >= n || t >= n) continue;
            if (f == t) { ignored.Add((f, t)); continue; }
            if (!seen.Add((f, t))) continue;
            adj[f].Add(t);
        }

        // Depth-first search in node order; an edge into a node still on the stack closes a cycle.
        var state = new int[n]; // 0 new, 1 on stack, 2 done
        var forward = new List<(int, int)>();
        var finish = new List<int>();
        for (var s = 0; s < n; s++)
        {
            if (state[s] != 0) continue;
            var stack = new Stack<(int Node, int Next)>();
            state[s] = 1;
            stack.Push((s, 0));
            while (stack.Count > 0)
            {
                var (u, ix) = stack.Pop();
                if (ix < adj[u].Count)
                {
                    stack.Push((u, ix + 1));
                    var v = adj[u][ix];
                    if (state[v] == 1) ignored.Add((u, v));
                    else
                    {
                        forward.Add((u, v));
                        if (state[v] == 0)
                        {
                            state[v] = 1;
                            stack.Push((v, 0));
                        }
                    }
                }
                else
                {
                    state[u] = 2;
                    finish.Add(u);
                }
            }
        }

        // Longest-path layering over the reverse finish order (a topological order of the kept edges).
        var layer = new int[n];
        var outgoing = new List<int>[n];
        var incoming = new List<int>[n];
        for (var i = 0; i < n; i++) { outgoing[i] = new List<int>(); incoming[i] = new List<int>(); }
        foreach (var (f, t) in forward) { outgoing[f].Add(t); incoming[t].Add(f); }
        for (var i = finish.Count - 1; i >= 0; i--)
        {
            var u = finish[i];
            foreach (var v in outgoing[u]) layer[v] = Math.Max(layer[v], layer[u] + 1);
        }

        var layerCount = n == 0 ? 0 : layer.Max() + 1;
        var order = new List<int>[layerCount];
        for (var l = 0; l < layerCount; l++) order[l] = new List<int>();
        for (var i = 0; i < n; i++) order[layer[i]].Add(i);

        // Barycentre sweeps to reduce crossings (stable, so ties keep input order).
        var row = new double[n];
        void Index(int l) { for (var r = 0; r < order[l].Count; r++) row[order[l][r]] = r; }
        void Sort(int l, List<int>[] neighbours)
        {
            var list = order[l];
            var key = list.ToDictionary(x => x, x => neighbours[x].Count == 0 ? row[x] : neighbours[x].Average(y => row[y]));
            var sorted = list.Select((x, i) => (x, i)).OrderBy(p => key[p.x]).ThenBy(p => p.i).Select(p => p.x).ToList();
            list.Clear();
            list.AddRange(sorted);
            Index(l);
        }
        for (var l = 0; l < layerCount; l++) Index(l);
        for (var pass = 0; pass < 4; pass++)
        {
            for (var l = 1; l < layerCount; l++) Sort(l, incoming);
            for (var l = layerCount - 2; l >= 0; l--) Sort(l, outgoing);
        }

        var rowInt = new int[n];
        var perLayer = new int[layerCount];
        for (var l = 0; l < layerCount; l++)
        {
            perLayer[l] = order[l].Count;
            for (var r = 0; r < order[l].Count; r++) rowInt[order[l][r]] = r;
        }
        return new LayeredGraph(layer, rowInt, layerCount, perLayer, forward, ignored);
    }
}
