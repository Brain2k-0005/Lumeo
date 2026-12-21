namespace Lumeo;

/// <summary>Pure helpers for PatternLock: dots are numbered row by row from the top left, so on a 3 x 3 pad the centre is 4.</summary>
internal static class PatternPath
{
    internal const int MinSize = 2;
    internal const int MaxSize = 6;
    internal const double View = 300;

    internal static int ClampSize(int size) => Math.Clamp(size, MinSize, MaxSize);

    internal static int Gcd(int a, int b)
    {
        a = Math.Abs(a);
        b = Math.Abs(b);
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    /// <summary>
    /// Appends <paramref name="next"/> to <paramref name="path"/>, first adding every dot that lies exactly on the straight line
    /// between the last dot and <paramref name="next"/> and is not in the path yet (so 0 to 2 on a 3 x 3 pad passes 1, and 0 to 8 passes 4).
    /// A dot that is already in the path, or out of range, leaves the path unchanged.
    /// </summary>
    internal static List<int> WithSkipped(IReadOnlyList<int> path, int next, int size)
    {
        var result = new List<int>(path);
        if (next < 0 || next >= size * size || result.Contains(next)) return result;
        if (result.Count > 0)
        {
            var prev = result[^1];
            var dx = next % size - prev % size;
            var dy = next / size - prev / size;
            var g = Gcd(dx, dy);
            for (var i = 1; i < g; i++)
            {
                var mid = (prev / size + dy / g * i) * size + prev % size + dx / g * i;
                if (!result.Contains(mid)) result.Add(mid);
            }
        }
        result.Add(next);
        return result;
    }

    /// <summary>
    /// The sequence a pattern becomes when it is drawn: dots out of range and repeats are dropped and skipped dots are filled in,
    /// exactly as while drawing. A stored pattern and a drawn attempt can then be compared directly.
    /// </summary>
    internal static List<int> Normalize(IEnumerable<int>? pattern, int size)
    {
        var path = new List<int>();
        if (pattern is null) return path;
        foreach (var dot in pattern) path = WithSkipped(path, dot, size);
        return path;
    }

    internal static bool SameSequence(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
        return true;
    }

    /// <summary>Centre of a dot in the 300 x 300 view box.</summary>
    internal static (double X, double Y) Centre(int index, int size)
    {
        var cell = View / size;
        return ((index % size + .5) * cell, (index / size + .5) * cell);
    }

    /// <summary>The dot the arrow key moves to from <paramref name="index"/>, or the same dot at the edge of the pad.</summary>
    internal static int Move(int index, string key, int size, bool rtl = false)
    {
        var col = index % size;
        var row = index / size;
        switch (key)
        {
            case "ArrowLeft": col += rtl ? 1 : -1; break;
            case "ArrowRight": col += rtl ? -1 : 1; break;
            case "ArrowUp": row--; break;
            case "ArrowDown": row++; break;
            case "Home": col = 0; break;
            case "End": col = size - 1; break;
            default: return index;
        }
        col = Math.Clamp(col, 0, size - 1);
        row = Math.Clamp(row, 0, size - 1);
        return row * size + col;
    }
}
