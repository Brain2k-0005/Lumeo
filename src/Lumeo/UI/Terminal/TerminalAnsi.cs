using System.Text;

namespace Lumeo;

/// <summary>
/// A small, allocation-light ANSI decoder for <see cref="Terminal"/>. It understands the
/// SGR ("Select Graphic Rendition") subset a log viewer needs and removes every other
/// escape sequence, so untrusted process output can never move a cursor, set a window
/// title or open a hyperlink. The result is plain text plus style flags; the component
/// renders it as ordinary Blazor text nodes, never as markup.
/// </summary>
internal static class TerminalAnsi
{
    /// <summary>A colour requested by the stream: a palette slot (0-15) or a validated RGB triple.</summary>
    internal readonly record struct AnsiColor(int Palette, byte R, byte G, byte B)
    {
        internal const int None = -1;
        internal const int Rgb = -2;

        internal static AnsiColor Default => new(None, 0, 0, 0);
        internal static AnsiColor FromPalette(int index) => new(index, 0, 0, 0);
        internal static AnsiColor FromRgb(int r, int g, int b) => new(Rgb, (byte)r, (byte)g, (byte)b);

        internal bool IsDefault => Palette == None;
        internal bool IsPalette => Palette >= 0;
        internal bool IsRgb => Palette == Rgb;

        /// <summary>CSS colour for an RGB value (digits only, so safe in a style attribute).</summary>
        internal string CssRgb => $"rgb({R},{G},{B})";
    }

    internal readonly record struct AnsiStyle(AnsiColor Fg, AnsiColor Bg, bool Bold, bool Dim, bool Italic, bool Underline)
    {
        internal static AnsiStyle Plain => new(AnsiColor.Default, AnsiColor.Default, false, false, false, false);
        internal bool IsPlain => this == Plain;
    }

    internal sealed record AnsiSegment(string Text, AnsiStyle Style);

    /// <summary>Text with every escape sequence and control character removed.</summary>
    internal static string Strip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (text.AsSpan().IndexOfAnyInRange('\0', '\u001f') < 0 && text.AsSpan().IndexOfAnyInRange('\u007f', '\u009f') < 0)
            return text;
        var sb = new StringBuilder(text.Length);
        foreach (var seg in Parse(text)) sb.Append(seg.Text);
        return sb.ToString();
    }

    /// <summary>Splits <paramref name="text"/> into styled runs. Text without control characters
    /// is returned as a single plain run.</summary>
    internal static IReadOnlyList<AnsiSegment> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<AnsiSegment>();
        if (text.AsSpan().IndexOfAnyInRange('\0', '\u001f') < 0 && text.AsSpan().IndexOfAnyInRange('\u007f', '\u009f') < 0)
            return new[] { new AnsiSegment(text, AnsiStyle.Plain) };

        var segments = new List<AnsiSegment>();
        var buf = new StringBuilder();
        var style = AnsiStyle.Plain;
        var lineStart = 0; // index in `segments` where the current line begins (for carriage-return overwrite)

        void Flush()
        {
            if (buf.Length == 0) return;
            segments.Add(new AnsiSegment(buf.ToString(), style));
            buf.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\u001b')
            {
                i = ConsumeEscape(text, i, ref style, Flush);
                continue;
            }
            switch (c)
            {
                case '\n':
                    buf.Append('\n');
                    Flush();
                    lineStart = segments.Count;
                    break;
                case '\t':
                    buf.Append('\t');
                    break;
                case '\r':
                    if (i + 1 < text.Length && text[i + 1] == '\n') break; // CRLF: the \n does the work
                    // A lone carriage return rewinds to the start of the line (progress bars):
                    // what was printed so far on this line is overwritten.
                    buf.Clear();
                    if (segments.Count > lineStart) segments.RemoveRange(lineStart, segments.Count - lineStart);
                    break;
                default:
                    // Drop every other C0/C1 control character (BEL, BS, NUL, DEL, CSI as 0x9b...).
                    if (c < 0x20 || (c >= 0x7f && c <= 0x9f)) break;
                    buf.Append(c);
                    break;
            }
            i++;
        }
        Flush();
        return segments;
    }

    /// <summary>Consumes the escape sequence that starts at <paramref name="start"/> (the ESC)
    /// and returns the index of the first character after it.</summary>
    private static int ConsumeEscape(string text, int start, ref AnsiStyle style, Action flush)
    {
        var i = start + 1;
        if (i >= text.Length) return i; // lone ESC at the end

        var next = text[i];
        if (next < 0x20) return i; // ESC followed by a control char (another ESC, newline...): drop only the ESC
        if (next == '[')
        {
            // CSI: parameter bytes 0x30-0x3f, intermediates 0x20-0x2f, final byte 0x40-0x7e.
            var paramStart = i + 1;
            var j = paramStart;
            while (j < text.Length && text[j] >= 0x30 && text[j] <= 0x3f) j++;
            while (j < text.Length && text[j] >= 0x20 && text[j] <= 0x2f) j++;
            if (j >= text.Length) return text.Length;                 // truncated sequence
            var final = text[j];
            if (final < 0x40 || final > 0x7e) return j;               // malformed: drop what we read, keep the char after
            if (final == 'm')
            {
                var parameters = text.AsSpan(paramStart, j - paramStart);
                if (IsSgrParameters(parameters))
                {
                    flush();
                    style = ApplySgr(style, parameters);
                }
            }
            return j + 1;
        }

        if (next == ']' || next == 'P' || next == 'X' || next == '^' || next == '_')
        {
            // OSC / DCS / SOS / PM / APC: a string terminated by BEL or ST (ESC \). Hyperlinks
            // (OSC 8) land here: the link target disappears, the visible text stays.
            var j = i + 1;
            while (j < text.Length)
            {
                if (text[j] == '\u0007') return j + 1;
                if (text[j] == '\u001b' && j + 1 < text.Length && text[j + 1] == '\\') return j + 2;
                if (text[j] == '\n') return j; // unterminated: do not swallow following lines
                j++;
            }
            return text.Length;
        }

        // Any other escape: an optional run of intermediates (0x20-0x2f) and one final byte.
        var k = i;
        while (k < text.Length && text[k] >= 0x20 && text[k] <= 0x2f) k++;
        return k < text.Length ? k + 1 : text.Length;
    }

    private static bool IsSgrParameters(ReadOnlySpan<char> p)
    {
        foreach (var ch in p)
            if (!((ch >= '0' && ch <= '9') || ch == ';' || ch == ':')) return false;
        return true;
    }

    private static AnsiStyle ApplySgr(AnsiStyle style, ReadOnlySpan<char> parameters)
    {
        // Split on ';' and ':' without allocating; an empty parameter means 0.
        var values = new List<int>(8);
        var start = 0;
        for (var i = 0; i <= parameters.Length; i++)
        {
            if (i < parameters.Length && parameters[i] != ';' && parameters[i] != ':') continue;
            var token = parameters.Slice(start, i - start);
            start = i + 1;
            if (token.Length == 0) { values.Add(0); continue; }
            if (token.Length > 4 || !int.TryParse(token, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v))
                return style; // implausible number: ignore the whole sequence
            values.Add(v);
        }

        for (var i = 0; i < values.Count; i++)
        {
            var code = values[i];
            switch (code)
            {
                case 0: style = AnsiStyle.Plain; break;
                case 1: style = style with { Bold = true }; break;
                case 2: style = style with { Dim = true }; break;
                case 3: style = style with { Italic = true }; break;
                case 4: style = style with { Underline = true }; break;
                case 22: style = style with { Bold = false, Dim = false }; break;
                case 23: style = style with { Italic = false }; break;
                case 24: style = style with { Underline = false }; break;
                case 39: style = style with { Fg = AnsiColor.Default }; break;
                case 49: style = style with { Bg = AnsiColor.Default }; break;
                case >= 30 and <= 37: style = style with { Fg = AnsiColor.FromPalette(code - 30) }; break;
                case >= 40 and <= 47: style = style with { Bg = AnsiColor.FromPalette(code - 40) }; break;
                case >= 90 and <= 97: style = style with { Fg = AnsiColor.FromPalette(code - 90 + 8) }; break;
                case >= 100 and <= 107: style = style with { Bg = AnsiColor.FromPalette(code - 100 + 8) }; break;
                case 38:
                case 48:
                {
                    if (!TryExtendedColor(values, ref i, out var color)) return style; // malformed: stop here
                    style = code == 38 ? style with { Fg = color } : style with { Bg = color };
                    break;
                }
                // Anything else (blink, inverse, conceal, fonts, ...) is intentionally ignored.
            }
        }
        return style;
    }

    private static bool TryExtendedColor(List<int> values, ref int i, out AnsiColor color)
    {
        color = AnsiColor.Default;
        if (i + 1 >= values.Count) return false;
        var mode = values[i + 1];
        if (mode == 5)
        {
            if (i + 2 >= values.Count) return false;
            var n = values[i + 2];
            if (n < 0 || n > 255) return false;
            color = Indexed(n);
            i += 2;
            return true;
        }
        if (mode == 2)
        {
            if (i + 4 >= values.Count) return false;
            int r = values[i + 2], g = values[i + 3], b = values[i + 4];
            if (r is < 0 or > 255 || g is < 0 or > 255 || b is < 0 or > 255) return false;
            color = AnsiColor.FromRgb(r, g, b);
            i += 4;
            return true;
        }
        return false;
    }

    /// <summary>xterm 256-colour table: 0-15 are the themed palette, 16-231 a 6x6x6 cube, 232-255 a grey ramp.</summary>
    private static AnsiColor Indexed(int n)
    {
        if (n < 16) return AnsiColor.FromPalette(n);
        if (n < 232)
        {
            var v = n - 16;
            static int Level(int x) => x == 0 ? 0 : 55 + x * 40;
            return AnsiColor.FromRgb(Level(v / 36), Level(v / 6 % 6), Level(v % 6));
        }
        var grey = 8 + (n - 232) * 10;
        return AnsiColor.FromRgb(grey, grey, grey);
    }
}
