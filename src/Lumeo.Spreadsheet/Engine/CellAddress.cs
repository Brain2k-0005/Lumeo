using System.Text;

namespace Lumeo.SpreadsheetEngine;

/// <summary>A1-style addressing helpers. Rows and columns are 0-based in the API, 1-based / lettered in text.</summary>
internal static class CellAddress
{
    public const int MaxRows = 1_048_576;
    public const int MaxColumns = 16_384;

    /// <summary>Column letters for a 0-based column index (0 = A, 25 = Z, 26 = AA).</summary>
    public static string ColumnName(int col)
    {
        if (col < 0) return "";
        var sb = new StringBuilder(3);
        var n = col + 1;
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }

    /// <summary>Parses column letters (case-insensitive, A..XFD) into a 0-based index.</summary>
    public static bool TryParseColumn(ReadOnlySpan<char> letters, out int col)
    {
        col = 0;
        if (letters.Length is < 1 or > 3) return false;
        var n = 0;
        foreach (var ch in letters)
        {
            if (!char.IsAsciiLetter(ch)) return false;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        if (n > MaxColumns) return false;
        col = n - 1;
        return true;
    }

    /// <summary>Formats a 0-based row and column as <c>B3</c>.</summary>
    public static string Format(int row, int col) => ColumnName(col) + (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Formats a range as <c>B3:D8</c>, or as a single cell when both corners agree.</summary>
    public static string FormatRange(int r1, int c1, int r2, int c2) =>
        r1 == r2 && c1 == c2 ? Format(r1, c1) : Format(r1, c1) + ":" + Format(r2, c2);

    /// <summary>Parses <c>B3</c> or <c>$B$3</c> (whole string).</summary>
    public static bool TryParse(string? s, out int row, out int col)
    {
        row = col = 0;
        if (string.IsNullOrEmpty(s)) return false;
        return TryScanCell(s, 0, out var end, out row, out col, out _, out _) && end == s.Length;
    }

    /// <summary>Parses <c>B3:D8</c> or a single cell. The corners are returned ordered (top-left first).</summary>
    public static bool TryParseRange(string? s, out int r1, out int c1, out int r2, out int c2)
    {
        r1 = c1 = r2 = c2 = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim();
        var colon = s.IndexOf(':');
        if (colon < 0)
        {
            if (!TryParse(s, out r1, out c1)) return false;
            r2 = r1; c2 = c1;
            return true;
        }
        if (!TryParse(s[..colon], out r1, out c1) || !TryParse(s[(colon + 1)..], out r2, out c2)) return false;
        if (r1 > r2) (r1, r2) = (r2, r1);
        if (c1 > c2) (c1, c2) = (c2, c1);
        return true;
    }

    /// <summary>Scans a cell reference starting at <paramref name="pos"/>. Optional <c>$</c> markers are reported.</summary>
    public static bool TryScanCell(string s, int pos, out int end, out int row, out int col, out bool absRow, out bool absCol)
    {
        end = pos; row = col = 0; absRow = absCol = false;
        var i = pos;
        if (i < s.Length && s[i] == '$') { absCol = true; i++; }
        var ls = i;
        while (i < s.Length && i - ls < 3 && char.IsAsciiLetter(s[i])) i++;
        if (i == ls) return false;
        if (!TryParseColumn(s.AsSpan(ls, i - ls), out col)) return false;
        if (i < s.Length && s[i] == '$') { absRow = true; i++; }
        var ds = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        if (i == ds || i - ds > 7) return false;
        var r1 = int.Parse(s.AsSpan(ds, i - ds), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
        if (r1 < 1 || r1 > MaxRows) return false;
        row = r1 - 1;
        if (i < s.Length && (IsIdentChar(s[i]) || s[i] == '(')) return false;
        end = i;
        return true;
    }

    public static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';

    public static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.';

    /// <summary>True when the sheet name must be wrapped in single quotes inside a formula.</summary>
    public static bool NeedsQuotes(string name)
    {
        if (string.IsNullOrEmpty(name)) return true;
        if (!IsIdentStart(name[0])) return true;
        foreach (var ch in name) if (!IsIdentChar(ch)) return true;
        return false;
    }

    /// <summary>Returns the sheet name as written in a formula prefix (without the <c>!</c>), quoted when needed.</summary>
    public static string QuoteSheetName(string name) =>
        NeedsQuotes(name) ? "'" + name.Replace("'", "''") + "'" : name;
}
