using System.Security.Cryptography;
using System.Text;

namespace Lumeo;

/// <summary>
/// Deterministic pattern generator behind <see cref="Identicon"/>. The input is hashed with SHA-256
/// over its UTF-8 bytes (stable across processes, platforms and .NET versions, unlike
/// <c>string.GetHashCode</c>), the first byte selects a colour slot and the following bits decide the
/// cells of the left half (including the middle column); the right half mirrors it.
/// </summary>
internal static class IdenticonPattern
{
    internal const int MinSize = 3;
    internal const int MaxSize = 8;

    /// <summary>Clamps a requested grid size into the supported range.</summary>
    internal static int ClampSize(int size) => Math.Clamp(size, MinSize, MaxSize);

    /// <summary>The colour-slot byte (0-255) for <paramref name="value"/>.</summary>
    internal static byte ColorByte(string value) => Hash(value)[0];

    /// <summary>Filled cells of the <paramref name="size"/> x <paramref name="size"/> grid, indexed <c>[row, column]</c>.</summary>
    internal static bool[,] Cells(string value, int size)
    {
        size = ClampSize(size);
        var hash = Hash(value);
        var half = (size + 1) / 2;
        var cells = new bool[size, size];
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < half; col++)
            {
                // Bytes 1..: at most 8 rows x 4 columns = 32 bits, well inside the 31 spare bytes.
                var bit = row * half + col;
                var on = ((hash[1 + bit / 8] >> (bit % 8)) & 1) == 1;
                cells[row, col] = on;
                cells[row, size - 1 - col] = on;
            }
        }
        return cells;
    }

    /// <summary>SVG path data drawing every filled cell as a 1x1 square in grid units.</summary>
    internal static string PathData(bool[,] cells)
    {
        var size = cells.GetLength(0);
        var sb = new StringBuilder();
        for (var row = 0; row < size; row++)
            for (var col = 0; col < size; col++)
                if (cells[row, col])
                    sb.Append('M').Append(col).Append(' ').Append(row).Append("h1v1h-1z");
        return sb.ToString();
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
