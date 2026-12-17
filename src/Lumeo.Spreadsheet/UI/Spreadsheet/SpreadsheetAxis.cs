namespace Lumeo;

/// <summary>
/// The sizes along one axis (rows or columns): a default size plus per-index overrides, answering "where does item
/// <c>i</c> start" and "which item is at pixel <c>p</c>" in logarithmic time without one entry per item. This is what lets
/// the grid render only the rows in view while still knowing the full scrollable size.
/// </summary>
internal sealed class SpreadsheetAxis
{
    private readonly int _count;
    private readonly int _default;
    private readonly int[] _index;     // overridden indices, ascending
    private readonly int[] _size;      // their sizes
    private readonly long[] _extra;    // _extra[k] = sum over overrides 0..k-1 of (size - default)

    /// <param name="allowZero">Whether an override of 0 is kept (a hidden row) instead of being ignored.</param>
    public SpreadsheetAxis(int count, int defaultSize, IEnumerable<KeyValuePair<int, int>>? overrides = null, bool allowZero = false)
    {
        _count = Math.Max(0, count);
        _default = Math.Max(1, defaultSize);
        var list = (overrides ?? Array.Empty<KeyValuePair<int, int>>())
            .Where(kv => kv.Key >= 0 && kv.Key < _count && (kv.Value > 0 || (allowZero && kv.Value == 0)) && kv.Value != _default)
            .GroupBy(kv => kv.Key).Select(g => g.Last())
            .OrderBy(kv => kv.Key).ToArray();
        _index = new int[list.Length];
        _size = new int[list.Length];
        _extra = new long[list.Length + 1];
        for (var i = 0; i < list.Length; i++)
        {
            _index[i] = list[i].Key;
            _size[i] = list[i].Value;
            _extra[i + 1] = _extra[i] + (list[i].Value - _default);
        }
    }

    public int Count => _count;
    public int DefaultSize => _default;

    /// <summary>The size of item <paramref name="i"/>.</summary>
    public int Size(int i)
    {
        var k = Array.BinarySearch(_index, i);
        return k >= 0 ? _size[k] : _default;
    }

    /// <summary>The distance from the start of the axis to the start of item <paramref name="i"/> (0..Count).</summary>
    public long Offset(int i)
    {
        if (i <= 0) return 0;
        if (i > _count) i = _count;
        var k = LowerBound(i);
        return (long)i * _default + _extra[k];
    }

    /// <summary>The distance from the start to the end of the last item.</summary>
    public long Total => Offset(_count);

    /// <summary>The item containing the pixel <paramref name="px"/>, clamped to 0..Count-1 (-1 for an empty axis).</summary>
    public int IndexAt(long px)
    {
        if (_count == 0) return -1;
        if (px <= 0) return 0;
        if (px >= Total) return _count - 1;
        int lo = 0, hi = _count - 1;
        while (lo < hi)
        {
            var mid = (int)(((long)lo + hi + 1) / 2);
            if (Offset(mid) <= px) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    // number of overridden indices strictly below i
    private int LowerBound(int i)
    {
        int lo = 0, hi = _index.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_index[mid] < i) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
