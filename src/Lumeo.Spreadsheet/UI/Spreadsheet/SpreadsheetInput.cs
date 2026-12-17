using System.Globalization;
using System.Text;

namespace Lumeo;

/// <summary>What typing into a cell stores: numbers are read in the app's culture and kept in invariant form.</summary>
internal static class SpreadsheetInput
{
    /// <summary>
    /// Interprets text typed into a cell. A formula (<c>=</c>) and plain text are stored as typed; a number typed in
    /// <paramref name="culture"/> (<c>1,5</c> in German, <c>1.5</c> in English) is stored invariant (<c>1.5</c>); a
    /// number followed by <c>%</c> is stored as the fraction and asks for the Percent format. Text that is not a number in
    /// <paramref name="culture"/> but would read as an invariant one (<c>1.5</c> in German) is stored with a leading apostrophe so it stays text.
    /// </summary>
    public static string? ToStored(string? typed, CultureInfo culture, out bool percent)
    {
        percent = false;
        if (string.IsNullOrEmpty(typed)) return null;
        if (typed.Length > 1 && typed[0] == '=') return typed;
        var t = typed.Trim();
        if (t.Length == 0) return typed;
        if (t[^1] == '%' && TryParseNumber(t[..^1], culture, out var pct))
        {
            percent = true;
            return Invariant(pct / 100.0);
        }
        if (TryParseNumber(t, culture, out var d)) return Invariant(d);
        // Not a number in this culture, but the engine reads stored text with a dot as an invariant number ("1.5" typed in German
        // would silently become 1.5). Excel reads such an entry as a date, and a spreadsheet without dates keeps it as text:
        // the leading apostrophe is Excel's own marker for "this is text", and is not shown.
        return LooksInvariantNumber(t) ? "'" + typed : typed;
    }

    /// <summary>True when the engine would read the stored text as an invariant number.</summary>
    internal static bool LooksInvariantNumber(string t)
    {
        if (t.Length == 0) return false;
        var c = t[0];
        if (!(char.IsAsciiDigit(c) || c == '.' || c == '-' || c == '+')) return false;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d);
    }

    private static string Invariant(double d) => d.ToString(CultureInfo.InvariantCulture);

    /// <summary>Parses a number the way a person types it in <paramref name="culture"/>; group separators must make sense.</summary>
    public static bool TryParseNumber(string text, CultureInfo culture, out double value)
    {
        value = 0;
        var t = text.Trim();
        if (t.Length == 0) return false;
        var nf = culture.NumberFormat;
        var c0 = t[0];
        var startsLikeNumber = char.IsAsciiDigit(c0) || c0 == '-' || c0 == '+' || t.StartsWith(nf.NumberDecimalSeparator, StringComparison.Ordinal);
        if (!startsLikeNumber) return false;
        foreach (var ch in t)
            if (char.IsLetter(ch) && ch != 'e' && ch != 'E') return false;
        if (!double.TryParse(t, NumberStyles.Float | NumberStyles.AllowThousands, culture, out value) || !double.IsFinite(value))
        {
            value = 0;
            return false;
        }
        var group = nf.NumberGroupSeparator;
        if (group.Length > 0 && t.Contains(group, StringComparison.Ordinal) && !GroupsAreValid(t, nf))
        {
            value = 0;
            return false;
        }
        return true;
    }

    // "1.234.567,89" is a number in de-DE, "1.5" is not (it would read as 15 otherwise).
    private static bool GroupsAreValid(string t, NumberFormatInfo nf)
    {
        var s = t.TrimStart('+', '-');
        var dec = s.IndexOf(nf.NumberDecimalSeparator, StringComparison.Ordinal);
        var exp = s.IndexOfAny(new[] { 'e', 'E' });
        var end = dec >= 0 ? dec : exp >= 0 ? exp : s.Length;
        var integer = s[..end];
        if (!integer.Contains(nf.NumberGroupSeparator, StringComparison.Ordinal)) return dec < 0 || !s[(dec + nf.NumberDecimalSeparator.Length)..].Contains(nf.NumberGroupSeparator, StringComparison.Ordinal);
        var parts = integer.Split(nf.NumberGroupSeparator);
        if (parts[0].Length is < 1 or > 3) return false;
        for (var i = 1; i < parts.Length; i++)
            if (parts[i].Length != 3) return false;
        return true;
    }
}

/// <summary>Tab-separated text, the way spreadsheets put cells on the clipboard.</summary>
internal static class SpreadsheetTsv
{
    /// <summary>Builds TSV from rows of cells; a cell holding a tab, line break or quote is quoted.</summary>
    public static string Build(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var sb = new StringBuilder();
        for (var r = 0; r < rows.Count; r++)
        {
            if (r > 0) sb.Append('\n');
            var row = rows[r];
            for (var c = 0; c < row.Count; c++)
            {
                if (c > 0) sb.Append('\t');
                var v = row[c] ?? "";
                if (v.IndexOfAny(new[] { '\t', '\n', '\r', '"' }) >= 0)
                    sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
                else
                    sb.Append(v);
            }
        }
        return sb.ToString();
    }

    /// <summary>Splits pasted text at tabs and line breaks. Quoted fields may hold tabs and line breaks. A trailing line break adds no row.</summary>
    public static List<List<string>> Parse(string? text)
    {
        var rows = new List<List<string>>();
        if (string.IsNullOrEmpty(text)) return rows;
        var row = new List<string>();
        var field = new StringBuilder();
        var i = 0;
        var n = text.Length;
        var any = false;
        while (i < n)
        {
            var ch = text[i];
            if (ch == '"' && field.Length == 0)
            {
                // quoted field
                var j = i + 1;
                var closed = false;
                var q = new StringBuilder();
                while (j < n)
                {
                    if (text[j] == '"')
                    {
                        if (j + 1 < n && text[j + 1] == '"') { q.Append('"'); j += 2; continue; }
                        closed = true; j++; break;
                    }
                    q.Append(text[j]); j++;
                }
                if (closed && (j >= n || text[j] is '\t' or '\n' or '\r'))
                {
                    field.Append(q);
                    i = j;
                    any = true;
                    continue;
                }
                // not a well-formed quoted field: keep the quote as text
                field.Append('"');
                i++;
                any = true;
                continue;
            }
            if (ch == '\t') { row.Add(field.ToString()); field.Clear(); i++; any = true; continue; }
            if (ch == '\n' || ch == '\r')
            {
                row.Add(field.ToString()); field.Clear();
                rows.Add(row); row = new List<string>();
                any = false;
                if (ch == '\r' && i + 1 < n && text[i + 1] == '\n') i++;
                i++;
                continue;
            }
            field.Append(ch);
            any = true;
            i++;
        }
        if (any || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Normalises line breaks so two renderings of the same cells compare equal.</summary>
    public static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
}
