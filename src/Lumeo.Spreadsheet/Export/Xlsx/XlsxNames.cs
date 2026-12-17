using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumeo.Xlsx;

/// <summary>Sheet-name rules and formula text helpers that depend on how Excel names things.</summary>
internal static class XlsxNames
{
    private const int MaxSheetNameLength = 31;
    private const string IllegalSheetChars = "[]:*?/\\";

    /// <summary>
    /// Sanitises a list of requested sheet names into valid, unique Excel names (same order, same count).
    /// Rules: each of <c>[ ] : * ? / \</c> becomes <c>_</c>; characters illegal in XML are dropped; a leading or
    /// trailing apostrophe is dropped (Excel refuses it); blank becomes <c>Sheet{n}</c> (n = 1-based position);
    /// the reserved name "History" gets a trailing <c>_</c>; the result is cut to 31 characters (never inside
    /// a surrogate pair); duplicates (case-insensitive) get <c> (2)</c>, <c> (3)</c>, ... while staying within
    /// 31 characters. Formulas that reference a renamed sheet must be rewritten by the caller with the
    /// returned names: the writer does not touch formula text.
    /// </summary>
    public static string[] Sanitize(IReadOnlyList<string?> requested)
    {
        var result = new string[requested.Count];
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < requested.Count; i++)
        {
            var name = Clean(requested[i], i + 1);
            var candidate = name;
            for (var n = 2; !used.Add(candidate); n++)
            {
                var suffix = $" ({n.ToString(CultureInfo.InvariantCulture)})";
                candidate = Truncate(name, MaxSheetNameLength - suffix.Length) + suffix;
            }
            result[i] = candidate;
        }
        return result;
    }

    private static string Clean(string? raw, int position)
    {
        var sb = new StringBuilder();
        foreach (var ch in XlsxText.StripIllegalXml(raw ?? ""))
            sb.Append(IllegalSheetChars.IndexOf(ch) >= 0 || ch < ' ' ? '_' : ch);
        var s = sb.ToString().Trim('\'').Trim();
        if (s.Length == 0) s = "Sheet" + position.ToString(CultureInfo.InvariantCulture);
        if (s.Equals("History", StringComparison.OrdinalIgnoreCase)) s += "_";
        return Truncate(s, MaxSheetNameLength).Trim('\'');
    }

    private static string Truncate(string s, int max)
    {
        if (s.Length <= max) return s;
        if (max > 0 && char.IsHighSurrogate(s[max - 1])) max--;
        return s[..max];
    }

    private static readonly Regex CellLike = new(@"^[A-Za-z]{1,3}[0-9]+$", RegexOptions.Compiled);
    private static readonly Regex R1C1Like = new(@"^[Rr]([0-9]+)?[Cc]([0-9]+)?$", RegexOptions.Compiled);

    /// <summary>
    /// A sheet name as Excel writes it in a formula: bare when it is made of letters, digits, underscore and
    /// dot, does not start with a digit or dot, and cannot be read as a cell (A1) or R1C1 reference or as
    /// TRUE/FALSE; otherwise wrapped in single quotes with embedded apostrophes doubled.
    /// <c>Budget</c> stays <c>Budget</c>, <c>My Sheet</c> becomes <c>'My Sheet'</c>, <c>It's</c> becomes <c>'It''s'</c>.
    /// </summary>
    public static string QuoteSheetName(string name)
    {
        var bare = name.Length > 0 && !char.IsDigit(name[0]) && name[0] != '.' &&
                   name.All(c => char.IsLetter(c) || char.IsDigit(c) || c == '_' || c == '.') &&
                   !CellLike.IsMatch(name) && !R1C1Like.IsMatch(name) &&
                   !name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) &&
                   !name.Equals("FALSE", StringComparison.OrdinalIgnoreCase);
        return bare ? name : "'" + name.Replace("'", "''") + "'";
    }

    // Functions added after Excel 2007. In the file they must carry the _xlfn. prefix or Excel shows #NAME?.
    private static readonly string[] FutureFunctions =
    {
        "CONCAT", "TEXTJOIN", "IFS", "SWITCH", "MAXIFS", "MINIFS", "XLOOKUP", "XMATCH", "IFNA", "XOR", "DAYS",
        "ISOWEEKNUM", "ISFORMULA", "FORMULATEXT", "SHEET", "SHEETS", "NUMBERVALUE", "BITAND", "BITOR", "BITXOR",
        "STDEV.S", "STDEV.P", "VAR.S", "VAR.P", "MODE.SNGL", "RANK.EQ", "RANK.AVG", "PERCENTILE.INC", "PERCENTILE.EXC",
        "QUARTILE.INC", "QUARTILE.EXC", "CEILING.MATH", "FLOOR.MATH", "COVARIANCE.S", "COVARIANCE.P", "NORM.DIST",
        "NORM.S.DIST", "NORM.INV", "T.DIST", "T.INV", "CHISQ.DIST", "CHISQ.INV", "BINOM.DIST", "POISSON.DIST", "EXPON.DIST",
    };

    private static readonly Regex FutureCall = new(
        @"(?<![A-Za-z0-9_.])(" + string.Join("|", FutureFunctions.Select(Regex.Escape)) + @")(?=\()",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Adds the <c>_xlfn.</c> prefix to functions Excel stores under that prefix (CONCAT, IFS, STDEV.S, ...).
    /// Text inside double-quoted string literals is left alone.
    /// </summary>
    public static string PrefixFutureFunctions(string formula)
    {
        if (formula.IndexOf('(') < 0) return formula;
        var sb = new StringBuilder(formula.Length + 8);
        var i = 0;
        while (i < formula.Length)
        {
            if (formula[i] == '"')
            {
                var j = i + 1;
                while (j < formula.Length)
                {
                    if (formula[j] == '"')
                    {
                        if (j + 1 < formula.Length && formula[j + 1] == '"') { j += 2; continue; }
                        break;
                    }
                    j++;
                }
                var end = Math.Min(j + 1, formula.Length);
                sb.Append(formula, i, end - i);
                i = end;
            }
            else
            {
                var j = formula.IndexOf('"', i);
                if (j < 0) j = formula.Length;
                sb.Append(FutureCall.Replace(formula[i..j], m => "_xlfn." + m.Value.ToUpperInvariant()));
                i = j;
            }
        }
        return sb.ToString();
    }
}

internal static class XlsxText
{
    /// <summary>Removes characters that cannot appear in an XML 1.0 document (control chars, lone surrogates, U+FFFE/U+FFFF).</summary>
    public static string StripIllegalXml(string s)
    {
        var clean = true;
        foreach (var ch in s)
            if (!IsLegal(ch)) { clean = false; break; }
        if (clean && !HasLoneSurrogate(s)) return s;

        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (char.IsHighSurrogate(ch) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                sb.Append(ch).Append(s[++i]);
            }
            else if (!char.IsSurrogate(ch) && IsLegal(ch))
            {
                sb.Append(ch);
            }
        }
        return sb.ToString();
    }

    private static bool IsLegal(char c) =>
        c == '\t' || c == '\n' || c == '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD) || char.IsSurrogate(c);

    private static bool HasLoneSurrogate(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return true;
        }
        return false;
    }
}
