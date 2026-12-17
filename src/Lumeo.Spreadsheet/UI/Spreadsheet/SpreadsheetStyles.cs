using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumeo;

/// <summary>
/// Turns cell formatting from the model into CSS. A cell's colours and font are document content, so they arrive from
/// the caller's data: everything is validated here before it can reach a <c>style</c> attribute.
/// </summary>
internal static class SpreadsheetStyles
{
    private static readonly Regex Hex = new(@"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex FontName = new(@"^[\p{L}\p{N} _\-.,']{1,64}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>True for <c>#RGB</c> and <c>#RRGGBB</c>.</summary>
    public static bool IsHex(string? value) => value is not null && Hex.IsMatch(value);

    /// <summary>The colour, or <c>null</c> when it is not a hex value.</summary>
    public static string? SafeHex(string? value) => IsHex(value) ? value : null;

    /// <summary>The WCAG relative luminance (0 black .. 1 white) of a hex colour; 0 when invalid.</summary>
    public static double Luminance(string hex)
    {
        if (!TryRgb(hex, out var r, out var g, out var b)) return 0;
        static double Lin(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(r / 255.0) + 0.7152 * Lin(g / 255.0) + 0.0722 * Lin(b / 255.0);
    }

    /// <summary>WCAG contrast ratio between two hex colours (1..21).</summary>
    public static double Contrast(string a, string b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la >= lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    /// <summary>Black or white, whichever reads better on the given fill (WCAG contrast).</summary>
    public static string ContrastText(string fillHex) =>
        Contrast(fillHex, "#000000") >= Contrast(fillHex, "#ffffff") ? "#000000" : "#ffffff";

    private static bool TryRgb(string hex, out int r, out int g, out int b)
    {
        r = g = b = 0;
        if (!IsHex(hex)) return false;
        var h = hex.AsSpan(1);
        if (h.Length == 3)
        {
            r = Convert.ToInt32(new string(h[0], 2), 16);
            g = Convert.ToInt32(new string(h[1], 2), 16);
            b = Convert.ToInt32(new string(h[2], 2), 16);
        }
        else
        {
            r = int.Parse(h[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            g = int.Parse(h.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            b = int.Parse(h.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        return true;
    }

    /// <summary>A font family value for CSS, or <c>null</c> when the name has characters that could end the declaration.</summary>
    public static string? SafeFontFamily(string? family)
    {
        if (string.IsNullOrWhiteSpace(family) || !FontName.IsMatch(family)) return null;
        var parts = family.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.Trim('\'').Trim())
            .Where(p => p.Length > 0)
            .Select(p => "'" + p + "'");
        var joined = string.Join(",", parts);
        return joined.Length == 0 ? null : joined;
    }

    /// <summary>A font size in points for CSS, or <c>null</c> when it is out of range.</summary>
    public static string? FontSizeCss(double? points) =>
        points is { } p && p >= 1 && p <= 409 && !double.IsNaN(p)
            ? p.ToString("0.##", CultureInfo.InvariantCulture) + "pt"
            : null;

    /// <summary>The inline style for one cell's own formatting (colours, font, weight, alignment); empty when it has none.</summary>
    public static string CellStyle(SheetCell? cell, bool isNumber, bool isCentered)
    {
        if (cell is null) return "";
        var sb = new StringBuilder();
        var bg = SafeHex(cell.Background);
        var fg = SafeHex(cell.Color);
        if (bg is not null) sb.Append("background-color:").Append(bg).Append(';');
        if (fg is not null) sb.Append("color:").Append(fg).Append(';');
        else if (bg is not null) sb.Append("color:").Append(ContrastText(bg)).Append(';');
        if (SafeFontFamily(cell.FontFamily) is { } ff) sb.Append("font-family:").Append(ff).Append(';');
        if (FontSizeCss(cell.FontSize) is { } fs) sb.Append("font-size:").Append(fs).Append(';');
        if (cell.Bold) sb.Append("font-weight:700;");
        if (cell.Italic) sb.Append("font-style:italic;");
        if (cell.Underline) sb.Append("text-decoration:underline;");
        var align = cell.Alignment switch
        {
            SheetCellAlignment.Left => "left",
            SheetCellAlignment.Center => "center",
            SheetCellAlignment.Right => "right",
            _ => isCentered ? "center" : isNumber ? "end" : null,
        };
        if (align is not null) sb.Append("text-align:").Append(align).Append(';');
        return sb.ToString();
    }
}
