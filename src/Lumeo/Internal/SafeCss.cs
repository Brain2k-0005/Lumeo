using System.Globalization;
using System.Text.RegularExpressions;

namespace Lumeo.Internal;

/// <summary>
/// Allow-list checks for caller-supplied CSS values that end up inside an inline <c>style</c>
/// attribute (colours, lengths, aspect ratios). Anything that could close the declaration or
/// open a new one (<c>;</c> <c>{</c> <c>}</c> quotes, backslashes, <c>url(</c>, comments) is
/// rejected, so a value can never inject extra declarations.
/// </summary>
internal static class SafeCss
{
    private static readonly Regex Hex = new(@"^#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$", RegexOptions.Compiled);
    private static readonly Regex Named = new(@"^[a-zA-Z]{3,30}$", RegexOptions.Compiled);
    private static readonly Regex VarRef = new(@"^var\(\s*--[a-zA-Z0-9_-]+\s*\)$", RegexOptions.Compiled);
    private static readonly Regex ColorFn = new(@"^(?:rgb|rgba|hsl|hsla|hwb|lab|lch|oklab|oklch)\(\s*[0-9a-zA-Z\s.,%/+\-]*\)$", RegexOptions.Compiled);
    private static readonly Regex Length = new(@"^-?(?:\d+|\d*\.\d+)(?:px|rem|em|%|vw|vh|vmin|vmax|ch|ex|cqw|cqh|cm|mm|in|pt)$", RegexOptions.Compiled);
    private static readonly Regex MathFn = new(@"^(?:calc|min|max|clamp)\([0-9a-z\s.,%+\-*/()]*\)$", RegexOptions.Compiled);
    private static readonly Regex Ratio = new(@"^(?:\d+(?:\.\d+)?)(?:\s*/\s*(?:\d+(?:\.\d+)?))?$", RegexOptions.Compiled);

    /// <summary>Hex, <c>rgb()</c>/<c>hsl()</c>/<c>oklch()</c> style functions, <c>var(--x)</c> or a colour keyword.</summary>
    public static bool IsColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        return v.Length <= 120 && (Hex.IsMatch(v) || VarRef.IsMatch(v) || ColorFn.IsMatch(v) || Named.IsMatch(v));
    }

    /// <summary>A number with a unit, <c>0</c>, <c>var(--x)</c> or a <c>calc()/min()/max()/clamp()</c> expression.</summary>
    public static bool IsLength(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        return v.Length <= 120 && (v == "0" || Length.IsMatch(v) || VarRef.IsMatch(v) || (MathFn.IsMatch(v) && BalancedParens(v)));
    }

    /// <summary>A positive number or a <c>N/M</c> ratio (<c>16/9</c>, <c>1.5</c>, <c>4 / 3</c>); zero is rejected.</summary>
    public static bool IsAspectRatio(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        if (v.Length > 24 || !Ratio.IsMatch(v)) return false;
        foreach (var part in v.Split('/'))
            if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n <= 0)
                return false;
        return true;
    }

    private static bool BalancedParens(string v)
    {
        var depth = 0;
        foreach (var c in v)
        {
            if (c == '(') depth++;
            else if (c == ')' && --depth < 0) return false;
        }
        return depth == 0;
    }
}
