namespace Lumeo;

/// <summary>
/// Line diff used by <see cref="DiffViewer"/>. Myers O(ND) on the lines left over after trimming the
/// common prefix and suffix; when the edit distance exceeds <see cref="MaxEditDistance"/> the middle
/// falls back to "all removed, then all added" so very large or unrelated inputs never hang.
/// </summary>
internal static class DiffAlgorithm
{
    /// <summary>Largest edit distance searched exactly. Memory is O(D^2) ints.</summary>
    internal const int MaxEditDistance = 1000;

    /// <summary>Splits text into lines; CRLF and CR are LF. A trailing newline adds no empty line.</summary>
    internal static string[] SplitLines(string? text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var parts = normalized.Split('\n');
        if (parts.Length > 0 && parts[^1].Length == 0)
            return parts[..^1];
        return parts;
    }

    internal static List<DiffViewer.DiffLine> DiffText(string? oldText, string? newText, int maxEditDistance = MaxEditDistance)
        => Diff(SplitLines(oldText), SplitLines(newText), maxEditDistance);

    internal static List<DiffViewer.DiffLine> Diff(string[] a, string[] b, int maxEditDistance = MaxEditDistance)
    {
        var result = new List<DiffViewer.DiffLine>(Math.Max(a.Length, b.Length));

        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        var endA = a.Length;
        var endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }

        for (var i = 0; i < start; i++)
            result.Add(new DiffViewer.DiffLine(DiffViewer.DiffLineKind.Unchanged, a[i]));

        var midA = a.AsSpan(start, endA - start).ToArray();
        var midB = b.AsSpan(start, endB - start).ToArray();
        var middle = Myers(midA, midB, maxEditDistance) ?? Replace(midA, midB);
        result.AddRange(middle);

        for (var i = endA; i < a.Length; i++)
            result.Add(new DiffViewer.DiffLine(DiffViewer.DiffLineKind.Unchanged, a[i]));
        return result;
    }

    private static List<DiffViewer.DiffLine> Replace(string[] a, string[] b)
    {
        var list = new List<DiffViewer.DiffLine>(a.Length + b.Length);
        foreach (var l in a) list.Add(new(DiffViewer.DiffLineKind.Removed, l));
        foreach (var l in b) list.Add(new(DiffViewer.DiffLineKind.Added, l));
        return list;
    }

    // Returns null when the edit distance exceeds the budget.
    private static List<DiffViewer.DiffLine>? Myers(string[] a, string[] b, int maxEditDistance)
    {
        var n = a.Length;
        var m = b.Length;
        if (n == 0 && m == 0) return new();
        if (n == 0 || m == 0) return Replace(a, b);

        var limit = Math.Min(n + m, maxEditDistance);
        var off = limit + 1;
        var v = new int[2 * limit + 3];
        var trace = new List<int[]>();

        for (var d = 0; d <= limit; d++)
        {
            trace.Add((int[])v.Clone());
            for (var k = -d; k <= d; k += 2)
            {
                int x;
                if (k == -d || (k != d && v[off + k - 1] < v[off + k + 1])) x = v[off + k + 1];
                else x = v[off + k - 1] + 1;
                var y = x - k;
                while (x < n && y < m && a[x] == b[y]) { x++; y++; }
                v[off + k] = x;
                if (x >= n && y >= m) return Backtrack(a, b, trace, d, off);
            }
        }
        return null;
    }

    private static List<DiffViewer.DiffLine> Backtrack(string[] a, string[] b, List<int[]> trace, int dEnd, int off)
    {
        var reversed = new List<DiffViewer.DiffLine>();
        var x = a.Length;
        var y = b.Length;
        for (var d = dEnd; d >= 0; d--)
        {
            var v = trace[d];
            var k = x - y;
            var prevK = (k == -d || (k != d && v[off + k - 1] < v[off + k + 1])) ? k + 1 : k - 1;
            var prevX = v[off + prevK];
            var prevY = prevX - prevK;
            while (x > prevX && y > prevY)
            {
                reversed.Add(new(DiffViewer.DiffLineKind.Unchanged, a[x - 1]));
                x--; y--;
            }
            if (d > 0)
            {
                if (x == prevX) { reversed.Add(new(DiffViewer.DiffLineKind.Added, b[y - 1])); y--; }
                else { reversed.Add(new(DiffViewer.DiffLineKind.Removed, a[x - 1])); x--; }
            }
        }
        reversed.Reverse();
        return GroupChanges(reversed);
    }

    // Inside a block of consecutive changes, removed lines come first, then added (each stable).
    private static List<DiffViewer.DiffLine> GroupChanges(List<DiffViewer.DiffLine> lines)
    {
        var result = new List<DiffViewer.DiffLine>(lines.Count);
        var added = new List<DiffViewer.DiffLine>();
        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case DiffViewer.DiffLineKind.Added:
                    added.Add(line);
                    break;
                case DiffViewer.DiffLineKind.Removed:
                    result.Add(line);
                    break;
                default:
                    result.AddRange(added);
                    added.Clear();
                    result.Add(line);
                    break;
            }
        }
        result.AddRange(added);
        return result;
    }
}
