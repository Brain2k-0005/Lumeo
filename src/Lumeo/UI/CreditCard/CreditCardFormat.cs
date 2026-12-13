namespace Lumeo;

/// <summary>
/// Card-number detection and formatting used by <see cref="CreditCard"/>. Pure functions over
/// strings so the rules can be tested without rendering. Nothing here stores or logs its input.
/// </summary>
internal static class CreditCardFormat
{
    public const string Visa = "visa";
    public const string Mastercard = "mastercard";
    public const string Amex = "amex";
    public const string Discover = "discover";
    public const string Unknown = "unknown";

    /// <summary>The digits of <paramref name="value"/>, everything else dropped.</summary>
    public static string Digits(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new System.Text.StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c >= '0' && c <= '9') sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Detects the card type from the leading digits. A prefix that has not yet reached a decisive
    /// length (for example <c>"6"</c> or <c>"222"</c>) is reported as unknown until it does.
    /// </summary>
    public static string Detect(string? number)
    {
        var d = Digits(number);
        if (d.Length == 0) return Unknown;

        if (d[0] == '4') return Visa;

        if (d.Length >= 2)
        {
            var two = (d[0] - '0') * 10 + (d[1] - '0');
            if (two is 34 or 37) return Amex;
            if (two is >= 51 and <= 55) return Mastercard;
            if (two == 65) return Discover;
        }

        if (d.Length >= 3)
        {
            var three = int.Parse(d.AsSpan(0, 3));
            if (three is >= 644 and <= 649) return Discover;
        }

        if (d.Length >= 4)
        {
            var four = int.Parse(d.AsSpan(0, 4));
            if (four == 6011) return Discover;
            if (four is >= 2221 and <= 2720) return Mastercard;
        }

        return Unknown;
    }

    /// <summary>Number of digits a card of this type carries.</summary>
    public static int NumberLength(string type) => type == Amex ? 15 : 16;

    /// <summary>Size of each digit group, in order, for a card of this type.</summary>
    public static int[] Groups(string type) => type == Amex ? new[] { 4, 6, 5 } : new[] { 4, 4, 4, 4 };

    /// <summary>Security-code length for this type: 4 for American Express, otherwise 3.</summary>
    public static int CvvLength(string type) => type == Amex ? 4 : 3;

    /// <summary>
    /// The input mask (<c>#</c> = digit) for the number field: 4-6-5 for American Express,
    /// groups of four otherwise.
    /// </summary>
    public static string NumberMask(string type) => type == Amex ? "#### ###### #####" : "#### #### #### ####";

    public static string CvvMask(string type) => new('#', CvvLength(type));

    public const string ExpiryMask = "##/##";

    /// <summary>
    /// Formats the digits found in <paramref name="input"/> as a card number: truncated to the
    /// length of the detected type and separated by single spaces.
    /// </summary>
    public static string FormatNumber(string? input)
    {
        var d = Digits(input);
        var type = Detect(d);
        if (d.Length > NumberLength(type)) d = d[..NumberLength(type)];
        return Group(d, Groups(type), ' ');
    }

    /// <summary>The number formatted for the card picture: digits typed so far, bullets for the rest.</summary>
    public static string PreviewNumber(string? input, string type, char filler = '•')
    {
        var d = Digits(input);
        var len = NumberLength(type);
        if (d.Length > len) d = d[..len];
        return Group(d.PadRight(len, filler), Groups(type), ' ');
    }

    /// <summary>Truncates the digits of <paramref name="input"/> to the security-code length of <paramref name="type"/>.</summary>
    public static string FormatCvv(string? input, string type)
    {
        var d = Digits(input);
        var len = CvvLength(type);
        return d.Length > len ? d[..len] : d;
    }

    /// <summary>
    /// Formats the digits found in <paramref name="input"/> as <c>MM/YY</c>. The slash appears
    /// together with the first digit of the year, so deleting the last year digit leaves the
    /// month editable instead of re-adding the slash.
    /// </summary>
    public static string FormatExpiry(string? input)
    {
        var d = Digits(input);
        if (d.Length > 4) d = d[..4];
        return d.Length <= 2 ? d : d[..2] + "/" + d[2..];
    }

    private static string Group(string digits, int[] groups, char separator)
    {
        var sb = new System.Text.StringBuilder(digits.Length + groups.Length);
        var pos = 0;
        foreach (var size in groups)
        {
            if (pos >= digits.Length) break;
            if (sb.Length > 0) sb.Append(separator);
            var take = Math.Min(size, digits.Length - pos);
            sb.Append(digits, pos, take);
            pos += take;
        }
        return sb.ToString();
    }
}
